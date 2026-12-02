# Интеграция Yandex Music Controller в Aether

Документ описывает, как использовать этот проект как **умный виджет Яндекс.Музыки** внутри оболочки Aether (см. `Aether_docs/`).

## Роль в архитектуре Aether

Согласно `02_ARCHITECTURE.md` и `05_INTEGRATIONS.md`:

- Виджет находится в **Integration Layer → YandexMusic Widget**
- Это **встроенный** компонент рабочего стола Aether, а не просто запуск внешнего окна
- Полностью подчиняется текущей Theme Pack (Warhammer 40k / Crimson / Warface)
- Должен продолжать работать даже если Steam / Discord / браузер недоступны

## Что уже готово в этом репозитории

| Компонент | Статус | Примечание |
|-----------|--------|------------|
| GSMTC-сессия (управление воспроизведением) | ✅ | `MediaSessionService` |
| История прослушиваний + SQLite | ✅ | `HistoryService` + миграции |
| Статистика (30 дней, календарь, топ) | ✅ | Вкладка Statistics |
| Мини-плеер (плавающий) | ✅ | `MiniPlayerWindow` |
| Горячие клавиши | ✅ | `HotkeyService` |
| Трей + уведомления | ✅ | Можно отключать при встраивании |
| **Theme Engine под Aether** | ✅ | `ThemeService.ApplyAetherTheme()` |
| Тема Warhammer 40k | ✅ | Полная палитра |
| Тема Crimson | ✅ | Полная палитра |
| Тема Warface | ✅ | Полная палитра |

## Как встроить виджет в Aether

### Вариант A (рекомендуемый) — общий процесс + UserControl

1. Добавьте проект `YandexMusicController` как проект/библиотеку в solution Aether.
2. Вынесите UI мини-плеера в `UserControl` (можно оставить `MiniPlayerWindow` как обёртку).
3. В Desktop Layer Aether создайте контейнер для виджета и добавьте контрол.
4. При смене темы в Theme Engine Aether вызывайте:

```csharp
YandexMusicController.Services.ThemeService.ApplyAetherTheme(themeId);
// themeId = "warhammer" | "crimson" | "warface"
```

5. Управление (Previous / Next / PlayPause / Seek) уже доступно через статический `MediaCommands` и через `MediaSessionService`.

### Вариант B — отдельный процесс + IPC (проще на старте)

- Aether запускает `YandexMusicController.exe --background --aether-theme=warhammer`
- Мини-плеер показывается поверх оболочки
- Смена темы передаётся через файл настроек или named pipe (можно добавить позже)

## Публичный API, который уже можно использовать

```csharp
// Инициализация (один раз)
var media = new MediaSessionService();
await media.InitializeAsync();
media.MediaChanged += OnTrackChanged;
media.StartPolling();

// Текущий трек
TrackInfo? track = await media.GetCurrentTrackAsync();

// Команды
await media.PreviousAsync();
await media.NextAsync();
await media.TogglePlayPauseAsync();
await media.SeekAsync(0.42);          // 0.0 – 1.0
await media.ToggleShuffleAsync();
await media.CycleRepeatAsync();

// История
var history = new HistoryService();
// ... методы для записи сессий и запросов топа

// Тема
ThemeService.ApplyAetherTheme("warhammer");
ThemeService.ApplyAetherTheme("crimson");
ThemeService.ApplyAetherTheme("warface");
ThemeService.ApplyAccent("yellow");   // legacy
```

## Рекомендации по отказоустойчивости (FR-I6)

- Если Яндекс.Музыка не запущена или GSMTC недоступен — виджет просто показывает «Нет воспроизведения».
- Падение MediaSessionService не должно ронять Desktop Layer Aether.
- Все вызовы обёрнуты в try/catch внутри сервисов; наружу уходят понятные Status-строки.

## Данные

По умолчанию база и настройки лежат в:

```
%LOCALAPPDATA%\YandexMusicController\
```

При встраивании в Aether можно переопределить `SettingsService.AppDir` (или добавить параметр) так, чтобы данные жили рядом с остальными данными Aether.

## Следующие шаги для полной интеграции

1. Вынести UI мини-плеера в `MusicWidget.xaml` (UserControl).
2. Добавить в Aether вызов `ApplyAetherTheme` при смене Theme Pack.
3. (Опционально) Передавать параметры рамки/оверлея из Theme Pack в виджет.
4. Добавить в настройки Aether переключатель «Показывать виджет музыки».

---

**Версия документа:** 1.0  
**Совместимость:** YandexMusicController 1.2.0-Aether + Aether TZ v1.0
