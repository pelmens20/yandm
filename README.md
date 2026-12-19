# Yandex Music Controller 1.2.3-Aether

Локальный Windows-пульт для настольной **Яндекс Музыки**.

Приложение управляет воспроизведением через Windows **Global System Media Transport Controls (GSMTC)**, хранит историю в локальной **SQLite** и **не отправляет** данные во внешние сервисы. Закрытые API Яндекс Музыки не используются.

Подготовлен к интеграции с оболочкой [Aether](AETHER_INTEGRATION.md).

---

## Возможности

| Функция | Описание |
|--------|----------|
| Управление | Play / Pause, Next, Previous, Shuffle, Repeat |
| Горячие клавиши | Настраиваемые (по умолчанию Ctrl+Alt + стрелки / Space) |
| Toast | Окно «Сейчас играет» в **правом верхнем углу основного монитора** (обложка, название, исполнитель) |
| Прогресс | Локальные часы позиции — ровный ход времени и ползунка |
| История | SQLite, сортировка по времени / числу прослушиваний / названию |
| Статистика | 30 дней, график, календарь, топ исполнителей |
| Темы | Premium Dark + акценты (жёлтый / синий / розовый / зелёный) и Theme Packs: **Warhammer**, **Crimson**, **Warface** |
| Трей | Сворачивание в трей, опциональные balloon-уведомления |
| Резервные копии | Автоматически перед очисткой истории |

---

## Что исправлено в 1.2.3

- Полное переключение тем (не только кнопки)
- Тёмные ScrollBar / ComboBox (без белых системных панелей)
- Toast всегда в правом верхнем углу **основного экрана**
- Прогресс трека без отката назад (локальные часы)
- Стабильнее обложки (кэш thumbnail)
- Убран **мини-плеер** (кнопка и окно) — один основной интерфейс
- Улучшен визуал главного окна и toast

### Ограничение: оверлей поверх игр

Внешнее окно Windows **не гарантирует** отображение поверх borderless / exclusive fullscreen игр (без инъекции в процесс, как у Discord/Steam).  
Toast стабильно работает на рабочем столе; в игре зависит от режима вывода видеокарты.

Рекомендации для игр:
1. Режим **Borderless Windowed**, не Exclusive Fullscreen  
2. В свойствах `игра.exe` → «Отключить оптимизацию полноэкранного режима»

---

## Системные требования

- Windows 10 (19041+) или Windows 11  
- .NET SDK **8.0+** (для сборки)  
- Python 3 — опционально (smoke-тесты)

---

## Сборка

```bat
start.bat
```

Или:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Скрипт:
1. Проверяет Python 3 (тесты можно пропустить, если Python нет)
2. Запускает smoke-тесты
3. Собирает self-contained `win-x64` в `publish\`

Готовый exe: `publish\YandexMusicController.exe`

---

## Данные

Всё локально:

```
%LOCALAPPDATA%\YandexMusicController\
  history.db          — история и статистика
  settings.json       — настройки
  backups\            — резервные копии БД
  logs\               — журнал
```

---

## Структура проекта

```
YandexMusicController.csproj
App.xaml(.cs)                 — ресурсы, темы, старт
MainWindow.xaml(.cs)          — плеер, история, статистика, настройки
ToastWindow.xaml(.cs)         — WPF-toast (fallback)
Services/
  MediaSessionService.cs      — GSMTC / Яндекс Музыка
  GameOverlayToast.cs         — основной toast (WinForms, top-right)
  ThemeService.cs             — палитры и Theme Packs
  HistoryService.cs           — SQLite
  HotkeyService.cs            — глобальные хоткеи
  TrayService.cs              — трей
  SettingsService.cs          — settings.json
  FullscreenDetect.cs         — детектор fullscreen
  TrackNotify.cs              — native Windows toast (опционально)
Models/TrackInfo.cs
tests/                        — smoke / regression
build.ps1 · start.bat
```

---

## Темы

| Тема | Тип |
|------|-----|
| Жёлтый / Синий / Розовый / Зелёный | Акцент на Premium Dark |
| Warhammer 40k | Полный Theme Pack |
| Crimson | Полный Theme Pack |
| Warface | Полный Theme Pack |

При смене Theme Pack → классический акцент палитра **полностью** сбрасывается на Premium Dark.

---

## Горячие клавиши (по умолчанию)

| Действие | Комбинация |
|----------|------------|
| Previous | Ctrl+Alt+Left |
| Next | Ctrl+Alt+Right |
| Play/Pause | Ctrl+Alt+Space |
| Volume+ | Ctrl+Alt+Up |
| Volume− | Ctrl+Alt+Down |
| Show/Hide | Ctrl+Alt+M |

Настраиваются во вкладке **Настройки**.

---

## Лицензия и дисклеймер

Проект для личного использования. Не связан с ООО «Яндекс».  
GSMTC — публичный API Windows; неофициальные API Яндекс Музыки не применяются.
