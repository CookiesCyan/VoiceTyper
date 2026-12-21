using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VoiceTyper;

partial class MainWindow : Window
{
    const string HotkeyHelp = "Works in every app. Click the button, then press the keys you want.";

    readonly Controller controller;
    readonly Settings settings;
    readonly bool ready;
    MicMeter? meter;
    bool capturing;
    string? downloading;
    TextBlock? downloadText;

    public MainWindow(Controller controller)
    {
        this.controller = controller;
        settings = controller.Settings;
        InitializeComponent();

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

        ready = true;
        ShowHistoryHint();
        RefreshModels();
        Refresh();
        Nav.SelectedIndex = 0;
    }

    void Refresh()
    {
        HomeTitle.Text = controller.Recording ? "Listening..." : controller.Busy ? "Working on it..." : $"Press {settings.Hotkey} and talk";
        HowTo.Text = $"1. Click a text box in any app.\n2. Press {settings.Hotkey} and talk.\n3. Stop talking. The text is "
            + (settings.CopyOnly ? "copied, paste it with Ctrl+V." : "typed for you. It never presses Enter.");
        TalkButton.Content = controller.Recording ? "Stop" : "Start talking";
        TalkButton.IsEnabled = controller.Recording || !controller.Busy;
        SummaryMic.Text = settings.Microphone == "" ? "Windows default" : settings.Microphone;
        SummaryLanguage.Text = Settings.Languages.First(l => l.Value == settings.Language).Label + (settings.Translate ? " to English" : "");
        SummaryModel.Text = Settings.Models.First(m => m.File == settings.Model).Name;
        PauseLabel.Text = $"Stop listening after {settings.PauseSeconds:0.0} seconds of silence";
        if (!capturing) HotkeyButton.Content = settings.Hotkey;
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
                if (meter is not null) MeterBar.Value = Math.Max(level * 2, MeterBar.Value * 0.8);
            }));
            MeterButton.Content = "Stop test";
            MeterHint.Text = "Talk now. If the bar doesn't move, pick another microphone.";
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
        MeterBar.Value = 0;
        MeterButton.Content = "Test microphone";
        MeterHint.Text = "Start the test and talk. The bar should move.";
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
            var button = new Button { VerticalAlignment = VerticalAlignment.Center, MinWidth = 110 };
            DockPanel.SetDock(button, Dock.Right);
            var note = new TextBlock { Style = (Style)FindResource("Hint"), Text = $"{model.Note}. {model.Size}" + (installed ? ", downloaded." : ".") };

            if (downloading == model.File)
            {
                button.Content = "Downloading";
                button.IsEnabled = false;
                downloadText = note;
            }
            else if (installed)
            {
                button.Content = "Delete";
                button.IsEnabled = model.File != settings.Model && !controller.Busy;
                button.Click += (_, _) => DeleteModel(model);
            }
            else
            {
                button.Content = "Download";
                button.IsEnabled = downloading is null;
                button.Click += (_, _) => DownloadModel(model);
            }

            var info = new StackPanel();
            info.Children.Add(new TextBlock { Style = (Style)FindResource("Label"), Text = model.Name });
            info.Children.Add(note);
            var radio = new RadioButton { GroupName = "Model", Content = info, IsChecked = model.File == settings.Model, Margin = new Thickness(0, 0, 16, 0) };
            radio.Checked += (_, _) => { settings.Model = model.File; Save(); RefreshModels(); };

            var row = new DockPanel();
            row.Children.Add(button);
            row.Children.Add(radio);
            var card = new Border { Style = (Style)FindResource("Card"), Child = row };
            if (model.File == settings.Model) card.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
            ModelList.Children.Add(card);
        }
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
                if (downloading == model.File && downloadText is not null) downloadText.Text = $"Downloading... {percent}% of {model.Size}";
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

    void StartupClick(object sender, RoutedEventArgs e) => Controller.StartsWithWindows = StartupBox.IsChecked == true;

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

    void ShowHistoryHint() => NoHistory.Visibility = controller.History.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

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
