using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;

namespace NurFurDich;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        base.OnStartup(e);
        if (SystemParameters.HighContrast)
        {
            UseSystemBrush(SystemColors.WindowBrush, "AppBrush", "Main", "Sidebar", "Surface", "Raised");
            UseSystemBrush(SystemColors.WindowTextBrush, "Text", "Secondary", "Muted", "Warning", "Error", "Success",
                "Line", "Border", "StrongBorder", "AccentBorder");
            UseSystemBrush(SystemColors.HighlightBrush, "Primary", "Focus");
            UseSystemBrush(SystemColors.HighlightTextBrush, "Ink");
            UseSystemBrush(SystemColors.ControlBrush, "Hover", "Selected", "AccentSurface");
        }
        if (e.Args is ["--mcp-study-sources", var statePath, var workspace])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                await StudyMcpServer.Run(statePath, Guid.Parse(workspace));
                Shutdown();
            }
            catch (Exception error)
            {
                using var stderr = new StreamWriter(Console.OpenStandardError(), StudyMcpServer.Utf8);
                stderr.WriteLine(error.Message);
                Shutdown(1);
            }
            return;
        }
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
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var testRoot = Path.GetDirectoryName(Path.GetFullPath(reportPath))!;
                StoragePaths.VerifyMigration(testRoot);
                await SmokeTest.VerifyStudyTools(testRoot);
                await ChatGptSignIn.VerifyProtectedStorage(testRoot);
                await SmokeTest.VerifyChatDelivery(testRoot);
                var store = new StudyStore(Path.Combine(testRoot, "ui"));
                store.Data.Workspaces.Add(new Workspace { Name = "Networking" });
                var window = new MainWindow(store);
                window.Show();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                await window.VerifyWindowControls();
                window.VerifyLibraryControls();
                await window.VerifySettingsPopups();
                window.CaptureForReview("Lernchat", Path.Combine(testRoot, "study-chat.png"));
                var sampleWorkspace = store.Data.Workspaces.Single();
                var material = new Material { Name = "Routing-Grundlagen.pdf", Pages = ["Ein Router verbindet verschiedene IP-Netze."] };
                sampleWorkspace.Materials.Add(material);
                var conversation = new Conversation { Title = "Router und Switch unterscheiden" };
                conversation.Messages.Add(new ChatMessage("Du", "Wann brauche ich einen Router und wann reicht ein Switch?", []));
                conversation.Messages.Add(new ChatMessage("Tutor", "Ein **Switch** verbindet Geräte im selben lokalen Netz. Ein **Router** verbindet verschiedene IP-Netze.\n\n**Ein Beispiel**\nDein Laptop und dein Drucker sind im selben Subnetz. Für den Druckauftrag reicht der Switch. Rufst du eine Webseite im Internet auf, geht der Verkehr über deinen Router.\n\nWas würde sich ändern, wenn der Drucker in einem anderen Subnetz wäre?", [new SourceRef(material.Id, 1)]));
                sampleWorkspace.Chats.Add(conversation);
                window.CaptureConversation(conversation, testRoot);
                window.CaptureForReview("MCP tools", Path.Combine(testRoot, "mcp-tools.png"));
                window.CaptureSettingsSections(testRoot);
                window.VerifyWorkspaceHome(testRoot);
                window.Close();
                File.WriteAllText(reportPath, "PASS: 100-message chat context and isolated conversations, paced reveal for buffered replies, formatted chat streaming and word fade, immediate chat delivery, message animation, draft recovery on cancellation, window controls and native title-bar hit testing, workspace overview and navigation, material filename filtering, Settings sections and popups, PDF imports without generated objectives, first-run storage, migration, repeated startup, and cross-process MCP stdio handshake and source lookup with simulated API-key and ChatGPT-plan streaming, quota handling, separate billing and encrypted ChatGPT session storage.");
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

    private void UseSystemBrush(Brush brush, params string[] keys)
    {
        foreach (var key in keys) Resources[key] = brush;
    }
}
