"""SQLite regression tests for the v0.6 -> v1.1.0 data contract.

The app's data layer uses Microsoft.Data.Sqlite; these tests execute equivalent
SQLite statements with Python's sqlite3 to validate migration and transactional
invariants without Windows/.NET being available in the source-review container.
"""
import sqlite3
from datetime import datetime, timedelta, timezone


def make_connection():
    db = sqlite3.connect(":memory:")
    db.execute("PRAGMA foreign_keys=ON")
    db.executescript("""
    CREATE TABLE Tracks(
      Id INTEGER PRIMARY KEY AUTOINCREMENT,
      Title TEXT NOT NULL,
      Artist TEXT NOT NULL,
      PlayCount INTEGER NOT NULL DEFAULT 1,
      TotalSeconds INTEGER NOT NULL DEFAULT 0,
      FirstPlayedUtc TEXT NOT NULL,
      LastPlayedUtc TEXT NOT NULL,
      UNIQUE(Title, Artist)
    );
    CREATE INDEX IX_Tracks_LastPlayedUtc ON Tracks(LastPlayedUtc DESC);
    CREATE INDEX IX_Tracks_TotalSeconds ON Tracks(TotalSeconds DESC);
    CREATE INDEX IX_Tracks_Artist ON Tracks(Artist);
    CREATE TABLE ListeningSessions(
      Id INTEGER PRIMARY KEY AUTOINCREMENT,
      TrackId INTEGER NOT NULL,
      StartedUtc TEXT NOT NULL,
      EndedUtc TEXT NULL,
      DurationSeconds INTEGER NOT NULL DEFAULT 0
    );
    CREATE INDEX IX_ListeningSessions_StartedUtc ON ListeningSessions(StartedUtc DESC);
    CREATE INDEX IX_ListeningSessions_TrackId ON ListeningSessions(TrackId);
    CREATE TABLE DailyListening(
      PlayDateUtc TEXT NOT NULL,
      TrackId INTEGER NOT NULL,
      PlayCount INTEGER NOT NULL DEFAULT 0,
      TotalSeconds INTEGER NOT NULL DEFAULT 0,
      PRIMARY KEY(PlayDateUtc, TrackId)
    );
    CREATE INDEX IX_DailyListening_TrackId ON DailyListening(TrackId);
    """)
    return db


def add_track(db, title, artist, when):
    db.execute("""INSERT INTO Tracks(Title,Artist,PlayCount,TotalSeconds,FirstPlayedUtc,LastPlayedUtc)
                  VALUES(?,?,1,0,?,?)
                  ON CONFLICT(Title,Artist) DO UPDATE SET
                    PlayCount=Tracks.PlayCount+1, LastPlayedUtc=excluded.LastPlayedUtc""",
               (title, artist, when, when))
    return db.execute("SELECT Id FROM Tracks WHERE Title=? AND Artist=?", (title, artist)).fetchone()[0]


def start_session(db, track_id, started):
    exists = db.execute("SELECT 1 FROM Tracks WHERE Id=?", (track_id,)).fetchone()
    if not exists:
        return 0
    cur = db.execute("INSERT INTO ListeningSessions(TrackId,StartedUtc) VALUES(?,?)", (track_id, started.isoformat()))
    session_id = cur.lastrowid
    day = started.strftime("%Y-%m-%d")
    db.execute("""INSERT INTO DailyListening(PlayDateUtc,TrackId,PlayCount,TotalSeconds)
                  VALUES(?,?,1,0)
                  ON CONFLICT(PlayDateUtc,TrackId) DO UPDATE SET PlayCount=DailyListening.PlayCount+1""",
               (day, track_id))
    return session_id


