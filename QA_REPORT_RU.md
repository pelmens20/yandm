# QA-отчёт — Yandex Music Controller 1.2.3-Aether

## Исправление всплывающего уведомления

Старый вариант вручную показывал HWND через `ShowWindow`, не вызывая стандартный `Window.Show()` WPF. Теперь WPF управляет видимостью и жизненным циклом окна, а Win32 используется только для `HWND_TOPMOST`, размещения на мониторе и получения DPI.

Окно по-прежнему не активирует себя (`ShowActivated=false`, `WS_EX_NOACTIVATE`) и не перехватывает ввод мыши (`WS_EX_TRANSPARENT`). Повторное выставление topmost выполняется на протяжении времени показа. Добавлена защита от гонки: предыдущая анимация скрытия не может закрыть новое уведомление при быстрой смене треков.

Ошибки вывода и Win32 z-order записываются в `%LOCALAPPDATA%\YandexMusicController\logs\app.log`. Названия треков в диагностический журнал не записываются.

Дополнительно устранена ошибка компиляции CS0104: обращение к диспетчеру уведомления теперь явно использует `System.Windows.Application`, чтобы не конфликтовать с `System.Windows.Forms.Application`. Регрессионный тест проверяет эту квалификацию.

## Автоматические проверки

Запускаются из `build.ps1` и Windows CI:

- `tests/project_structure_smoke.py`
- `tests/static_smoke.py`
- `tests/sqlite_migration_smoke.py`
- `tests/hotfix_source_smoke.py`
- `tests/toast_overlay_smoke.py`
- `tests/visual_refresh_smoke.py`

Эти тесты проверяют структуру и исходный контракт. Они не могут заменить runtime-проверку WPF поверх конкретной игры. Для окончательного подтверждения нужен запуск собранного приложения на Windows 10/11 и переключение треков в Borderless.

## Ограничение

Эксклюзивный DirectX fullscreen и некоторые драйверные/графические пути могут скрывать сторонние HWND даже при `HWND_TOPMOST`. В таких режимах внешний WPF overlay гарантировать нельзя; требуется Borderless / Fullscreen Windowed.
