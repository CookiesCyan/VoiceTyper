using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace VoiceTyper;

partial class SetupWindow : Window
{
    readonly bool uninstall;
    bool working, done;

    public SetupWindow(bool uninstall)
    {
        this.uninstall = uninstall;
        InitializeComponent();
        if (uninstall)
        {
            Title = "Uninstall Voice Typer";
            Heading.Text = "Uninstall Voice Typer?";
            Message.Text = "This removes the app and its shortcuts.";
            FirstLabel.Text = "Delete settings and models too";
            FirstHint.Text = "Leave this off if you may install it again.";
            SecondRow.Visibility = Visibility.Collapsed;
            MainButton.Content = "Uninstall";
            MainButton.Background = (Brush)FindResource("Live");
            MainButton.Foreground = (Brush)FindResource("Ink");
            return;
        }
        Heading.Text = Installer.Installed ? "Update Voice Typer" : "Install Voice Typer";
        Message.Text = $"Version {Updater.Current}. Type with your voice in any app.\nIf Voice Typer is running, setup closes it.";
        FirstLabel.Text = "Desktop shortcut";
        FirstHint.Text = "It's always added to the Start menu.";
        First.IsChecked = true;
        Second.IsChecked = Controller.StartsWithWindows;
        MainButton.Content = Installer.Installed ? "Update" : "Install";
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.SetTitleBarColor(new WindowInteropHelper(this).Handle, 0x1A1817); // same as the page
    }

    async void MainClick(object sender, RoutedEventArgs e)
    {
        if (done)
        {
            if (!uninstall) Process.Start(Installer.Exe);
            Close();
            return;
        }

        var (first, second) = (First.IsChecked == true, Second.IsChecked == true);
        working = true;
        Options.Visibility = Buttons.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        Heading.Text = uninstall ? "Uninstalling..." : "Installing...";
        Message.Text = "This takes a few seconds.";
        try
        {
            await Task.Run(() =>
            {
                if (uninstall) Installer.Uninstall(deleteData: first);
                else Installer.Install(desktopShortcut: first, startWithWindows: second);
            });
            ShowDone();
            if (uninstall) Closed += (_, _) => Installer.DeleteExe();
        }
        catch (Exception error)
        {
            Heading.Text = "That didn't work";
            Message.Text = error.Message;
            MainButton.Content = "Try again";
            Buttons.Visibility = Visibility.Visible;
        }
        working = false;
        Progress.Visibility = Visibility.Collapsed;
    }

    public void ShowDone()
    {
        done = true;
        Glyph.Text = "\uE73E";
        Heading.Text = uninstall ? "Voice Typer is removed" : "Voice Typer is installed";
        Message.Text = uninstall ? "You can close this window." : "Open it from the Start menu any time.\nYou can delete the setup file now.";
        Options.Visibility = CancelButton.Visibility = Visibility.Collapsed;
        MainButton.Margin = new Thickness(0);
        MainButton.Background = (Brush)FindResource("Accent");
        MainButton.Foreground = (Brush)FindResource("OnAccent");
        MainButton.Content = uninstall ? "Close" : "Open Voice Typer";
        Buttons.Visibility = Visibility.Visible;
    }

    void CancelClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = working;
        base.OnClosing(e);
    }
}
