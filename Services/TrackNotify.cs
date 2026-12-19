using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Toolkit.Uwp.Notifications;

namespace YandexMusicController.Services;

/// <summary>
/// Native Windows notification (Action Center / banner).
/// Unpackaged desktop apps need an AppUserModelID; without it toasts often never appear.
/// </summary>
public static class TrackNotify
{
    public const string AppUserModelId = "YandexMusicController.Aether.Desktop";
    private static bool _registered;

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern void SetCurrentProcessExplicitAppUserModelID(
        [MarshalAs(UnmanagedType.LPWStr)] string appID);

    public static void EnsureRegistered()
    {
        if (_registered) return;
        try
        {
            SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
            EnsureStartMenuShortcut();
            _registered = true;
            LogService.Info("Native toast AUMID registered: " + AppUserModelId);
        }
        catch (Exception ex)
        {
            LogService.Warn("Native toast registration failed: " + ex.Message);
        }
    }

    private static void EnsureStartMenuShortcut()
    {
        try
        {
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            var linkPath = Path.Combine(programs, "Yandex Music Controller.lnk");
            var exePath = Environment.ProcessPath
                          ?? Process.GetCurrentProcess().MainModule?.FileName
                          ?? "";
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return;

            var script = $@"
$W = New-Object -ComObject WScript.Shell
$S = $W.CreateShortcut('{linkPath.Replace("'", "''")}')
$S.TargetPath = '{exePath.Replace("'", "''")}'
$S.WorkingDirectory = '{(Path.GetDirectoryName(exePath) ?? "").Replace("'", "''")}'
$S.Description = 'Yandex Music Controller'
$S.Save()
";
            var temp = Path.Combine(Path.GetTempPath(), "ymc-toast-shortcut.ps1");
            File.WriteAllText(temp, script, Encoding.UTF8);
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{temp}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            proc?.WaitForExit(4000);
        }
        catch (Exception ex)
        {
            LogService.Warn("Start Menu shortcut for toasts failed: " + ex.Message);
        }
    }

    public static void Show(string title, string artist)
    {
        try
        {
            EnsureRegistered();
            try { ToastNotificationManagerCompat.History.Clear(); } catch { }

            new ToastContentBuilder()
                .AddArgument("action", "viewTrack")
                .AddText(string.IsNullOrWhiteSpace(title) ? "Неизвестный трек" : title, hintMaxLines: 2)
                .AddText(string.IsNullOrWhiteSpace(artist) ? "Яндекс Музыка" : artist, hintMaxLines: 1)
                .AddText("Сейчас играет · Yandex Music Controller", hintStyle: AdaptiveTextStyle.CaptionSubtle)
                .SetToastDuration(ToastDuration.Short)
                .Show(toast =>
                {
                    toast.ExpirationTime = DateTimeOffset.Now.AddSeconds(5);
                    toast.Tag = "ymc-track";
                    toast.Group = "ymc";
                });
            LogService.Info("Native Windows toast shown.");
        }
        catch (Exception ex)
        {
            LogService.Warn("Native track toast failed: " + ex.Message);
        }
    }
}
