using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace YandexMusicController.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Action _show, _exit, _history, _previous, _next, _toggle, _copyTrack;
    public bool IsExiting { get; private set; }

    public TrayService(
        Action show, Action exit, Action history,
        Action previous, Action next, Action toggle, Action copyTrack)
    {
        _show = show;
        _exit = () => { IsExiting = true; exit(); };
        _history = history;
        _previous = previous;
        _next = next;
        _toggle = toggle;
        _copyTrack = copyTrack;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть", null, (_, _) => _show());
        menu.Items.Add("Предыдущий трек", null, (_, _) => _previous());
        menu.Items.Add("Play / Pause", null, (_, _) => _toggle());
        menu.Items.Add("Следующий трек", null, (_, _) => _next());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Скопировать трек", null, (_, _) => _copyTrack());
        menu.Items.Add("История", null, (_, _) => _history());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => _exit());

        _icon = new NotifyIcon
        {
            Text = "Yandex Music Controller",
            Icon = LoadAppIcon(),
            Visible = true,
            ContextMenuStrip = menu
        };
        _icon.DoubleClick += (_, _) => _show();
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Middle)
                _toggle();
        };
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"),
                Path.Combine(AppContext.BaseDirectory, "app.ico"),
                Path.Combine(Directory.GetCurrentDirectory(), "Assets", "app.ico")
            };
            foreach (var p in candidates)
            {
                if (File.Exists(p))
                    return new Icon(p);
            }
        }
        catch { }
        return SystemIcons.Application;
    }

    public void UpdateTooltip(string title, string artist, bool isPlaying)
    {
        var status = isPlaying ? "▶" : "⏸";
        var text = string.IsNullOrWhiteSpace(title)
            ? "Yandex Music Controller"
            : $"{status} {title} — {artist}";
        _icon.Text = Truncate(text, 63);
    }

    public void ShowTrack(string title, string artist)
    {
        _icon.BalloonTipTitle = string.IsNullOrWhiteSpace(title) ? "Трек" : title;
        _icon.BalloonTipText = string.IsNullOrWhiteSpace(artist) ? "Яндекс Музыка" : artist;
        _icon.BalloonTipIcon = ToolTipIcon.Info;
        _icon.ShowBalloonTip(3500);
        UpdateTooltip(title, artist, true);
    }

    private static string Truncate(string s, int max)
        => string.IsNullOrEmpty(s) ? s : (s.Length <= max ? s : s[..(max - 1)] + "…");

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
