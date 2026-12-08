using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NurFurDich;

internal static class SmokeTest
{
    public static async Task Run(string sample, string report)
    {
        var root = Path.Combine(Path.GetDirectoryName(report)!, "Run-" + Guid.NewGuid().ToString("N"));
        var imported = Documents.Read(sample);
        var originalPage = await MainWindow.RenderPdfPage(sample, 13);
        var preview = new PngBitmapEncoder();
        preview.Frames.Add(BitmapFrame.Create(originalPage));
        using (var imageFile = File.Create(Path.Combine(Path.GetDirectoryName(report)!, "original-13.png")))
            preview.Save(imageFile);
        var store = new StudyStore(root);
        var module = new Workspace { Name = "Networking module" };
        store.Data.Workspaces.Add(module);
        store.Data.ActiveWorkspace = module.Id;
        store.CommitImport(module, [imported]);
        Require(module.Goals.Count == 0, "The PDF import generated learning objectives.");
        var source = new SourceRef(imported.Material.Id, 13);
        var bitmap = await MainWindow.RenderPdfPage(store.PdfPath(imported.Material.Id), 13);
        Require(bitmap.PixelWidth == 960 && bitmap.PixelHeight > 600, "Native PDF page rendering failed.");

        var settings = store.Data.Api;
        settings.Budget = 1m;
        settings.InputPrice = 1m;
        settings.OutputPrice = 5m;
        using var handler = new TestEndpoint();
        using var client = new HttpClient(handler);
        var gateway = new OpenAi(store, client, () => "test-key");
        string? streamed = null;
        var reply = await gateway.Send("Frage zu einem lokalen Testbeleg", CancellationToken.None,
            text => streamed = text, citationCount: () => 1);
        Require(reply.Sources.SequenceEqual([1]), "Citation validation failed.");
        Require(streamed == "Explained well.\nKeep going.", "Streamed text was not decoded.");
        Require(gateway.Used == 0.0002m, "Actual usage did not settle the reservation.");
        var spent = gateway.Used;
        settings.Budget = spent;
        try
        {
            await gateway.Send("Check budget", CancellationToken.None);
            throw new InvalidDataException("The budget did not stop the API call.");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("monthly budget")) { }
        Require(handler.Calls == 1, "The budget check allowed a second transport call.");

        var legacyGoal = new StudyGoal(Guid.NewGuid(), imported.Material.Id, 13, "Previously saved objective");
        module.Goals.Add(legacyGoal);
        module.Evidence.Add(new Evidence(legacyGoal.Id, "Previously saved answer", 2, "Saved feedback", DateTimeOffset.Now));
        store.Save();
        var reopened = new StudyStore(root);
        Require(reopened.Data.Workspaces.Single().Evidence.Single().GoalId == legacyGoal.Id, "Learning evidence did not survive reopen.");
        var export = Path.Combine(root, "Export.zip");
        reopened.Export(module, export);
        using (var archive = ZipFile.OpenRead(export))
            Require(archive.Entries.Count == 2 && archive.GetEntry("Workspace.json") is not null, "Export is incomplete.");
        var restored = reopened.Restore(export);
        Require(restored.Id != module.Id && restored.Evidence.Single().GoalId == restored.Goals.First(g => g.Page == 13).Id
            && File.Exists(reopened.PdfPath(restored.Materials.Single().Id)), "ZIP restore failed.");
        reopened.DeleteWorkspace(restored);
        Require(reopened.Data.Workspaces.Count == 1 && !File.Exists(reopened.PdfPath(restored.Materials.Single().Id)),
            "Delete did not remove the restored original.");
        var demo = reopened.Data.Workspaces.Single();
        var demoChat = new Conversation { Title = "Compare network topologies" };
        demoChat.Messages.Add(new ChatMessage("You", "How do star and ring topologies differ?", []));
        demoChat.Messages.Add(new ChatMessage("Tutor", "**Star topology**\nEach device connects to a central node. If one cable fails, the other connections remain available.\n\n**Ring topology**\nThe nodes form a closed ring. The effect of a break depends on the protocol and redundancy.\n\nWhat would happen if the central switch in a star failed?", [new SourceRef(imported.Material.Id,13)]));
        demo.Chats.Add(demoChat);
        var window = new MainWindow(reopened);
        window.Show();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        window.VerifyLibraryControls();
        window.CaptureForReview("Lernchat", Path.Combine(Path.GetDirectoryName(report)!, "study-chat.png"));
        window.CaptureForReview("Materials", Path.Combine(Path.GetDirectoryName(report)!, "materials.png"), source, bitmap);
        window.CaptureForReview("Settings", Path.Combine(Path.GetDirectoryName(report)!, "settings.png"));
        window.Width = 820;
        window.CaptureForReview("Lernchat", Path.Combine(Path.GetDirectoryName(report)!, "narrow.png"), width: 820);
        window.Close();
        File.WriteAllText(report, "PASS — PDF import and rendering; mocked API, citations, budget; legacy records survive local storage and ZIP restore; WPF render.");
    }

