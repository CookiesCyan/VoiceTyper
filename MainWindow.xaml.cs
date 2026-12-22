using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace VoiceTyper;

partial class MainWindow : Window
{
    const string HotkeyHelp = "Click the keys, then press the ones you want.";
    const string MeterHelp = "Press Test and talk. The bars should light up.";

    readonly Controller controller;
    readonly Settings settings;
    readonly bool ready;
    MicMeter? meter;
    bool capturing;
    string? downloading;
    TextBlock? downloadText;
    ProgressBar? downloadBar;
    double meterLevel;

    public MainWindow(Controller controller)
    {
        this.controller = controller;
        settings = controller.Settings;
        InitializeComponent();

        for (var i = 0; i < 32; i++) MeterBars.Children.Add(new Border { CornerRadius = new CornerRadius(2), Margin = new Thickness(2, 0, 2, 0) });
        ShowMeter(0);
        MeterHint.Text = MeterHelp;
        FillMicrophones();
        LanguageBox.ItemsSource = Settings.Languages;
        LanguageBox.SelectedValue = settings.Language;
        TranslateBox.IsChecked = settings.Translate;
        CopyBox.IsChecked = settings.CopyOnly;
        AutoUpdateBox.IsChecked = settings.AutoUpdate;
        VersionLabel.Text = $"Version {Updater.Current}";
        controller.Updater.Changed += RefreshUpdate;
        RefreshUpdate();
        StartupBox.IsChecked = Controller.StartsWithWindows;
        PauseSlider.Value = settings.PauseSeconds;
        HotkeyHint.Text = HotkeyHelp;
        HistoryList.ItemsSource = controller.History;
        controller.History.CollectionChanged += (_, _) => ShowHistoryHint();
        controller.StateChanged += () => { if (controller.Recording) StopMeter(); Refresh(); };

        controller.Level += ShowLevel;

        ready = true;
        ShowHistoryHint();
        RefreshModels();
        Refresh();
        Nav.SelectedIndex = 0;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.SetTitleBarColor(new WindowInteropHelper(this).Handle, 0x141211); // same as the sidebar
    }

    void Refresh()
    {
        RefreshTalk(controller.Recording, controller.Busy);
        HowTo.Text = settings.CopyOnly
            ? "Then talk. When you stop, the text is copied and you paste it with Ctrl+V."
            : "Then talk. When you stop, the text is typed for you. It never presses Enter.";
        SummaryMic.Text = settings.Microphone == "" ? "Windows default" : settings.Microphone;
        SummaryLanguage.Text = Settings.Languages.First(l => l.Value == settings.Language).Label + (settings.Translate ? " to English" : "");
        SummaryModel.Text = Settings.Models.First(m => m.File == settings.Model).Name;
        PauseLabel.Text = $"{settings.PauseSeconds:0.0} s";
        HomeKeys.Children.Clear();
        AddKeys(HomeKeys);
        if (capturing) return;
        var keys = new StackPanel { Orientation = Orientation.Horizontal };
        AddKeys(keys);
        HotkeyButton.Content = keys;
    }

    public void RefreshTalk(bool recording, bool busy)
    {
        HomeTitle.Text = recording ? "Listening..." : busy ? "Writing it down..." : "Ready when you are";
        TalkButton.Content = recording ? "\uE73B" : "\uE720";
        TalkButton.FontSize = recording ? 26 : 36;
        TalkButton.Background = Brush(recording ? "Live" : "Accent");
        TalkButton.Foreground = Brush(recording ? "Ink" : "OnAccent");
        TalkButton.IsEnabled = recording || !busy;
        System.Windows.Automation.AutomationProperties.SetName(TalkButton, recording ? "Stop" : "Start talking");
        if (!recording) ShowLevel(0);
    }

    public void ShowLevel(float level)
    {
        // Square root, so normal speech is clearly visible and not only shouting.
        var size = new DoubleAnimation(1.2 + Math.Min(1, Math.Sqrt(level) * 1.3) * 0.4, TimeSpan.FromMilliseconds(120));
        LevelScale.BeginAnimation(ScaleTransform.ScaleXProperty, size);
        LevelScale.BeginAnimation(ScaleTransform.ScaleYProperty, size);
    }

    Brush Brush(string name) => (Brush)FindResource(name);

    void AddKeys(Panel panel)
    {
        foreach (var key in settings.Hotkey.Split('+'))
            panel.Children.Add(new Border { Style = (Style)FindResource("Key"), Child = new TextBlock { Text = key, FontSize = 13, FontWeight = FontWeights.SemiBold } });
    }

    void Save()
    {
        settings.Save();
        Refresh();
    }

    public void ShowPage(int index) => Nav.SelectedIndex = index;

