# Исправление компиляции CS0104 — 1.2.2-Aether

В `ToastWindow.xaml.cs` обращение к диспетчеру теперь записано явно:

```csharp
var dispatcher = System.Windows.Application.Current?.Dispatcher;
```

В проекте включены одновременно WPF и Windows Forms (`UseWPF` и `UseWindowsForms`), поэтому короткое имя `Application` было неоднозначным: компилятор видел `System.Windows.Application` и `System.Windows.Forms.Application`.

Добавлена регрессионная проверка в `tests/toast_overlay_smoke.py`, которая требует явную WPF-квалификацию и запрещает старую неоднозначную запись.

Проверки исходников, XAML, логики overlay и SQLite выполнены. Настоящая Windows/WPF-компиляция должна быть подтверждена запуском `start.bat` или `build.ps1` в Windows с .NET SDK 8 или новее.
