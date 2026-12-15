using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;
using YandexMusicController.Models;

namespace YandexMusicController.Services;

/// <summary>
/// Локальная история воспроизведения. Таблица Tracks сохраняет совместимость с v0.6,
/// а ListeningSessions/DailyListening добавляют точную статистику с момента обновления.
/// Старые агрегированные секунды намеренно не распределяются задним числом по дням.
/// </summary>
public sealed class HistoryService
{
    public const int HistoryRetentionDays = 30;
    public const int SessionRetentionDays = 15;

    private readonly string _dbPath = Path.Combine(SettingsService.AppDir, "history.db");
    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = _dbPath,
        Pooling = true,
        Cache = SqliteCacheMode.Shared
    }.ToString();

    public string DatabasePath => _dbPath;

    public HistoryService()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_dbPath)!);
            using var db = new SqliteConnection(ConnectionString);
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode=WAL;
                PRAGMA foreign_keys=ON;
                CREATE TABLE IF NOT EXISTS Tracks(
                  Id INTEGER PRIMARY KEY AUTOINCREMENT,
                  Title TEXT NOT NULL,
                  Artist TEXT NOT NULL,
                  PlayCount INTEGER NOT NULL DEFAULT 1,
                  TotalSeconds INTEGER NOT NULL DEFAULT 0,
                  FirstPlayedUtc TEXT NOT NULL,
                  LastPlayedUtc TEXT NOT NULL,
                  UNIQUE(Title, Artist)
                );
                CREATE INDEX IF NOT EXISTS IX_Tracks_LastPlayedUtc ON Tracks(LastPlayedUtc DESC);
                CREATE INDEX IF NOT EXISTS IX_Tracks_TotalSeconds ON Tracks(TotalSeconds DESC);
                CREATE INDEX IF NOT EXISTS IX_Tracks_Artist ON Tracks(Artist);

                CREATE TABLE IF NOT EXISTS ListeningSessions(
                  Id INTEGER PRIMARY KEY AUTOINCREMENT,
                  TrackId INTEGER NOT NULL,
                  StartedUtc TEXT NOT NULL,
                  EndedUtc TEXT NULL,
                  DurationSeconds INTEGER NOT NULL DEFAULT 0
                );
                CREATE INDEX IF NOT EXISTS IX_ListeningSessions_StartedUtc ON ListeningSessions(StartedUtc DESC);
                CREATE INDEX IF NOT EXISTS IX_ListeningSessions_TrackId ON ListeningSessions(TrackId);

                CREATE TABLE IF NOT EXISTS DailyListening(
                  PlayDateUtc TEXT NOT NULL,
                  TrackId INTEGER NOT NULL,
                  PlayCount INTEGER NOT NULL DEFAULT 0,
                  TotalSeconds INTEGER NOT NULL DEFAULT 0,
                  PRIMARY KEY(PlayDateUtc, TrackId)
                );
                CREATE INDEX IF NOT EXISTS IX_DailyListening_TrackId ON DailyListening(TrackId);
                """;
            cmd.ExecuteNonQuery();
            EnsureTrackColumns(db);
            MigrateOldHistory(db);
            CloseInterruptedSessions(db);
        }
        catch (Exception ex)
        {
            LogService.Error("History DB init failed", ex);
        }
    }

    private static void EnsureTrackColumns(SqliteConnection db)
    {
        var hasFavorite = false;
        using (var columns = db.CreateCommand())
        {
            columns.CommandText = "PRAGMA table_info(Tracks)";
            using var reader = columns.ExecuteReader();
            while (reader.Read())
                if (string.Equals(reader.GetString(1), "IsFavorite", StringComparison.OrdinalIgnoreCase))
                    hasFavorite = true;
        }
        if (!hasFavorite)
        {
            using var alter = db.CreateCommand();
            alter.CommandText = "ALTER TABLE Tracks ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0";
            alter.ExecuteNonQuery();
        }
    }

    private static void MigrateOldHistory(SqliteConnection db)
    {
        try
        {
            using var check = db.CreateCommand();
            check.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name='History'";
            if (check.ExecuteScalar() is not string) return;

            using var tx = db.BeginTransaction();
            using var migrate = db.CreateCommand();
            migrate.Transaction = tx;
            migrate.CommandText = """
                INSERT INTO Tracks(Title, Artist, PlayCount, TotalSeconds, FirstPlayedUtc, LastPlayedUtc)
                SELECT Title, Artist, COUNT(*), COALESCE(SUM(DurationSeconds),0), MIN(PlayedAtUtc), MAX(PlayedAtUtc)
                FROM History GROUP BY Title, Artist
                ON CONFLICT(Title, Artist) DO UPDATE SET
                  PlayCount = PlayCount + excluded.PlayCount,
                  TotalSeconds = TotalSeconds + excluded.TotalSeconds,
                  FirstPlayedUtc = CASE WHEN excluded.FirstPlayedUtc < FirstPlayedUtc THEN excluded.FirstPlayedUtc ELSE FirstPlayedUtc END,
                  LastPlayedUtc = CASE WHEN excluded.LastPlayedUtc > LastPlayedUtc THEN excluded.LastPlayedUtc ELSE LastPlayedUtc END;
                DROP TABLE History;
                """;
            migrate.ExecuteNonQuery();
            tx.Commit();
        }
        catch (Exception ex)
        {
            // Не удаляем старую таблицу при ошибке: данные должны остаться доступными для восстановления.
            LogService.Warn("History migration was not completed: " + ex.Message);
        }
    }

    private static void CloseInterruptedSessions(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE ListeningSessions SET EndedUtc = COALESCE(EndedUtc, $now) WHERE EndedUtc IS NULL";
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public async Task<long> TouchTrackAsync(string title, string artist, DateTime playedUtc)
    {
        title = Normalize(title, "Неизвестный трек");
        artist = Normalize(artist, "Исполнитель не указан");
        var time = playedUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Tracks(Title, Artist, PlayCount, TotalSeconds, FirstPlayedUtc, LastPlayedUtc)
            VALUES($title, $artist, 1, 0, $time, $time)
            ON CONFLICT(Title, Artist) DO UPDATE SET
              PlayCount = Tracks.PlayCount + 1,
              LastPlayedUtc = excluded.LastPlayedUtc;
            SELECT Id FROM Tracks WHERE Title=$title AND Artist=$artist LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$title", title);
        cmd.Parameters.AddWithValue("$artist", artist);
        cmd.Parameters.AddWithValue("$time", time);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    /// <summary>Открывает отдельный сеанс непрерывного воспроизведения и фиксирует один запуск трека за день.</summary>
    public async Task<long> StartListeningSessionAsync(long trackId, DateTime startedUtc)
    {
        if (trackId <= 0) return 0;
        var started = startedUtc.ToUniversalTime();
        var stamp = started.ToString("O", CultureInfo.InvariantCulture);
        var day = started.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        using var tx = db.BeginTransaction();
        await using (var exists = db.CreateCommand())
        {
            exists.Transaction = tx;
            exists.CommandText = "SELECT 1 FROM Tracks WHERE Id=$track LIMIT 1";
            exists.Parameters.AddWithValue("$track", trackId);
            if (await exists.ExecuteScalarAsync() is null) { tx.Rollback(); return 0; }
        }
        await using var session = db.CreateCommand();
        session.Transaction = tx;
        session.CommandText = "INSERT INTO ListeningSessions(TrackId, StartedUtc, DurationSeconds) VALUES($track, $started, 0); SELECT last_insert_rowid();";
        session.Parameters.AddWithValue("$track", trackId);
        session.Parameters.AddWithValue("$started", stamp);
        var sessionId = Convert.ToInt64(await session.ExecuteScalarAsync(), CultureInfo.InvariantCulture);

        await using var daily = db.CreateCommand();
        daily.Transaction = tx;
        daily.CommandText = """
            INSERT INTO DailyListening(PlayDateUtc, TrackId, PlayCount, TotalSeconds)
            VALUES($day, $track, 1, 0)
            ON CONFLICT(PlayDateUtc, TrackId) DO UPDATE SET PlayCount=DailyListening.PlayCount+1;
            """;
        daily.Parameters.AddWithValue("$day", day);
        daily.Parameters.AddWithValue("$track", trackId);
        await daily.ExecuteNonQueryAsync();
        tx.Commit();
        return sessionId;
    }

    /// <summary>Добавляет фактически прошедшее время и распределяет короткие интервалы по UTC-дням.</summary>
    public async Task AddSessionListeningTimeAsync(long sessionId, long trackId, int seconds, DateTime segmentStartUtc)
    {
        if (sessionId <= 0 || trackId <= 0 || seconds <= 0) return;
        seconds = Math.Clamp(seconds, 1, 30);

        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        using var tx = db.BeginTransaction();

        await using (var session = db.CreateCommand())
        {
            session.Transaction = tx;
            session.CommandText = "UPDATE ListeningSessions SET DurationSeconds=DurationSeconds+$seconds WHERE Id=$id AND TrackId=$track AND EndedUtc IS NULL";
            session.Parameters.AddWithValue("$seconds", seconds);
            session.Parameters.AddWithValue("$id", sessionId);
            session.Parameters.AddWithValue("$track", trackId);
            var updated = await session.ExecuteNonQueryAsync();
            if (updated == 0) { tx.Rollback(); return; }
        }

        await using (var track = db.CreateCommand())
        {
            track.Transaction = tx;
            track.CommandText = "UPDATE Tracks SET TotalSeconds=TotalSeconds+$seconds WHERE Id=$id";
            track.Parameters.AddWithValue("$seconds", seconds);
            track.Parameters.AddWithValue("$id", trackId);
            if (await track.ExecuteNonQueryAsync() == 0) { tx.Rollback(); return; }
        }

        var cursor = segmentStartUtc.ToUniversalTime();
        var remaining = seconds;
        while (remaining > 0)
        {
            var untilMidnight = (int)Math.Ceiling((cursor.Date.AddDays(1) - cursor).TotalSeconds);
            var chunk = Math.Clamp(Math.Min(remaining, Math.Max(untilMidnight, 1)), 1, remaining);
            var day = cursor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            await using var daily = db.CreateCommand();
            daily.Transaction = tx;
            daily.CommandText = """
                INSERT INTO DailyListening(PlayDateUtc, TrackId, PlayCount, TotalSeconds)
                VALUES($day, $track, 0, $seconds)
                ON CONFLICT(PlayDateUtc, TrackId) DO UPDATE SET TotalSeconds=DailyListening.TotalSeconds+excluded.TotalSeconds;
                """;
            daily.Parameters.AddWithValue("$day", day);
            daily.Parameters.AddWithValue("$track", trackId);
            daily.Parameters.AddWithValue("$seconds", chunk);
            await daily.ExecuteNonQueryAsync();
            cursor = cursor.AddSeconds(chunk);
            remaining -= chunk;
        }
        tx.Commit();
    }

    public async Task EndListeningSessionAsync(long sessionId, DateTime endedUtc)
    {
        if (sessionId <= 0) return;
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE ListeningSessions SET EndedUtc=$ended WHERE Id=$id AND EndedUtc IS NULL";
        cmd.Parameters.AddWithValue("$ended", endedUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$id", sessionId);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Retains track history and daily aggregates for 30 days and closed detailed
    /// listening sessions for 15 days. A local SQLite backup is created before deletion.
    /// </summary>
    public async Task<(int Tracks, int Sessions, int DailyEntries, string? BackupPath)> CleanupExpiredDataAsync(DateTime? nowUtc = null)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var historyCutoff = now.AddDays(-HistoryRetentionDays).ToString("O", CultureInfo.InvariantCulture);
        var sessionCutoff = now.AddDays(-SessionRetentionDays).ToString("O", CultureInfo.InvariantCulture);
        // Match GetDailyStatsAsync(30): today plus the 29 preceding UTC dates.
        var dailyCutoff = now.Date.AddDays(-(HistoryRetentionDays - 1)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        int expiredTracks;
        int expiredSessions;
        int expiredDailyEntries;
        await using (var db = new SqliteConnection(ConnectionString))
        {
            await db.OpenAsync();
            await using var count = db.CreateCommand();
            count.CommandText = """
                SELECT
                  (SELECT COUNT(*) FROM Tracks t WHERE julianday(t.LastPlayedUtc) < julianday($historyCutoff)
                    AND NOT EXISTS (SELECT 1 FROM ListeningSessions active WHERE active.TrackId=t.Id AND active.EndedUtc IS NULL)),
                  (SELECT COUNT(*) FROM ListeningSessions
                    WHERE (EndedUtc IS NOT NULL AND julianday(EndedUtc) < julianday($sessionCutoff))
                       OR TrackId IN (SELECT t.Id FROM Tracks t WHERE julianday(t.LastPlayedUtc) < julianday($historyCutoff)
                         AND NOT EXISTS (SELECT 1 FROM ListeningSessions active WHERE active.TrackId=t.Id AND active.EndedUtc IS NULL))),
                  (SELECT COUNT(*) FROM DailyListening
                    WHERE PlayDateUtc < $dailyCutoff
                       OR TrackId IN (SELECT t.Id FROM Tracks t WHERE julianday(t.LastPlayedUtc) < julianday($historyCutoff)
                         AND NOT EXISTS (SELECT 1 FROM ListeningSessions active WHERE active.TrackId=t.Id AND active.EndedUtc IS NULL)));
                """;
            count.Parameters.AddWithValue("$historyCutoff", historyCutoff);
            count.Parameters.AddWithValue("$sessionCutoff", sessionCutoff);
            count.Parameters.AddWithValue("$dailyCutoff", dailyCutoff);
            await using var reader = await count.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) return (0, 0, 0, null);
            expiredTracks = reader.GetInt32(0);
            expiredSessions = reader.GetInt32(1);
            expiredDailyEntries = reader.GetInt32(2);
        }

        if (expiredTracks + expiredSessions + expiredDailyEntries == 0)
            return (0, 0, 0, null);

        var backupDirectory = Path.Combine(SettingsService.AppDir, "backups");
        Directory.CreateDirectory(backupDirectory);
        var backupPath = Path.Combine(backupDirectory, $"before-auto-cleanup-{now:yyyyMMdd-HHmmss-fff}.db");
        await CreateBackupAsync(backupPath);

        await using (var db = new SqliteConnection(ConnectionString))
        {
            await db.OpenAsync();
            using var tx = db.BeginTransaction();

            await using (var sessions = db.CreateCommand())
            {
                sessions.Transaction = tx;
                sessions.CommandText = """
                    DELETE FROM ListeningSessions
                    WHERE (EndedUtc IS NOT NULL AND julianday(EndedUtc) < julianday($sessionCutoff))
                       OR TrackId IN (SELECT t.Id FROM Tracks t WHERE julianday(t.LastPlayedUtc) < julianday($historyCutoff)
                         AND NOT EXISTS (SELECT 1 FROM ListeningSessions active WHERE active.TrackId=t.Id AND active.EndedUtc IS NULL));
                    """;
                sessions.Parameters.AddWithValue("$sessionCutoff", sessionCutoff);
                sessions.Parameters.AddWithValue("$historyCutoff", historyCutoff);
                expiredSessions = await sessions.ExecuteNonQueryAsync();
            }

            await using (var daily = db.CreateCommand())
            {
                daily.Transaction = tx;
                daily.CommandText = """
                    DELETE FROM DailyListening
                    WHERE PlayDateUtc < $dailyCutoff
                       OR TrackId IN (SELECT t.Id FROM Tracks t WHERE julianday(t.LastPlayedUtc) < julianday($historyCutoff)
                         AND NOT EXISTS (SELECT 1 FROM ListeningSessions active WHERE active.TrackId=t.Id AND active.EndedUtc IS NULL));
                    """;
                daily.Parameters.AddWithValue("$dailyCutoff", dailyCutoff);
                daily.Parameters.AddWithValue("$historyCutoff", historyCutoff);
                expiredDailyEntries = await daily.ExecuteNonQueryAsync();
            }

            await using (var tracks = db.CreateCommand())
            {
                tracks.Transaction = tx;
                tracks.CommandText = "DELETE FROM Tracks WHERE julianday(LastPlayedUtc) < julianday($historyCutoff) AND NOT EXISTS (SELECT 1 FROM ListeningSessions active WHERE active.TrackId=Tracks.Id AND active.EndedUtc IS NULL);";
                tracks.Parameters.AddWithValue("$historyCutoff", historyCutoff);
                expiredTracks = await tracks.ExecuteNonQueryAsync();
            }

            tx.Commit();
        }

        return (expiredTracks, expiredSessions, expiredDailyEntries, backupPath);
    }

    // Compatibility method for older callers. New playback code should use session methods.
    public async Task AddListeningTimeAsync(long trackId, int seconds)
    {
        if (trackId <= 0 || seconds <= 0) return;
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE Tracks SET TotalSeconds = TotalSeconds + $seconds WHERE Id = $id";
        cmd.Parameters.AddWithValue("$seconds", seconds);
        cmd.Parameters.AddWithValue("$id", trackId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<HistoryItem>> GetTracksAsync(string orderBy = "recent", int limit = 500, string? search = null, int days = 0, bool favoritesOnly = false)
    {
        var result = new List<HistoryItem>();
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        var order = orderBy switch
        {
            "plays" => "PlayCount DESC, TotalSeconds DESC, LastPlayedUtc DESC",
            "time" => "TotalSeconds DESC, PlayCount DESC, LastPlayedUtc DESC",
            "name" => "Title COLLATE NOCASE ASC, Artist COLLATE NOCASE ASC",
            _ => "LastPlayedUtc DESC"
        };
        var whereParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(search))
        {
            whereParts.Add("(Title LIKE $q OR Artist LIKE $q)");
            cmd.Parameters.AddWithValue("$q", "%" + search.Trim() + "%");
        }
        if (days > 0)
        {
            whereParts.Add("LastPlayedUtc >= $since");
            cmd.Parameters.AddWithValue("$since", DateTime.UtcNow.AddDays(-days).ToString("O", CultureInfo.InvariantCulture));
        }
        if (favoritesOnly) whereParts.Add("IsFavorite=1");
        var where = whereParts.Count > 0 ? "WHERE " + string.Join(" AND ", whereParts) : "";
        cmd.CommandText = $"""
            SELECT Id, Title, Artist, PlayCount, TotalSeconds, LastPlayedUtc, IsFavorite
            FROM Tracks {where} ORDER BY {order} LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 5000));
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            result.Add(new HistoryItem
            {
                Id = reader.GetInt64(0), Title = reader.GetString(1), Artist = reader.GetString(2),
                PlayCount = reader.GetInt32(3), TotalSeconds = reader.GetInt64(4),
                LastPlayedUtc = ParseUtc(reader.GetString(5)),
                IsFavorite = reader.GetInt32(6) != 0
            });
        }
        return result;
    }

    public async Task<List<ArtistStat>> GetTopArtistsAsync(int limit = 50, int days = 0)
    {
        var result = new List<ArtistStat>();
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        if (days > 0)
        {
            cmd.CommandText = """
                SELECT t.Artist, SUM(d.PlayCount), SUM(d.TotalSeconds), COUNT(DISTINCT t.Id)
                FROM DailyListening d JOIN Tracks t ON t.Id=d.TrackId
                WHERE d.PlayDateUtc >= $since
                GROUP BY t.Artist ORDER BY SUM(d.TotalSeconds) DESC, SUM(d.PlayCount) DESC LIMIT $limit
                """;
            cmd.Parameters.AddWithValue("$since", DateTime.UtcNow.Date.AddDays(-days + 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        else
        {
            cmd.CommandText = """
                SELECT Artist, SUM(PlayCount), SUM(TotalSeconds), COUNT(*)
                FROM Tracks GROUP BY Artist ORDER BY SUM(TotalSeconds) DESC, SUM(PlayCount) DESC LIMIT $limit
                """;
        }
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result.Add(new ArtistStat { Artist = reader.GetString(0), PlayCount = reader.GetInt32(1), TotalSeconds = reader.GetInt64(2), TrackCount = reader.GetInt32(3) });
        return result;
    }

    /// <summary>Возвращает непрерывный диапазон дней; старые агрегированные секунды не размазываются по датам.</summary>
    public async Task<List<DayStat>> GetDailyStatsAsync(int days = 30)
    {
        days = Math.Clamp(days, 1, 366);
        var from = DateTime.UtcNow.Date.AddDays(-days + 1);
        var byDay = new Dictionary<string, DayStat>(StringComparer.Ordinal);
        await using (var db = new SqliteConnection(ConnectionString))
        {
            await db.OpenAsync();
            await using var cmd = db.CreateCommand();
            cmd.CommandText = """
                SELECT PlayDateUtc, COUNT(*) AS Tracks, SUM(PlayCount) AS Plays, SUM(TotalSeconds) AS Seconds
                FROM DailyListening WHERE PlayDateUtc >= $from
                GROUP BY PlayDateUtc ORDER BY PlayDateUtc
                """;
            cmd.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var day = reader.GetString(0);
                byDay[day] = new DayStat { Day = day, TrackCount = reader.GetInt32(1), PlayCount = reader.GetInt32(2), TotalSeconds = reader.GetInt64(3) };
            }
        }
        return Enumerable.Range(0, days).Select(offset =>
        {
            var key = from.AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return byDay.TryGetValue(key, out var stat) ? stat : new DayStat { Day = key };
        }).ToList();
    }

    public async Task<List<CalendarDay>> GetCalendarDaysAsync(int year, int month)
    {
        var first = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var offset = ((int)first.DayOfWeek + 6) % 7; // Monday first
        var start = first.AddDays(-offset);
        var end = start.AddDays(42);
        var stats = new Dictionary<string, DayStat>(StringComparer.Ordinal);

        await using (var db = new SqliteConnection(ConnectionString))
        {
            await db.OpenAsync();
            await using var cmd = db.CreateCommand();
            cmd.CommandText = """
                SELECT PlayDateUtc, COUNT(*), SUM(PlayCount), SUM(TotalSeconds)
                FROM DailyListening WHERE PlayDateUtc >= $from AND PlayDateUtc < $to
                GROUP BY PlayDateUtc
                """;
            cmd.Parameters.AddWithValue("$from", start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$to", end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var key = reader.GetString(0);
                stats[key] = new DayStat { Day = key, TrackCount = reader.GetInt32(1), PlayCount = reader.GetInt32(2), TotalSeconds = reader.GetInt64(3) };
            }
        }

        var max = Math.Max(1, stats.Values.Select(x => x.TotalSeconds).DefaultIfEmpty(0).Max());
        var today = DateTime.UtcNow.Date;
        return Enumerable.Range(0, 42).Select(i =>
        {
            var date = start.AddDays(i);
            var key = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            stats.TryGetValue(key, out var stat);
            var seconds = stat?.TotalSeconds ?? 0;
            var level = seconds <= 0 ? 0 : Math.Clamp((int)Math.Ceiling(seconds / (double)max * 4), 1, 4);
            return new CalendarDay
            {
                Date = date, DayNumber = date.Day.ToString(CultureInfo.InvariantCulture),
                TotalSeconds = seconds, PlayCount = stat?.PlayCount ?? 0, TrackCount = stat?.TrackCount ?? 0,
                IsCurrentMonth = date.Month == month, IsToday = date.Date == today, Level = level
            };
        }).ToList();
    }

    public async Task<(int tracks, int plays, long totalSeconds)> GetSummaryAsync()
    {
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*), COALESCE(SUM(PlayCount),0), COALESCE(SUM(TotalSeconds),0) FROM Tracks";
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt64(2)) : (0, 0, 0);
    }

    public async Task<bool> ToggleFavoriteAsync(long id)
    {
        if (id <= 0) return false;
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE Tracks SET IsFavorite=CASE WHEN IsFavorite=1 THEN 0 ELSE 1 END WHERE Id=$id RETURNING IsFavorite";
        cmd.Parameters.AddWithValue("$id", id);
        var value = await cmd.ExecuteScalarAsync();
        return value is not null && Convert.ToInt32(value, CultureInfo.InvariantCulture) != 0;
    }

    public async Task DeleteTrackAsync(long id)
    {
        if (id <= 0) return;
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        using var tx = db.BeginTransaction();
        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM ListeningSessions WHERE TrackId=$id; DELETE FROM DailyListening WHERE TrackId=$id; DELETE FROM Tracks WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
        tx.Commit();
    }

    public async Task ClearAllAsync()
    {
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        using var tx = db.BeginTransaction();
        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM ListeningSessions; DELETE FROM DailyListening; DELETE FROM Tracks;";
        await cmd.ExecuteNonQueryAsync();
        tx.Commit();
    }

    public async Task<string> ExportCsvAsync()
    {
        var items = await GetTracksAsync("recent", 5000);
        var sb = new StringBuilder("Title,Artist,PlayCount,TotalSeconds,IsFavorite,LastPlayedLocal\r\n");
        foreach (var t in items)
            sb.Append(Csv(t.Title)).Append(',').Append(Csv(t.Artist)).Append(',').Append(t.PlayCount).Append(',')
              .Append(t.TotalSeconds).Append(',').Append(t.IsFavorite ? 1 : 0).Append(',').Append(Csv(t.LastPlayedLocal)).Append("\r\n");
        return sb.ToString();
    }

    public async Task<string> ExportJsonAsync()
    {
        var items = await GetTracksAsync("recent", 5000);
        return System.Text.Json.JsonSerializer.Serialize(items.Select(t => new
        {
            t.Title, t.Artist, t.PlayCount, t.TotalSeconds, t.IsFavorite, LastPlayed = t.LastPlayedLocal
        }), new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    public async Task CreateBackupAsync(string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        if (string.Equals(Path.GetFullPath(destinationPath), Path.GetFullPath(_dbPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Нельзя сохранить резервную копию поверх рабочей базы данных.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPath))!);
        await using var source = new SqliteConnection(ConnectionString);
        await source.OpenAsync();
        await using var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destinationPath, Pooling = false }.ToString());
        await destination.OpenAsync();
        source.BackupDatabase(destination);
    }

    public async Task RestoreBackupAsync(string backupPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        var sourcePath = Path.GetFullPath(backupPath);
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Файл резервной копии не найден", sourcePath);
        if (string.Equals(sourcePath, Path.GetFullPath(_dbPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Нельзя восстановить базу из самой себя.");

        await using (var check = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sourcePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        {
            await check.OpenAsync();
            await using var integrity = check.CreateCommand();
            integrity.CommandText = "PRAGMA integrity_check;";
            var result = Convert.ToString(await integrity.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Резервная копия повреждена: " + result);
            var requiredColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var schema = check.CreateCommand())
            {
                schema.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='Tracks'";
                if (Convert.ToInt64(await schema.ExecuteScalarAsync(), CultureInfo.InvariantCulture) != 1)
                    throw new InvalidDataException("Выбранный файл не содержит таблицу истории Tracks.");
            }
            await using (var columns = check.CreateCommand())
            {
                columns.CommandText = "PRAGMA table_info(Tracks)";
                await using var reader = await columns.ExecuteReaderAsync();
                while (await reader.ReadAsync()) requiredColumns.Add(reader.GetString(1));
            }
            foreach (var required in new[] { "Id", "Title", "Artist", "PlayCount", "TotalSeconds", "FirstPlayedUtc", "LastPlayedUtc" })
                if (!requiredColumns.Contains(required))
                    throw new InvalidDataException($"В резервной копии отсутствует столбец Tracks.{required}.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_dbPath)!);
        var temporary = _dbPath + ".restore";
        File.Copy(sourcePath, temporary, true);
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath + "-wal"); } catch { }
        try { File.Delete(_dbPath + "-shm"); } catch { }
        File.Move(temporary, _dbPath, true);
        await EnsureAdditionalSchemaAsync();
    }

    private async Task EnsureAdditionalSchemaAsync()
    {
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS ListeningSessions(
              Id INTEGER PRIMARY KEY AUTOINCREMENT, TrackId INTEGER NOT NULL,
              StartedUtc TEXT NOT NULL, EndedUtc TEXT NULL, DurationSeconds INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS DailyListening(
              PlayDateUtc TEXT NOT NULL, TrackId INTEGER NOT NULL,
              PlayCount INTEGER NOT NULL DEFAULT 0, TotalSeconds INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY(PlayDateUtc, TrackId)
            );
            CREATE INDEX IF NOT EXISTS IX_Tracks_LastPlayedUtc ON Tracks(LastPlayedUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_Tracks_TotalSeconds ON Tracks(TotalSeconds DESC);
            CREATE INDEX IF NOT EXISTS IX_Tracks_Artist ON Tracks(Artist);
            CREATE INDEX IF NOT EXISTS IX_ListeningSessions_StartedUtc ON ListeningSessions(StartedUtc DESC);
            CREATE INDEX IF NOT EXISTS IX_ListeningSessions_TrackId ON ListeningSessions(TrackId);
            CREATE INDEX IF NOT EXISTS IX_DailyListening_TrackId ON DailyListening(TrackId);
            """;
        await cmd.ExecuteNonQueryAsync();
        await EnsureTrackColumnsAsync(db);
        CloseInterruptedSessions(db);
    }

    private static async Task EnsureTrackColumnsAsync(SqliteConnection db)
    {
        var hasFavorite = false;
        await using (var columns = db.CreateCommand())
        {
            columns.CommandText = "PRAGMA table_info(Tracks)";
            await using var reader = await columns.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                if (string.Equals(reader.GetString(1), "IsFavorite", StringComparison.OrdinalIgnoreCase))
                    hasFavorite = true;
        }
        if (!hasFavorite)
        {
            await using var alter = db.CreateCommand();
            alter.CommandText = "ALTER TABLE Tracks ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0";
            await alter.ExecuteNonQueryAsync();
        }
    }

    private static string Normalize(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    private static DateTime ParseUtc(string value) => DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
    private static string Csv(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
}