def add_time(db, session_id, track_id, seconds, segment_start):
    if session_id <= 0 or track_id <= 0 or seconds <= 0:
        return
    seconds = max(1, min(seconds, 30))
    changed = db.execute("""UPDATE ListeningSessions SET DurationSeconds=DurationSeconds+?
                           WHERE Id=? AND TrackId=? AND EndedUtc IS NULL""", (seconds, session_id, track_id)).rowcount
    if changed == 0:
        return
    changed = db.execute("UPDATE Tracks SET TotalSeconds=TotalSeconds+? WHERE Id=?", (seconds, track_id)).rowcount
    if changed == 0:
        raise RuntimeError("track disappeared while session was being recorded")

    cursor = segment_start.astimezone(timezone.utc)
    remaining = seconds
    while remaining:
        midnight = datetime.combine(cursor.date() + timedelta(days=1), datetime.min.time(), tzinfo=timezone.utc)
        seconds_to_midnight = (midnight - cursor).total_seconds()
        until_midnight = int(seconds_to_midnight + 0.999999)
        chunk = max(1, min(remaining, until_midnight))
        day = cursor.strftime("%Y-%m-%d")
        db.execute("""INSERT INTO DailyListening(PlayDateUtc,TrackId,PlayCount,TotalSeconds)
                      VALUES(?,?,0,?)
                      ON CONFLICT(PlayDateUtc,TrackId) DO UPDATE SET
                        TotalSeconds=DailyListening.TotalSeconds+excluded.TotalSeconds""",
                   (day, track_id, chunk))
        cursor += timedelta(seconds=chunk)
        remaining -= chunk


def test_legacy_v06_totals_and_favorite_migration():
    db = make_connection()
    db.execute("""INSERT INTO Tracks(Title,Artist,PlayCount,TotalSeconds,FirstPlayedUtc,LastPlayedUtc)
                 VALUES('Legacy track','Legacy artist',4,900,'2026-01-01T00:00:00Z','2026-11-25T10:00:00Z')""")
    db.execute("ALTER TABLE Tracks ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0")
    old = db.execute("SELECT PlayCount,TotalSeconds,IsFavorite FROM Tracks WHERE Title='Legacy track'").fetchone()
    assert old == (4, 900, 0), old
    assert db.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
    print("PASS: v0.6 Tracks totals survive additive favorite migration")


def test_old_history_migration_transaction():
    db = make_connection()
    db.execute("ALTER TABLE Tracks ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0")
    db.execute("CREATE TABLE History(Title TEXT,Artist TEXT,DurationSeconds INTEGER,PlayedAtUtc TEXT)")
    db.executemany("INSERT INTO History VALUES(?,?,?,?)", [
        ("Song A", "Artist", 10, "2026-01-01T00:00:00Z"),
        ("Song A", "Artist", 20, "2026-01-02T00:00:00Z"),
    ])
    db.commit()
    # Exact migration pattern from HistoryService, wrapped in a transaction.
    db.execute("BEGIN")
    try:
        db.execute("""INSERT INTO Tracks(Title,Artist,PlayCount,TotalSeconds,FirstPlayedUtc,LastPlayedUtc)
                    SELECT Title,Artist,COUNT(*),COALESCE(SUM(DurationSeconds),0),MIN(PlayedAtUtc),MAX(PlayedAtUtc)
                    FROM History GROUP BY Title,Artist
                    ON CONFLICT(Title,Artist) DO UPDATE SET
                      PlayCount=PlayCount+excluded.PlayCount,
                      TotalSeconds=TotalSeconds+excluded.TotalSeconds,
                      FirstPlayedUtc=CASE WHEN excluded.FirstPlayedUtc<FirstPlayedUtc THEN excluded.FirstPlayedUtc ELSE FirstPlayedUtc END,
                      LastPlayedUtc=CASE WHEN excluded.LastPlayedUtc>LastPlayedUtc THEN excluded.LastPlayedUtc ELSE LastPlayedUtc END""")
        db.execute("DROP TABLE History")
        db.commit()
    except Exception:
        db.rollback()
        raise
    migrated = db.execute("SELECT PlayCount,TotalSeconds FROM Tracks WHERE Title='Song A'").fetchone()
    assert migrated == (2, 30), migrated
    assert db.execute("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='History'").fetchone()[0] == 0
    print("PASS: older History rows migrate once inside a transaction")


