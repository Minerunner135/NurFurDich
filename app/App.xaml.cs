using System.IO;
using System.Threading;
using System.Windows;

namespace NurFurDich;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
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

        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var suffix = identity.User?.Value ?? Environment.UserName;
        var guard = new Mutex(true, "Local\\NurFurDich-" + suffix, out var first);
        if (!first)
        {
            guard.Dispose();
            MessageBox.Show("Nur Für Dich ist bereits geöffnet.", "Nur Für Dich");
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
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NurFurDich");
            var window = new MainWindow(new StudyStore(root));
            MainWindow = window;
            window.Show();
        }
        catch (Exception error)
        {
            MessageBox.Show("Die lokalen Daten konnten nicht geöffnet werden.\n\n" + error.Message, "Nur Für Dich");
            Shutdown(1);
        }
    }
}
