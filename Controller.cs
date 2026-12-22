using System.Collections.ObjectModel;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VoiceTyper;

record HistoryItem(DateTime Time, string Text)
{
    public string When => Time.ToString("HH:mm");
}

// Owns the shortcut, tray icon and the record, transcribe, type sequence.
class Controller(Settings settings)
{
    class HotkeyWindow : NativeWindow
    {
        public event Action? Pressed;
        public HotkeyWindow() => CreateHandle(new CreateParams());
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312) Pressed?.Invoke();
            base.WndProc(ref m);
        }
    }

    const uint NoRepeat = 0x4000;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    readonly Transcriber transcriber = new();
    readonly Overlay overlay = new();
    readonly HotkeyWindow hotkeyWindow = new();
    NotifyIcon? tray;
    MainWindow? window;
    Recorder? recorder;

    readonly System.Windows.Threading.DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromHours(4) };

    public Settings Settings => settings;
    public Updater Updater { get; } = new();
    public bool Busy { get; private set; }
    public bool Exiting { get; private set; }
    public bool Recording => recorder is not null;
    public ObservableCollection<HistoryItem> History { get; } = [];
    public event Action? StateChanged;
    public event Action<float>? Level;

    public void Start()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Voice Typer", null, (_, _) => ShowWindow());
        menu.Items.Add("Exit", null, (_, _) => Exit());
        tray = new NotifyIcon { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!), ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

        updateTimer.Tick += (_, _) => CheckForUpdate();
        updateTimer.Start();
        CheckForUpdate();

        hotkeyWindow.Pressed += Toggle;
        if (!RegisterHotkey())
            overlay.ShowStatus(Status.Error, $"{settings.Hotkey} is taken by another app", "Pick a new shortcut in the menu", 8000);
    }

    public void ShowWindow()
    {
        window ??= new MainWindow(this);
        window.Show();
        if (window.WindowState == System.Windows.WindowState.Minimized) window.WindowState = System.Windows.WindowState.Normal;
        window.Activate();
    }

    async void CheckForUpdate()
    {
        await Updater.Check(download: settings.AutoUpdate);
        UpdateWhenUnused();
    }

    // Restarts by itself only when nobody is looking at the app or using it.
    void UpdateWhenUnused()
    {
        if (settings.AutoUpdate && Updater.Ready && !Busy && !Transcriber.Downloading && window is not { IsVisible: true })
            RestartToUpdate();
    }

    public void RestartToUpdate()
    {
        try { Updater.SwapAndRestart(showWindow: window is { IsVisible: true }); }
        catch (Exception e)
        {
            overlay.ShowStatus(Status.Error, "Couldn't update", e.Message, 6000);
            return;
        }
        Exit();
    }

    public void NotifyUpdated() => overlay.ShowStatus(Status.Done, $"Updated to version {Updater.Current}", hideAfterMs: 4000);

    public void NotifyHidden()
    {
        ShowStillRunning();
        UpdateWhenUnused();
    }

    void ShowStillRunning() => overlay.ShowStatus(Status.Info, "Still running", $"Press {settings.Hotkey} to talk", 3000);

    public bool RegisterHotkey()
    {
        SuspendHotkey();
        var hotkey = Hotkey.Parse(settings.Hotkey)!;
        if (tray is not null) tray.Text = $"Voice Typer ({hotkey})";
        return Native.RegisterHotKey(hotkeyWindow.Handle, 1, hotkey.Modifiers | NoRepeat, (uint)hotkey.Key);
    }

    public void SuspendHotkey() => Native.UnregisterHotKey(hotkeyWindow.Handle, 1);

    // The command Windows runs at sign-in, null when that is off.
    public static string? StartupCommand
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("VoiceTyper") as string;
        }
    }

    public static bool StartsWithWindows => StartupCommand is not null;

    public static void SetStartsWithWindows(bool on, string exe)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue("VoiceTyper", $"\"{exe}\" --tray");
        else key.DeleteValue("VoiceTyper", false);
    }

    public async void Toggle()
    {
        if (recorder is not null) { recorder.Stop(); return; }
        if (Busy) return;
        Busy = true;
        var target = Native.GetForegroundWindow();

        try
        {
            recorder = new Recorder(settings.Microphone, settings.PauseSeconds);
            recorder.Level += level => overlay.Dispatcher.BeginInvoke(() =>
            {
                overlay.PushLevel(level);
                Level?.Invoke(level);
            });
            var recording = recorder.Record();
            overlay.ShowStatus(Status.Listening, "Listening", $"{settings.Hotkey} to stop");
            StateChanged?.Invoke();
            var audio = await recording;
            recorder = null;
            StateChanged?.Invoke();

            if (audio is null)
            {
                overlay.ShowStatus(Status.Error, "Didn't hear anything", "Check your microphone in the menu", 3500);
                return;
            }

            var text = await transcriber.Run(audio, settings, s => overlay.Dispatcher.BeginInvoke(() => overlay.ShowStatus(Status.Working, s)));
            if (text.Length == 0)
            {
                overlay.ShowStatus(Status.Error, "Couldn't make out any words", "Try again, a bit louder", 3000);
                return;
            }

            History.Insert(0, new HistoryItem(DateTime.Now, text));
            if (History.Count > 50) History.RemoveAt(50);

            await Native.WaitForModifiersReleased();
            if (settings.CopyOnly)
            {
                Clipboard.SetText(text);
                overlay.ShowStatus(Status.Done, "Copied", "Press Ctrl+V to paste", 3000);
            }
            else if (Native.GetForegroundWindow() == target)
            {
                Native.TypeText(text + " ");
                overlay.ShowStatus(Status.Done, "Done", hideAfterMs: 900);
            }
            else
            {
                Clipboard.SetText(text);
                overlay.ShowStatus(Status.Info, "You switched windows", "Press Ctrl+V to paste the text", 5000);
            }
        }
        catch (Exception e)
        {
            overlay.ShowStatus(Status.Error, "Something went wrong", e.Message, 6000);
        }
        finally
        {
            recorder = null;
            Busy = false;
            StateChanged?.Invoke();
            UpdateWhenUnused();
        }
    }

    public void Exit()
    {
        if (Exiting) return;
        Exiting = true;
        SuspendHotkey();
        tray?.Dispose();
        System.Windows.Application.Current.Shutdown();
    }
}