def test_session_accounting_across_midnight():
    db = make_connection()
    db.execute("ALTER TABLE Tracks ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0")
    start = datetime(2026, 11, 26, 23, 59, 58, tzinfo=timezone.utc)
    track_id = add_track(db, "Boundary test", "Test artist", start.isoformat())
    session_id = start_session(db, track_id, start)
    add_time(db, session_id, track_id, 5, start)
    db.execute("UPDATE ListeningSessions SET EndedUtc=? WHERE Id=?", ((start + timedelta(seconds=5)).isoformat(), session_id))
    db.commit()
    by_day = dict(db.execute("SELECT PlayDateUtc,TotalSeconds FROM DailyListening WHERE TrackId=?", (track_id,)).fetchall())
    assert by_day == {"2026-11-26": 2, "2026-11-27": 3}, by_day
    session_seconds = db.execute("SELECT DurationSeconds FROM ListeningSessions WHERE Id=?", (session_id,)).fetchone()[0]
    track_seconds = db.execute("SELECT TotalSeconds FROM Tracks WHERE Id=?", (track_id,)).fetchone()[0]
    daily_seconds = db.execute("SELECT SUM(TotalSeconds) FROM DailyListening WHERE TrackId=?", (track_id,)).fetchone()[0]
    assert (session_seconds, track_seconds, daily_seconds) == (5, 5, 5)
    print("PASS: five seconds spanning UTC midnight split as 2s + 3s consistently")


def test_nonexistent_track_and_closed_session_guards():
    db = make_connection()
    db.execute("ALTER TABLE Tracks ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0")
    assert start_session(db, 777, datetime.now(timezone.utc)) == 0
    track_id = add_track(db, "Song", "Artist", "2026-11-27T00:00:00Z")
    session_id = start_session(db, track_id, datetime(2026, 11, 27, tzinfo=timezone.utc))
    db.execute("UPDATE ListeningSessions SET EndedUtc='2026-11-27T00:01:00Z' WHERE Id=?", (session_id,))
    add_time(db, session_id, track_id, 8, datetime(2026, 11, 27, tzinfo=timezone.utc))
    assert db.execute("SELECT DurationSeconds FROM ListeningSessions WHERE Id=?", (session_id,)).fetchone()[0] == 0
    assert db.execute("SELECT TotalSeconds FROM Tracks WHERE Id=?", (track_id,)).fetchone()[0] == 0
    print("PASS: nonexistent tracks and already closed sessions cannot accrue time")


def test_atomic_delete_contract_and_backup_integrity():
    db = make_connection()
    db.execute("ALTER TABLE Tracks ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0")
    track_id = add_track(db, "Delete me", "Artist", "2026-11-27T00:00:00Z")
    session_id = start_session(db, track_id, datetime(2026, 11, 27, tzinfo=timezone.utc))
    db.commit()
    db.execute("BEGIN")
    db.execute("DELETE FROM ListeningSessions WHERE TrackId=?", (track_id,))
    db.execute("DELETE FROM DailyListening WHERE TrackId=?", (track_id,))
    db.execute("DELETE FROM Tracks WHERE Id=?", (track_id,))
    db.commit()
    assert db.execute("SELECT COUNT(*) FROM Tracks WHERE Id=?", (track_id,)).fetchone()[0] == 0
    assert db.execute("SELECT COUNT(*) FROM ListeningSessions WHERE Id=?", (session_id,)).fetchone()[0] == 0
    assert db.execute("SELECT COUNT(*) FROM DailyListening WHERE TrackId=?", (track_id,)).fetchone()[0] == 0

    backup = sqlite3.connect(":memory:")
    db.backup(backup)
    assert backup.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
    assert backup.execute("SELECT COUNT(*) FROM Tracks").fetchone()[0] == 0
    print("PASS: related rows are removed together and SQLite backup integrity is valid")