    internal static async Task VerifyStudyTools(string root)
    {
        var store = new StudyStore(Path.Combine(root, "mcp"));
        store.Data.Api.Budget = 1;
        store.Data.Api.InputPrice = 1;
        store.Data.Api.OutputPrice = 1;
        var material = new Material { Name = "Practice", Pages = ["Subnetting divides a network into smaller networks."] };
        var workspace = new Workspace();
        store.Data.Workspaces.Add(workspace);
        material.Pages.Add("Learning objectives\n- Describe the LAN topology.");
        store.CommitImport(workspace, [(material, new byte[] { 1 })]);
        Require(workspace.Goals.Count == 0 && workspace.Evidence.Count == 0, "Import created study records.");
        Require(new StudyStore(Path.Combine(root, "mcp")).Data.Workspaces.Single().Goals.Count == 0,
            "Import persisted generated learning objectives.");
        List<(SourceRef Source, string Name, string Excerpt)> sources = [];
        store.Data.Workspaces.Add(new Workspace { Materials =
            [new Material { Name = "Unrelated", Pages = ["Subnetting. Private fixture from a different workspace."] }] });
        store.Save();
        await using var tools = StudyTools.Start(store, workspace, sources);
        Require(tools.ServerProcessId != Environment.ProcessId, "The MCP server must run in a separate process.");
        using var handler = new ToolEndpoint();
        using var client = new HttpClient(handler);
        var api = new OpenAi(store, client, () => "test-key");
        var toolSignals = 0;
        var answer = await api.Send("What is subnetting?", CancellationToken.None,
            studyTools: tools, citationCount: () => sources.Count, onStudyTool: () => toolSignals++);
        Require(answer.Sources.SequenceEqual([1]) && sources.Single().Source == new SourceRef(material.Id, 1),
            "MCP lookup did not yield a valid citation.");
        Require(handler.Calls == 2 && store.Data.Charges.Count == 2, "Each request must be budgeted.");
        Require(toolSignals == 1 && tools.WasCalled, "One MCP activity notification was expected.");

        store.Data.Api.UseChatGptPlan = true;
        store.Data.Api.Budget = 0;
        store.Data.Api.ChatGptModel = "test-plan-model";
        sources.Clear();
        await using var planTools = StudyTools.Start(store, workspace, sources);
        using var planHandler = new ToolEndpoint(plan: true);
        using var planClient = new HttpClient(planHandler);
        var planGateway = new OpenAi(store, planClient,
            () => throw new InvalidDataException("The plan route tried to read an API key."),
            _ => Task.FromResult("test-plan-token"));
        var planAnswer = await planGateway.Send("What is subnetting?", CancellationToken.None,
            studyTools: planTools, citationCount: () => sources.Count);
        Require(planAnswer.Sources.SequenceEqual([1]) && planTools.WasCalled, "The plan route lost its MCP source citation.");
        Require(planHandler.Calls == 2 && store.Data.Charges.Count == 2, "The ChatGPT plan route changed the API ledger.");
        planHandler.Refuse = true;
        try
        {
            await planGateway.Send("Check plan limit", CancellationToken.None);
            throw new InvalidDataException("The plan usage limit was ignored.");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("Work and Codex allowance")) { }
        Require(planHandler.Calls == 3 && store.Data.Charges.Count == 2, "A rejected plan request changed the API ledger.");
    }

