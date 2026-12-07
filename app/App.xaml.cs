using System.IO;
using System.Threading;
using System.Windows;

namespace JustForYou;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        base.OnStartup(e);
        if (e.Args is ["--self-test", var sample, var report])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                await SmokeTest.Run(sample, report);
                Shutdown();
            }
            catch (Exception error)
            {
                File.WriteAllText(report, error.ToString());
                Shutdown(1);
            }
            return;
        }

        if (e.Args is ["--self-test-storage", var reportPath])
        {
            try
            {
                var testRoot = Path.GetDirectoryName(Path.GetFullPath(reportPath))!;
                StoragePaths.VerifyMigration(testRoot);
                await SmokeTest.VerifyStudyTools(testRoot);
                var store = new StudyStore(Path.Combine(testRoot, "ui"));
                store.Data.Workspaces.Add(new Workspace { Name = "Networking" });
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var window = new MainWindow(store);
                window.Show();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                window.VerifyLibraryControls();
                window.CaptureForReview("Study chat", Path.Combine(testRoot, "study-chat.png"));
                window.CaptureForReview("Settings", Path.Combine(testRoot, "settings.png"));
                window.Close();
                File.WriteAllText(reportPath, "PASS: English interface navigation, English objective extraction, first-run storage, migration, repeated startup, and MCP source lookup with simulated streaming.");
                Shutdown();
            }
            catch (Exception error)
            {
                File.WriteAllText(reportPath, error.ToString());
                Shutdown(1);
            }
            return;
        }

        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var suffix = identity.User?.Value ?? Environment.UserName;
        var guard = new Mutex(true, "Local\\NurFurDich-" + suffix, out var first);
        if (!first)
        {
            guard.Dispose();
            MessageBox.Show("Nur Für Dich is already open.", "Nur Für Dich");
            Shutdown();
            return;
        }
        Exit += (_, _) =>
        {
            guard.ReleaseMutex();
            guard.Dispose();
        };
        try
        {
            var root = StoragePaths.PrepareUserData();
            var window = new MainWindow(new StudyStore(root));
            MainWindow = window;
            window.Show();
        }
        catch (Exception error)
        {
            MessageBox.Show("Could not open the local data.\n\n" + error.Message, "Nur Für Dich");
            Shutdown(1);
        }
    }
}
