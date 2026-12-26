using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;

namespace VoiceTyper;

// VoiceTyper.exe --selftest speech.wav folder
// Transcribes a 16 kHz mono 16-bit wav, types it into the window's text box and saves a picture of every page.
static class SelfTest
{
    public static async void Run(string wav, string folder)
    {
        var log = new List<string>();
        var settings = new Settings();
        var controller = new Controller(settings);
        void Check(string name, bool ok) => log.Add($"{(ok ? "ok" : "FAIL")}: {name}");
        try
        {
            foreach (var text in new[] { "Ctrl+Alt+V", "Alt+V", "F8", "Ctrl+Shift+1", "Win+Space" })
                Check("shortcut " + text, Hotkey.Parse(text)?.ToString() == text);
            Check("bad shortcut", Hotkey.Parse("Foo+V") is null);
            log.Add("microphones: " + string.Join(" | ", Microphone.Names()));

            var window = new MainWindow(controller) { Topmost = true };
            window.Show();

            using var reader = new WaveFileReader(wav);
            var bytes = new byte[reader.Length];
            reader.ReadExactly(bytes);
            var audio = new float[bytes.Length / 2];
            for (var i = 0; i < audio.Length; i++) audio[i] = Microphone.Sample(bytes, i * 2);
            using var transcriber = new Transcriber();
            var heard = await transcriber.Run(audio, settings, _ => { });
            log.Add("heard: " + heard);
            controller.History.Add(new HistoryItem(DateTime.Now, heard));

            window.Activate();
            await Task.Delay(300);
            window.TalkButton.Focus(); // same steps as clicking the button
            window.TryBox.Focus();
            log.Add("focus: " + System.Windows.Input.Keyboard.FocusedElement);
            await Task.Delay(100);
            if (Native.GetForegroundWindow() == new WindowInteropHelper(window).Handle)
            {
                Native.TypeText(heard + " żółć 👍");
                await Task.Delay(500);
                Check("typing: " + window.TryBox.Text, window.TryBox.Text == heard + " żółć 👍");
            }
            else log.Add("typing skipped, the test window has no focus");

            Task Picture(string name) => SavePicture(window.Root, folder, name);
            for (var page = 0; page < 5; page++)
            {
                window.ShowPage(page);
                await Picture($"page{page}");
            }
            controller.History.Clear();
            await Picture("history-empty");
            window.ShowPage(1);
            window.ShowMeter(0.6);
            await Picture("meter");
            window.ShowPage(0);
            window.TryBox.Clear();
            window.RefreshTalk(recording: true, busy: true);
            window.ShowLevel(0.3f);
            await Picture("recording");
            window.RefreshTalk(recording: false, busy: false);

            foreach (var uninstall in new[] { false, true })
            {
                var setup = new SetupWindow(uninstall);
                setup.Show();
                await SavePicture(setup.Root, folder, uninstall ? "uninstall" : "setup");
                setup.ShowDone();
                await SavePicture(setup.Root, folder, uninstall ? "uninstall-done" : "setup-done");
                setup.Close();
            }
        }
        catch (Exception e) { log.Add("error: " + e); }
        try { await PictureOverlay(folder, log); }
        catch (Exception e) { log.Add("overlay error: " + e); }
        File.WriteAllLines(Path.Combine(folder, "out.txt"), log);
        controller.Exit();
    }

    static async Task SavePicture(FrameworkElement element, string folder, string name)
    {
        await Task.Delay(300);
        var picture = new RenderTargetBitmap((int)element.ActualWidth * 2, (int)element.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        picture.Render(element);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }

    // Screen pictures of the status bar over a plain window, so nothing else on the screen is captured.
    static async Task PictureOverlay(string folder, List<string> log)
    {
        var overlay = new Overlay();
        var backdrop = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, Topmost = true,
            Background = Brushes.SlateGray, Width = 600, Height = 150, Title = "Voice Typer self test",
        };
        backdrop.Show();
        var focused = false;

        async Task Picture(string name, int waitMs)
        {
            backdrop.Left = overlay.Left - 20;
            backdrop.Top = overlay.Top - 20;
            overlay.Topmost = false;
            overlay.Topmost = true; // above the backdrop
            await Task.Delay(waitMs);
            focused |= Native.GetForegroundWindow() == new WindowInteropHelper(overlay).Handle;
            var a = overlay.PointToScreen(new Point(0, 0));
            var b = overlay.PointToScreen(new Point(overlay.Width, overlay.Height));
            using var picture = new System.Drawing.Bitmap((int)(b.X - a.X), (int)(b.Y - a.Y));
            using var g = System.Drawing.Graphics.FromImage(picture);
            g.CopyFromScreen((int)a.X, (int)a.Y, 0, 0, picture.Size);
            picture.Save(Path.Combine(folder, $"overlay-{name}.png"));
        }

        overlay.ShowStatus(Status.Listening, "Listening", "Ctrl+Alt+V to stop");
        var random = new Random(4);
        for (var i = 0; i < 25; i++) { overlay.PushLevel(0.03f + 0.4f * random.NextSingle()); await Task.Delay(40); }
        await Picture("listening", 50);
        overlay.ShowStatus(Status.Working, "Downloading model (once)... 45%");
        await Picture("working", 250);
        overlay.ShowStatus(Status.Done, "Done");
        await Picture("done", 250);
        overlay.ShowStatus(Status.Error, "Didn't hear anything", "Check your microphone in the menu", 400);
        await Picture("error", 250);
        await Task.Delay(700);
        log.Add($"{(overlay.IsVisible ? "FAIL" : "ok")}: status bar hides itself");
        overlay.ShowStatus(Status.Listening, "Listening", "Ctrl+Alt+V to stop");
        await Picture("silent", 3300);
        log.Add($"{(focused ? "FAIL" : "ok")}: status bar never takes focus");
        overlay.Close();
        backdrop.Close();
    }
}