def test_history_sort_orders():
    db = make_connection()
    when = "2026-11-27T00:00:00Z"
    db.executemany(
        "INSERT INTO Tracks(Title,Artist,PlayCount,TotalSeconds,FirstPlayedUtc,LastPlayedUtc) VALUES(?,?,?,?,?,?)",
        [
            ("zebra", "Artist B", 2, 800, when, when),
            ("Alpha", "Artist C", 9, 300, when, when),
            ("alpha", "Artist A", 3, 500, when, when),
        ],
    )
    by_time = [r[0] for r in db.execute(
        "SELECT Title FROM Tracks ORDER BY TotalSeconds DESC, PlayCount DESC, LastPlayedUtc DESC"
    )]
    by_plays = [r[0] for r in db.execute(
        "SELECT Title FROM Tracks ORDER BY PlayCount DESC, TotalSeconds DESC, LastPlayedUtc DESC"
    )]
    by_name = [r[0] for r in db.execute(
        "SELECT Title FROM Tracks ORDER BY Title COLLATE NOCASE ASC, Artist COLLATE NOCASE ASC"
    )]
    assert by_time == ["zebra", "alpha", "Alpha"], by_time
    assert by_plays == ["Alpha", "alpha", "zebra"], by_plays
    assert by_name == ["alpha", "Alpha", "zebra"], by_name
    print("PASS: history sorting by listening time, play count and case-insensitive title")

def test_favorite_and_analytics_aggregate():
    db = make_connection()
    db.execute("ALTER TABLE Tracks ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0")
    track_id = add_track(db, "Favorite track", "Artist", "2026-11-27T00:00:00Z")
    db.execute("UPDATE Tracks SET IsFavorite=1 WHERE Id=?", (track_id,))
    assert db.execute("SELECT IsFavorite FROM Tracks WHERE Id=?", (track_id,)).fetchone()[0] == 1
    session = start_session(db, track_id, datetime(2026, 11, 27, tzinfo=timezone.utc))
    base = datetime(2026, 11, 27, tzinfo=timezone.utc)
    add_time(db, session, track_id, 30, base)
    add_time(db, session, track_id, 30, base + timedelta(seconds=30))
    add_time(db, session, track_id, 15, base + timedelta(seconds=60))
    row = db.execute("SELECT SUM(PlayCount),SUM(TotalSeconds) FROM DailyListening WHERE TrackId=?", (track_id,)).fetchone()
    assert row == (1, 75), row
    assert db.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
    print("PASS: local favorites, daily aggregates and database integrity")


def cleanup_expired(db, now):
    """Mirror HistoryService retention: 30-day tracks/daily stats, 15-day closed sessions."""
    history_cutoff = (now - timedelta(days=30)).isoformat()
    session_cutoff = (now - timedelta(days=15)).isoformat()
    daily_cutoff = (now.date() - timedelta(days=29)).strftime("%Y-%m-%d")
    sessions = db.execute("""DELETE FROM ListeningSessions
        WHERE (EndedUtc IS NOT NULL AND julianday(EndedUtc) < julianday(?))
           OR TrackId IN (SELECT t.Id FROM Tracks t WHERE julianday(t.LastPlayedUtc) < julianday(?)
               AND NOT EXISTS (SELECT 1 FROM ListeningSessions active WHERE active.TrackId=t.Id AND active.EndedUtc IS NULL))""",
        (session_cutoff, history_cutoff)).rowcount
    daily = db.execute("""DELETE FROM DailyListening
        WHERE PlayDateUtc < ?
           OR TrackId IN (SELECT t.Id FROM Tracks t WHERE julianday(t.LastPlayedUtc) < julianday(?)
               AND NOT EXISTS (SELECT 1 FROM ListeningSessions active WHERE active.TrackId=t.Id AND active.EndedUtc IS NULL))""",
        (daily_cutoff, history_cutoff)).rowcount
    tracks = db.execute("""DELETE FROM Tracks WHERE julianday(LastPlayedUtc) < julianday(?)
        AND NOT EXISTS (SELECT 1 FROM ListeningSessions active WHERE active.TrackId=Tracks.Id AND active.EndedUtc IS NULL)""",
        (history_cutoff,)).rowcount
    return tracks, sessions, daily