    void NavChanged(object sender, SelectionChangedEventArgs e)
    {
        for (var i = 0; i < Pages.Children.Count; i++)
            Pages.Children[i].Visibility = i == Nav.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        Pages.BeginAnimation(OpacityProperty, new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(140)));
        StopMeter();
        if (Nav.SelectedIndex == 2) RefreshModels(); // a model may have been downloaded by talking
    }

    // Home

    void TalkClick(object sender, RoutedEventArgs e)
    {
        TryBox.Focus();
        TryBox.CaretIndex = TryBox.Text.Length;
        controller.Toggle();
    }

    void ClearTryClick(object sender, RoutedEventArgs e) => TryBox.Clear();

    void TryChanged(object sender, TextChangedEventArgs e)
    {
        TryHint.Visibility = TryBox.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        ClearTry.Visibility = TryBox.Text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    void OpenVoiceClick(object sender, RoutedEventArgs e) => ShowPage(1);
    void OpenModelsClick(object sender, RoutedEventArgs e) => ShowPage(2);

    // Voice

    void FillMicrophones()
    {
        var names = Microphone.Names();
        List<Option> options = [new("Windows default", ""), .. names.Select(n => new Option(n, n))];
        if (settings.Microphone != "" && !names.Contains(settings.Microphone))
            options.Add(new Option(settings.Microphone + " (not connected)", settings.Microphone));
        var selected = settings.Microphone;
        MicBox.ItemsSource = options;
        MicBox.SelectedValue = selected;
    }

    void MicDropDownOpened(object? sender, EventArgs e) => FillMicrophones();

    void MicChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || MicBox.SelectedValue is not string name || name == settings.Microphone) return;
        settings.Microphone = name;
        Save();
        if (meter is null) return;
        StopMeter();
        StartMeter();
    }

    void MeterClick(object sender, RoutedEventArgs e)
    {
        if (meter is null) StartMeter();
        else StopMeter();
    }

    void StartMeter()
    {
        if (controller.Busy) return;
        try
        {
            meter = new MicMeter(settings.Microphone, level => Dispatcher.BeginInvoke(() =>
            {
                if (meter is not null) ShowMeter(Math.Max(Math.Sqrt(level) * 1.3, meterLevel * 0.85));
            }));
            MeterButton.Content = "Stop";
            MeterHint.Text = "Talk now. If nothing lights up, pick another microphone.";
        }
        catch (Exception e)
        {
            MeterHint.Text = "Couldn't open this microphone: " + e.Message;
        }
    }

    void StopMeter()
    {
        if (meter is null) return;
        meter.Stop();
        meter = null;
        ShowMeter(0);
        MeterButton.Content = "Test";
        MeterHint.Text = MeterHelp;
    }

    public void ShowMeter(double level)
    {
        meterLevel = level;
        for (var i = 0; i < MeterBars.Children.Count; i++)
            ((Border)MeterBars.Children[i]).Background = Brush(i < level * MeterBars.Children.Count ? "Accent" : "Raised");
    }

    void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready) return;
        settings.Language = (string)LanguageBox.SelectedValue;
        Save();
    }

    void PauseChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!ready) return;
        settings.PauseSeconds = PauseSlider.Value;
        Save();
    }

    void OptionClick(object sender, RoutedEventArgs e)
    {
        settings.Translate = TranslateBox.IsChecked == true;
        settings.CopyOnly = CopyBox.IsChecked == true;
        settings.AutoUpdate = AutoUpdateBox.IsChecked == true;
        Save();
    }

    // Models

    void RefreshModels()
    {
        ModelList.Children.Clear();
        foreach (var model in Settings.Models)
        {
            var installed = File.Exists(Transcriber.ModelPath(model.File));
            var used = model.File == settings.Model;

            var info = new StackPanel();
            info.Children.Add(new TextBlock { Style = (Style)FindResource("Label"), FontSize = 15, Text = model.Name });
            info.Children.Add(new TextBlock { Style = (Style)FindResource("Hint"), Text = $"{model.Note}, {model.Size}" });
            var scores = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, 0) };
            scores.Children.Add(Score("Speed", model.Speed));
            scores.Children.Add(Score("Accuracy", model.Accuracy));
            info.Children.Add(scores);

            var radio = new RadioButton { Style = (Style)FindResource("Choice"), GroupName = "Model", Content = info, IsChecked = used, Margin = new Thickness(0, 0, 18, 0) };
            System.Windows.Automation.AutomationProperties.SetName(radio, model.Name);
            radio.Checked += (_, _) => { settings.Model = model.File; Save(); RefreshModels(); };

            var action = ModelAction(model, installed, used);
            DockPanel.SetDock(action, Dock.Right);
            var row = new DockPanel();
            row.Children.Add(action);
            row.Children.Add(radio);
            ModelList.Children.Add(new Border
            {
                Style = (Style)FindResource("Group"), Padding = new Thickness(18, 14, 18, 14), Margin = new Thickness(0, 0, 0, 10),
                BorderThickness = new Thickness(1), BorderBrush = Brush(used ? "Accent" : "Panel"), Child = row,
            });
        }
    }

    FrameworkElement ModelAction(Model model, bool installed, bool used)
    {
        if (downloading == model.File)
        {
            downloadText = new TextBlock { Text = "Starting...", HorizontalAlignment = HorizontalAlignment.Right };
            downloadBar = new ProgressBar { Width = 130, Height = 6, Margin = new Thickness(0, 7, 0, 0), Foreground = Brush("Accent"), Background = Brush("Raised") };
            return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { downloadText, downloadBar } };
        }
        if (used && installed)
            return new TextBlock { Text = "In use", Foreground = Brush("Accent"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };

        var button = new Button
        {
            Style = (Style)FindResource(installed ? "Bare" : used ? "Primary" : "Quiet"), Content = installed ? "Delete" : "Download",
            VerticalAlignment = VerticalAlignment.Center, IsEnabled = installed ? !controller.Busy : downloading is null,
        };
        button.Click += (_, _) => { if (installed) DeleteModel(model); else DownloadModel(model); };
        return button;
    }

    StackPanel Score(string name, int score)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 26, 0) };
        panel.Children.Add(new TextBlock { Text = name, FontSize = 12, Foreground = Brush("Muted"), Margin = new Thickness(0, 0, 8, 0) });
        for (var i = 1; i <= 4; i++)
            panel.Children.Add(new Border
            {
                Width = 16, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 3, 0),
                VerticalAlignment = VerticalAlignment.Center, Background = Brush(i <= score ? "Ink" : "Line"),
            });
        return panel;
    }

    async void DownloadModel(Model model)
    {
        downloading = model.File;
        RefreshModels();
        string? error = null;
        try
        {
            await Transcriber.Download(model.File, percent => Dispatcher.BeginInvoke(() =>
            {
                if (downloading != model.File || downloadText is null || downloadBar is null) return;
                downloadText.Text = $"{percent}%";
                downloadBar.Value = percent;
            }));
        }
        catch (Exception e) { error = e.Message; }
        downloading = null;
        RefreshModels();
        if (error is not null) MessageBox.Show(this, $"Couldn't download {model.Name}.\n{error}", "Voice Typer");
    }

    void DeleteModel(Model model)
    {
        try { File.Delete(Transcriber.ModelPath(model.File)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Couldn't delete {model.Name}.\n{e.Message}", "Voice Typer");
        }
        RefreshModels();
    }

    // Shortcut and app

    void HotkeyClick(object sender, RoutedEventArgs e)
    {
        capturing = true;
        controller.SuspendHotkey();
        HotkeyButton.Focus();
        HotkeyButton.Content = "Press keys...";
        HotkeyHint.Text = "Use Ctrl, Alt or Shift with another key, or an F key. Esc cancels.";
    }

    void HotkeyKeyDown(object sender, KeyEventArgs e)
    {
        if (!capturing) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { EndCapture(HotkeyHelp); return; }

        // WPF's modifier values are the same as the ones RegisterHotKey takes.
        var modifiers = (uint)Keyboard.Modifiers;
        if ((modifiers & 11) == 0 && key is < Key.F1 or > Key.F24)
        {
            HotkeyHint.Text = "Add Ctrl or Alt, or use an F key. Otherwise you couldn't type that key anymore.";
            return;
        }

        var previous = settings.Hotkey;
        settings.Hotkey = new Hotkey(modifiers, (System.Windows.Forms.Keys)KeyInterop.VirtualKeyFromKey(key)).ToString();
        if (controller.RegisterHotkey())
        {
            settings.Save();
            EndCapture(HotkeyHelp);
            return;
        }
        var taken = settings.Hotkey;
        settings.Hotkey = previous;
        EndCapture($"{taken} is taken by Windows or another app. Kept {previous}.");
    }

    void HotkeyLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (capturing) EndCapture(HotkeyHelp);
    }

    void EndCapture(string hint)
    {
        capturing = false;
        controller.RegisterHotkey();
        HotkeyHint.Text = hint;
        Refresh();
    }

    void StartupClick(object sender, RoutedEventArgs e) => Controller.SetStartsWithWindows(StartupBox.IsChecked == true, Environment.ProcessPath!);

    void RefreshUpdate()
    {
        var updater = controller.Updater;
        UpdateStatus.Text = updater.Status;
        UpdateButton.Content = updater.Ready ? "Restart to update" : "Check for updates";
        UpdateButton.IsEnabled = AutoUpdateBox.IsEnabled = updater.Enabled;
    }

    async void UpdateClick(object sender, RoutedEventArgs e)
    {
        if (controller.Updater.Ready) controller.RestartToUpdate();
        else await controller.Updater.Check(download: true);
    }

    // History

    void ShowHistoryHint()
    {
        var empty = controller.History.Count == 0;
        NoHistory.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearHistory.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    void CopyHistoryClick(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        Clipboard.SetText(((HistoryItem)button.DataContext).Text);
        button.Content = "Copied";
    }

    void ClearHistoryClick(object sender, RoutedEventArgs e) => controller.History.Clear();

    void ExitClick(object sender, RoutedEventArgs e) => controller.Exit();

    protected override void OnClosing(CancelEventArgs e)
    {
        StopMeter();
        if (!controller.Exiting)
        {
            e.Cancel = true;
            Hide();
            controller.NotifyHidden();
        }
        base.OnClosing(e);
    }
}
