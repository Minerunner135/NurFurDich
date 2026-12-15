using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace NurFurDich;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        base.OnStartup(e);
        // Self-tests generate their own wheel packets. A key held in a different
        // application must not turn a simulated scroll into a zoom gesture.
        ChatScrollMotion.RegisterWheelHandling(e.Args is ["--self-test-storage" or "--self-test-reduced-motion", _]
            ? static () => SmokeTest.WheelModifiers
            : static () => Keyboard.Modifiers);
        if (SystemParameters.HighContrast)
        {
            UseSystemBrush(SystemColors.WindowBrush, "AppBrush", "Main", "Sidebar", "Surface", "Raised",
                "Subtle", "LibraryPaper", "InputPaper", "Bubble", "Overlay", "IconPlate", "Pale", "CardShadow");
            UseSystemBrush(SystemColors.WindowTextBrush, "Text", "Secondary", "Muted", "Warning", "Error", "Success",
                "Line", "Border", "StrongBorder", "AccentBorder", "PaperEdge", "TileEdge", "BubbleEdge");
            UseSystemBrush(SystemColors.HighlightBrush, "Primary", "Focus", "Action", "FocusLine");
            UseSystemBrush(SystemColors.HighlightTextBrush, "Ink");
            UseSystemBrush(SystemColors.ControlBrush, "Hover", "Selected", "AccentSurface", "NavigationActive");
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

        if (e.Args is ["--self-test-storage" or "--self-test-reduced-motion", var reportPath])
        {
            try
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                if (e.Args[0] == "--self-test-reduced-motion")
                    AppContext.SetSwitch("NurFurDich.ReduceMotion", true);
                var testRoot = Path.GetDirectoryName(Path.GetFullPath(reportPath))!;
                var data = Directory.CreateDirectory(Path.Combine(testRoot, "Run-" + Guid.NewGuid().ToString("N"))).FullName;
                StoragePaths.VerifyMigration(data);
                await NurFurDich.MainWindow.VerifyRecovery(data, testRoot);
                SmokeTest.VerifyBackupSafety(data);
                await SmokeTest.VerifyStudyTools(data);
                await SmokeTest.VerifyPdfTutor(data, testRoot);
                await ChatGptSignIn.VerifyProtectedStorage(data);
                await SmokeTest.VerifyChatDelivery(data);
                await SmokeTest.VerifyStudyFeatures(data, testRoot);
                await NurFurDich.MainWindow.VerifyGoals(data, testRoot);
                var store = new StudyStore(Path.Combine(data, "ui"));
                var firstRun = SmokeTest.TestWindow(store);
                firstRun.Show();
                firstRun.CaptureForReview("Home", Path.Combine(testRoot, "first-run.png"));
                firstRun.VerifyFirstRunActions(testRoot);
                firstRun.Close();
                store.Data.Workspaces.Add(new Workspace { Name = "Networking" });
                var window = SmokeTest.TestWindow(store);
                window.Show();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                await window.VerifyWindowControls();
                await window.VerifyLibraryControls();
                await window.VerifySettingsPopups();
                await window.VerifySettingsEdits(testRoot);
                window.CaptureForReview("Lernchat", Path.Combine(testRoot, "study-chat.png"));
                var sampleWorkspace = store.Data.Workspaces.Single();
                var material = new Material { Name = "Routing-Grundlagen.pdf", Pages = ["Ein Router verbindet verschiedene IP-Netze."] };
                sampleWorkspace.Materials.Add(material);
                var conversation = new Conversation { Title = "Router und Switch unterscheiden" };
                conversation.Messages.Add(new ChatMessage("Du", "Wann brauche ich einen Router und wann reicht ein Switch?", []));
                conversation.Messages.Add(new ChatMessage("Tutor", "Ein **Switch** verbindet Geräte im selben lokalen Netz. Ein **Router** verbindet verschiedene IP-Netze.\n\n**Ein Beispiel**\nDein Laptop und dein Drucker sind im selben Subnetz. Für den Druckauftrag reicht der Switch. Rufst du eine Webseite im Internet auf, geht der Verkehr über deinen Router.\n\nWas würde sich ändern, wenn der Drucker in einem anderen Subnetz wäre?", [new SourceRef(material.Id, 1)]));
                sampleWorkspace.Chats.Add(conversation);
                window.CaptureConversation(conversation, testRoot);
                await window.VerifyQuickSearch(testRoot);
                window.CaptureForReview("MCP tools", Path.Combine(testRoot, "mcp-tools.png"));
                window.CaptureSettingsSections(testRoot);
                window.VerifyWorkspaceHome(testRoot);
                window.VerifyOverview(testRoot);
                await window.VerifyLayout(testRoot);
                await window.VerifyStudyAnswer(testRoot);
                await window.VerifyLongChat(testRoot);
                window.Close();
                File.WriteAllText(reportPath, "PASS: Startup, storage migration, recovery and ZIP safeguards. " +
                    "Workspace actions, window controls, navigation, settings, notes, drafts, search and long chat history. " +
                    "Workspace memory, manual goals, incremental scans, adaptive practice and spaced cards. " +
                    "Timed mock exams, Word and PowerPoint text, highlights and local daily backup rotation. " +
                    "Language selection, onboarding, chat variants, pinning, image privacy and local math layout. " +
                    "100-message chat isolation, response formatting, animation, offline retries and cancellation. " +
                    "Learning objectives, official-first analysis, LB grouping, source privacy, cancellation and ZIP relinking. " +
                    "PDF evidence for factual answers, quotation checks, one-turn permission and saved notices. " +
                    "Local MCP stdio discovery and source lookup, simulated API and ChatGPT plan streams, " +
                    "quota and billing separation, signed-out guidance and encrypted session storage.");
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
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var library = OpenLibrary();
            if (library is null) { Shutdown(); return; }
            var window = new MainWindow(library);
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();
        }
        catch (Exception error)
        {
            MessageBox.Show("Could not open the local data.\n\n" + error.Message, "Nur Für Dich");
            Shutdown(1);
        }
    }

    private static StudyStore? OpenLibrary()
    {
        while (true)
        {
            string? root = null;
            try
            {
                root = StoragePaths.PrepareUserData();
                // Preparation always creates the first state. Never mistake a file removed by sync
                // between selecting the library and loading it for a brand-new installation.
                using var state = File.Open(Path.Combine(root, StoragePaths.StateFile), FileMode.Open, FileAccess.Read, FileShare.Read);
                return new StudyStore(root);
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                var dialog = new StorageRecovery(root, error);
                dialog.ShowDialog();
                if (!dialog.RetryRequested) return dialog.Recovered;
            }
        }
    }

    private void UseSystemBrush(Brush brush, params string[] keys)
    {
        foreach (var key in keys) Resources[key] = brush;
    }
}
