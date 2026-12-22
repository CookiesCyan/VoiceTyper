using System.Windows;
using System.Windows.Forms;

namespace VoiceTyper;

static class Program
{
    const string ShowEvent = "VoiceTyper.Show";
    public const string ExitEvent = "VoiceTyper.Exit";

    [STAThread]
    static void Main(string[] args)
    {
        var uninstall = args is ["--uninstall", ..];
        if ((uninstall || Installer.IsSetup) && args.Contains("--silent"))
        {
            if (uninstall)
            {
                Installer.Uninstall(deleteData: false);
                Installer.DeleteExe();
            }
            else Installer.Install(desktopShortcut: true, startWithWindows: Controller.StartsWithWindows);
            return;
        }

        WindowsFormsSynchronizationContext.AutoInstall = false;
        ApplicationConfiguration.Initialize();
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, ThemeMode = ThemeMode.Dark };

        if (args is ["--selftest", var wav, var folder])
        {
            app.Startup += (_, _) => SelfTest.Run(wav, folder);
            app.Run();
            return;
        }

        if (uninstall || Installer.IsSetup)
        {
            app.ShutdownMode = ShutdownMode.OnLastWindowClose;
            app.Run(new SetupWindow(uninstall));
            return;
        }

        var updated = args is ["--updated", _, ..];
        if (updated)
        {
            Updater.FinishUpdate(int.Parse(args[1]));
            Installer.RefreshVersion();
        }

        using var mutex = new Mutex(true, "VoiceTyper.SingleInstance", out var first);
        using var exit = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEvent);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);
        if (!first)
        {
            show.Set(); // the copy that is already running opens its window
            return;
        }

        app.Startup += (_, _) =>
        {
            var controller = new Controller(Settings.Load());
            controller.Start();
            if (updated) controller.NotifyUpdated();
            ThreadPool.RegisterWaitForSingleObject(show, (_, _) => app.Dispatcher.BeginInvoke(controller.ShowWindow), null, -1, false);
            ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => app.Dispatcher.BeginInvoke(controller.Exit), null, -1, true);
            if (!args.Contains("--tray")) controller.ShowWindow();
        };
        app.Run();
    }
}
