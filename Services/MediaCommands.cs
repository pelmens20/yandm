namespace YandexMusicController.Services;

public static class MediaCommands
{
    public static Func<Task>? PreviousHandler { get; set; }
    public static Func<Task>? NextHandler { get; set; }
    public static Func<Task>? ToggleHandler { get; set; }
    public static Func<Task>? VolumeUpHandler { get; set; }
    public static Func<Task>? VolumeDownHandler { get; set; }
    public static Action? ShowHideHandler { get; set; }
    public static Func<Task>? ShuffleHandler { get; set; }
    public static Func<Task>? RepeatHandler { get; set; }

    public static Task Previous() => PreviousHandler?.Invoke() ?? Task.CompletedTask;
    public static Task Next() => NextHandler?.Invoke() ?? Task.CompletedTask;
    public static Task Toggle() => ToggleHandler?.Invoke() ?? Task.CompletedTask;
    public static Task VolumeUp() => VolumeUpHandler?.Invoke() ?? Task.CompletedTask;
    public static Task VolumeDown() => VolumeDownHandler?.Invoke() ?? Task.CompletedTask;
    public static void ShowHide() => ShowHideHandler?.Invoke();
    public static Task Shuffle() => ShuffleHandler?.Invoke() ?? Task.CompletedTask;
    public static Task Repeat() => RepeatHandler?.Invoke() ?? Task.CompletedTask;
}