def test_automatic_history_retention_30_and_15_days():
    db = make_connection()
    db.execute("ALTER TABLE Tracks ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0")
    now = datetime(2026, 12, 15, 12, 0, tzinfo=timezone.utc)
    active_track = add_track(db, "Recent track", "Artist", (now - timedelta(days=20)).isoformat())
    expired_track = add_track(db, "Expired track", "Artist", (now - timedelta(days=31)).isoformat())
    live_track = add_track(db, "Long-running live track", "Artist", (now - timedelta(days=31)).isoformat())

    old_session = start_session(db, active_track, now - timedelta(days=16))
    db.execute("UPDATE ListeningSessions SET EndedUtc=? WHERE Id=?",
               ((now - timedelta(days=16) + timedelta(minutes=3)).isoformat(), old_session))
    recent_session = start_session(db, active_track, now - timedelta(days=14))
    db.execute("UPDATE ListeningSessions SET EndedUtc=? WHERE Id=?",
               ((now - timedelta(days=14) + timedelta(minutes=3)).isoformat(), recent_session))
    expired_track_session = start_session(db, expired_track, now - timedelta(days=31))
    live_session = start_session(db, live_track, now - timedelta(days=31))  # deliberately left open
    db.execute("UPDATE ListeningSessions SET EndedUtc=? WHERE Id=?",
               ((now - timedelta(days=31) + timedelta(minutes=3)).isoformat(), expired_track_session))

    # Isolate the explicit daily-retention fixtures from session-start aggregates.
    db.execute("DELETE FROM DailyListening")
    db.executemany("INSERT INTO DailyListening(PlayDateUtc,TrackId,PlayCount,TotalSeconds) VALUES(?,?,1,60)", [
        ((now.date() - timedelta(days=31)).strftime("%Y-%m-%d"), active_track),
        ((now.date() - timedelta(days=20)).strftime("%Y-%m-%d"), active_track),
        ((now.date() - timedelta(days=20)).strftime("%Y-%m-%d"), expired_track),
    ])

    removed_tracks, removed_sessions, removed_daily = cleanup_expired(db, now)
    assert removed_tracks == 1, removed_tracks
    assert removed_sessions == 2, removed_sessions
    assert removed_daily == 2, removed_daily
    assert db.execute("SELECT COUNT(*) FROM Tracks").fetchone()[0] == 2
    assert db.execute("SELECT Id FROM ListeningSessions ORDER BY Id").fetchall() == [(recent_session,), (live_session,)]
    assert db.execute("SELECT PlayDateUtc FROM DailyListening").fetchall() == [
        ((now.date() - timedelta(days=20)).strftime("%Y-%m-%d"),)
    ]
    assert db.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
    print("PASS: retention cutoffs and protection of an active session/track")


if __name__ == "__main__":
    test_legacy_v06_totals_and_favorite_migration()
    test_old_history_migration_transaction()
    test_session_accounting_across_midnight()
    test_nonexistent_track_and_closed_session_guards()
    test_atomic_delete_contract_and_backup_integrity()
    test_history_sort_orders()
    test_favorite_and_analytics_aggregate()
    test_automatic_history_retention_30_and_15_days()
    print("ALL SQLITE REGRESSION TESTS PASSED")