    private sealed class ToolEndpoint(bool plan = false) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public bool Refuse { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Require(request.Headers.Authorization?.Parameter == (plan ? "test-plan-token" : "test-key"),
                "The tutor used the wrong credential.");
            if (plan && request.Method == HttpMethod.Get)
            {
                Require(request.RequestUri?.AbsoluteUri == "https://api.openai.com/v1/models", "Unexpected model catalog endpoint.");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {"models":[{"slug":"hidden","display_name":"Hidden","visibility":"hidden"},
                                   {"slug":"test-plan-model","display_name":"Test model","visibility":"list"}]}
                        """)
                };
            }
            Require(request.RequestUri?.AbsoluteUri == "https://api.openai.com/v1/responses", "Unexpected tutor endpoint.");
            if (Refuse)
            {
                Calls++;
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            }
            using var data = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancel));
            var payload = data.RootElement;
            Require(payload.GetProperty("instructions").GetString()!.Contains("Reply in German"), "Tutor language must be German.");
            Require(!payload.GetProperty("store").GetBoolean(), "Tool requests must be stateless.");
            var tool = payload.GetProperty("tools")[0];
            Require(payload.GetProperty("stream").GetBoolean(), "Tool requests must be streamed.");
            if (plan)
            {
                Require(!payload.TryGetProperty("max_output_tokens", out _) &&
                    payload.GetProperty("model").GetString() == "test-plan-model", "The ChatGPT plan request fields were incorrect.");
                Require(tool.GetProperty("type").GetString() == "namespace", "The plan route requires a namespace.");
                tool = tool.GetProperty("tools")[0];
            }
            Require(tool.GetProperty("name").GetString() == "search_study_sources", "The MCP tool was not advertised.");
            object[] output;
            if (++Calls == 1)
            {
                output = [new { type = "function_call", name = "search_study_sources",
                    call_id = "call_test", arguments = "{\"query\":\"subnetting\"}" }];
            }
            else
            {
                Require(payload.GetProperty("tool_choice").GetString() == "none", "A second tool call was allowed.");
                var result = payload.GetProperty("input")[2];
                Require(result.GetProperty("call_id").GetString() == "call_test" &&
                    result.GetProperty("output").GetString()!.Contains("smaller networks") &&
                    !result.GetProperty("output").GetString()!.Contains("Private fixture"),
                    "The local search output was not returned to the model.");
                var reply = JsonSerializer.Serialize(new { text = "It divides a network.", sources = new[] { 1, 99 } });
                output = [new { type = "message", content = new[] { new { type = "output_text", text = reply } } }];
            }
            var evt = JsonSerializer.Serialize(new { type = "response.completed",
                response = new { status = "completed", usage = new { input_tokens = 500, output_tokens = 100 }, output } });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("data: " + evt + "\n\n", Encoding.UTF8, "text/event-stream")
            };
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    private sealed class TestEndpoint : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Require(request.RequestUri?.AbsoluteUri == "https://api.openai.com/v1/responses", "Unexpected API endpoint.");
            Require(request.Headers.Authorization?.Parameter == "test-key", "Missing credential.");
            using var sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Require(!sent.RootElement.GetProperty("store").GetBoolean(), "Response storage must be disabled.");
            Require(sent.RootElement.GetProperty("stream").GetBoolean(), "Streaming must be enabled.");
            Require(sent.RootElement.GetProperty("text").GetProperty("format").GetProperty("strict").GetBoolean(),
                "Structured output must be strict.");
            const string modelOutput = "{\"text\":\"Explained well.\\nKeep going.\",\"sources\":[1,9,1]}";
            var result = JsonSerializer.Serialize(new
            {
                type = "response.completed",
                response = new
                {
                    status = "completed", usage = new { input_tokens = 100, output_tokens = 20 },
                    output = new[] { new { type = "message", content = new[] { new { type = "output_text", text = modelOutput } } } }
                }
            });
            const string deltaType = "response.output_text.delta";
            var first = JsonSerializer.Serialize(new { type = deltaType, delta = modelOutput[..24] });
            var second = JsonSerializer.Serialize(new { type = deltaType, delta = modelOutput[24..] });
            var stream = $"data: {first}\n\ndata: {second}\n\ndata: {result}\n\n";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(stream, Encoding.UTF8, "text/event-stream") };
        }
    }
}

public partial class MainWindow
{
    internal void VerifyLibraryControls()
    {
        if (page != "Home" || LibraryWidth.Width.Value != 0)
            throw new InvalidOperationException("The app did not start on the workspace overview.");
        Navigate("Lernchat");
        HistoryFilter.Text = "A search that matches nothing";
        if (ChatList.Children.OfType<System.Windows.Controls.Button>().Any(b => b.IsVisible))
            throw new InvalidOperationException("Conversation filtering failed.");
        HistoryFilter.Clear();
        ToggleLibrary(this, new RoutedEventArgs());
        if (LibraryWidth.Width.Value != 0) throw new InvalidOperationException("The sidebar did not close.");
        ToggleLibrary(this, new RoutedEventArgs());
        if (Navigation.Children.Count != 2)
            throw new InvalidOperationException("The old learning workflow is still visible.");
        foreach (var title in new[] { "Materials", "Lernchat" })
        {
            var button = Navigation.Children.OfType<System.Windows.Controls.Button>().Single(b =>
                System.Windows.Automation.AutomationProperties.GetName(b) == title);
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (page != title || PageHost.Content is null) throw new InvalidOperationException("Navigation: " + title);
        }
        var toolButton = HeaderActions.Children.OfType<System.Windows.Controls.Button>()
            .Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == "MCP-Quellensuche verwalten");
        toolButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        RequireMcpPage();
        Navigate("Lernchat");
        PutInComposer("Practice question");
        if (draft != "Practice question") throw new InvalidOperationException("Chat input failed.");
        PutInComposer("");
        VerifyChatEnter();
    }

    private static void VerifyChatEnter()
    {
        var editor = new TextBox { Text = "First/Second", AcceptsReturn = true, MaxLength = 30 };
        editor.Select(5, 1);
        var sends = 0;
        void Send() => sends++;

        if (!HandleChatEnter(editor, System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.Control, Send) ||
            editor.Text != $"First{Environment.NewLine}Second" || editor.CaretIndex != 5 + Environment.NewLine.Length || sends != 0)
            throw new InvalidOperationException("Ctrl+Enter did not insert a line break at the selection.");
        if (!HandleChatEnter(editor, System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.None, Send) || sends != 1)
            throw new InvalidOperationException("Enter did not send the draft.");
        editor.Clear();
        if (!HandleChatEnter(editor, System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.None, Send) || sends != 1)
            throw new InvalidOperationException("Enter sent an empty draft.");
    }

    internal async Task VerifySettingsPopups()
    {
        Navigate("Settings");
        var content = (DockPanel)PageHost.Content;
        var tabs = content.Children.OfType<TabControl>().Single();
        var tutor = (ScrollViewer)((TabItem)tabs.Items[0]).Content;
        var selector = Find<ComboBox>(tutor).Single(choice =>
            System.Windows.Automation.AutomationProperties.GetName(choice) == "Tutor connection mode");
        await CheckPopup(selector);

        var model = Find<ComboBox>(tutor).Single(choice =>
            System.Windows.Automation.AutomationProperties.GetName(choice) == "ChatGPT model");
        var panel = Find<StackPanel>(tutor).Single(container =>
            container.Children.OfType<WrapPanel>().Any() && Find<ComboBox>(container).Contains(model));
        panel.Visibility = Visibility.Visible;
        model.IsEnabled = true;
        model.ItemsSource = new[] { new ChatGptModel("mock", "Example model") };
        await CheckPopup(model);
        tabs.SelectedIndex = 1;
        if (tabs.SelectedContent is not ScrollViewer privacy || Find<CheckBox>(privacy).Count() != 2)
            throw new InvalidDataException("Privacy settings did not show both sharing controls.");
        tabs.SelectedIndex = 2;
        if (tabs.SelectedContent is not ScrollViewer backups ||
            !Find<Button>(backups).Any(button => Equals(button.Content, "Export ZIP")))
            throw new InvalidDataException("Workspace backup actions are missing.");
        tabs.SelectedIndex = 0;
        Navigate("Settings");

        static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                if (child is T match) yield return match;
                foreach (var descendant in Find<T>(child)) yield return descendant;
            }
        }

        static async Task CheckPopup(ComboBox control)
        {
            control.ApplyTemplate();
            control.IsDropDownOpen = true;
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            try
            {
                if (control.Template.FindName("PART_Popup", control) is not Popup { IsOpen: true, Child: Border frame } ||
                    frame.Background is not SolidColorBrush background || background.Color.R > 64 ||
                    control.ItemContainerGenerator.ContainerFromIndex(0) is not ComboBoxItem item ||
                    item.Foreground is not SolidColorBrush foreground || foreground.Color.R < 224)
                    throw new InvalidDataException("A Settings choice popup did not display dark styling and readable items.");
            }
            finally { control.IsDropDownOpen = false; }
        }
    }

    private void RequireMcpPage()
    {
        if (page != "MCP tools" ||
            PageHost.Content is not System.Windows.Controls.ScrollViewer scroll ||
            scroll.Content is not System.Windows.Controls.StackPanel panel)
            throw new InvalidOperationException("The MCP control did not open its settings.");
        var sharing = (StackPanel)panel.Children.OfType<Border>().First().Child;
        var toggle = sharing.Children.OfType<CheckBox>().Single();
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if (!store.Data.Api.ShareSources)
            throw new InvalidOperationException("The MCP setting was not saved.");
        toggle.IsChecked = false;
        toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if (store.Data.Api.ShareSources)
            throw new InvalidOperationException("The MCP setting could not be disabled.");
    }

    internal void CaptureConversation(Conversation conversation, string root)
    {
        SelectChat(conversation);
        CaptureForReview("Lernchat", Path.Combine(root, "conversation.png"));
        CaptureForReview("Lernchat", Path.Combine(root, "conversation-narrow.png"), width: 820);
        showMeta = true;
        CaptureForReview("Lernchat", Path.Combine(root, "conversation-notes.png"), width: 1180);
        showMeta = false;
        CaptureForReview("Materials", Path.Combine(root, "materials.png"));
        var materials = (StackPanel)((ScrollViewer)PageHost.Content).Content;
        var toolbar = materials.Children.OfType<DockPanel>().Single();
        var filter = toolbar.Children.OfType<Grid>().Single().Children.OfType<TextBox>().Single();
        var files = materials.Children.OfType<StackPanel>().Single();
        filter.Text = "unmatched";
        if (files.Children.OfType<Button>().Any())
            throw new InvalidDataException("The filename filter did not hide non-matching PDFs.");
        filter.Clear();
        if (!files.Children.OfType<Button>().Any())
            throw new InvalidDataException("Clearing the filename filter did not restore the PDF list.");
    }

    internal void CaptureSettingsSections(string root)
    {
        settingsSection = 0;
        CaptureForReview("Settings", Path.Combine(root, "settings.png"));
        settingsSection = 1;
        CaptureForReview("Settings", Path.Combine(root, "settings-privacy.png"));
        settingsSection = 2;
        CaptureForReview("Settings", Path.Combine(root, "settings-backups.png"));
        settingsSection = 0;
    }

    internal void VerifyWorkspaceHome(string root)
    {
        store.Data.Workspaces.AddRange([
            new Workspace { Name = "Windows Administration" },
            new Workspace { Name = "Web Development" },
            new Workspace { Name = "Databases and Data Modelling" },
            new Workspace { Name = "Linux Fundamentals" },
            new Workspace { Name = "Project Management" }
        ]);
        CaptureForReview("Home", Path.Combine(root, "workspace-home.png"), width: 1160);
        var cards = GetCards();
        var wideColumns = VerifyCards(cards);
        CaptureForReview("Home", Path.Combine(root, "workspace-home-narrow.png"), width: 820);
        cards = GetCards();
        if (VerifyCards(cards) >= wideColumns)
            throw new InvalidDataException("The workspace overview did not wrap on a narrow window.");
        var target = store.Data.Workspaces.Last();
        cards.Children.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (page != "Lernchat" || workspace != target || store.Data.ActiveWorkspace != target.Id)
            throw new InvalidDataException("The workspace card did not open its workspace.");
        PutInComposer("A draft to keep");
        HomeNav.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        GetCards().Children.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (composer?.Text != "A draft to keep")
            throw new InvalidDataException("Returning to the same workspace discarded its draft.");

        WrapPanel GetCards() => ((StackPanel)((ScrollViewer)PageHost.Content).Content).Children.OfType<WrapPanel>().Single();

        int VerifyCards(WrapPanel grid)
        {
            var buttons = grid.Children.OfType<Button>().ToArray();
            if (buttons.Length != store.Data.Workspaces.Count ||
                buttons.Any(button => button.ActualWidth < 150 || Math.Abs(button.ActualWidth - button.ActualHeight) > 1))
                throw new InvalidDataException("The workspace overview did not render every workspace as a square card.");
            return buttons.Count(button => button.TranslatePoint(new Point(0, 0), grid).Y == 0);
        }
    }

    internal void CaptureForReview(string view, string output, SourceRef? reference = null, ImageSource? original = null, int width = 1000)
    {
        page = view;
        shownSource = reference;
        Render();
        var surface = (FrameworkElement)Content;
        if (original is not null && FindPdfImage(surface) is { } image)
            image.Source = original;
        Width = width;
        Height = 725;
        UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth), (int)Math.Ceiling(surface.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(output);
        encoder.Save(stream);
    }

    private static System.Windows.Controls.Image? FindPdfImage(DependencyObject parent)
    {
        if (parent is System.Windows.Controls.Image image && image.Name == "OriginalPageImage") return image;
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            if (FindPdfImage(child) is { } found) return found;
        return null;
    }
}
