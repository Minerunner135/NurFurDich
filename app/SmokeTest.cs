using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NurFurDich;

internal static class SmokeTest
{
    public static async Task Run(string sample, string report)
    {
        var root = Path.Combine(Path.GetDirectoryName(report)!, "Run-" + Guid.NewGuid().ToString("N"));
        WorkspaceBackupTest.Verify(Path.Combine(root, "backup-roundtrip"));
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
        File.WriteAllText(report, "PASS — PDF import and rendering; mocked API, citations, budget; legacy records survive local storage and ZIP restore; 60/61 PDF backup round trips; WPF render.");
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
            studyTools: planTools, citationCount: () => sources.Count,
            history: [new ChatMessage("Tutor", "We were studying networks.", [])]);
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
                var prior = payload.GetProperty("input")[0];
                Require(prior.GetProperty("role").GetString() == "assistant" &&
                    prior.GetProperty("content").GetString() == "We were studying networks.",
                    "The ChatGPT plan route lost its chat history.");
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
                var input = payload.GetProperty("input");
                var result = input[input.GetArrayLength() - 1];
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

    internal static async Task VerifyChatDelivery(string root)
    {
        var store = new StudyStore(Path.Combine(root, "chat-delivery"));
        var workspace = new Workspace { Name = "Chat delivery test" };
        store.Data.Workspaces.Add(workspace);
        store.Data.Api.Budget = 1;
        store.Data.Api.InputPrice = 1;
        store.Data.Api.OutputPrice = 1;
        var reply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new TestEndpoint(reply.Task);
        using var client = new HttpClient(handler);
        var window = new MainWindow(store, new OpenAi(store, client, () => "test-key"));
        window.Show();
        try
        {
            await window.VerifyChatDelivery(reply);
            await window.VerifyChatContext(workspace, handler.Inputs);
        }
        finally { window.Close(); }
    }

    private sealed class TestEndpoint(Task? replyGate = null) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public List<JsonElement> Inputs { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Require(request.RequestUri?.AbsoluteUri == "https://api.openai.com/v1/responses", "Unexpected API endpoint.");
            Require(request.Headers.Authorization?.Parameter == "test-key", "Missing credential.");
            using var sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Inputs.Add(sent.RootElement.GetProperty("input").Clone());
            Require(!sent.RootElement.GetProperty("store").GetBoolean(), "Response storage must be disabled.");
            Require(sent.RootElement.GetProperty("stream").GetBoolean(), "Streaming must be enabled.");
            Require(sent.RootElement.GetProperty("text").GetProperty("format").GetProperty("strict").GetBoolean(),
                "Structured output must be strict.");
            if (replyGate is not null) await replyGate.WaitAsync(cancellationToken);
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
    internal async Task VerifyChatContext(Workspace active, IReadOnlyList<JsonElement> requests)
    {
        var longChat = new Conversation { Title = "History limit test" };
        var secondChat = new Conversation { Title = "Separate conversation" };
        var anotherWorkspace = new Workspace { Name = "Separate workspace" };
        var outside = new Conversation { Title = "Outside conversation" };
        outside.Messages.Add(new ChatMessage("Du", "Other workspace marker", []));
        anotherWorkspace.Chats.Add(outside);
        store.Data.Workspaces.Add(anotherWorkspace);
        active.Meta.Add(new ChatMessage("Tutor", "Notes marker", []));
        secondChat.Messages.Add(new ChatMessage("You", "Second chat marker", []));
        active.Chats.AddRange([longChat, secondChat]);

        const int total = OpenAi.HistoryLimit + 2;
        for (int index = 0; index < total; index++)
            longChat.Messages.Add(new ChatMessage(index % 2 == 0 ? "Du" : "Tutor",
                $"History entry {index:000} " + new string('x', index == 2 ? 1_200 : 460), []));
        var expected = longChat.Messages.TakeLast(OpenAi.HistoryLimit)
            .Select(message => (message.Role == "Tutor" ? "assistant" : "user", message.Text)).ToArray();
        await SendIn(longChat, "Current question");
        VerifyRequest([.. expected, ("user", "Current question")]);

        await SendIn(secondChat, "Question in second chat");
        VerifyRequest([("user", "Second chat marker"), ("user", "Question in second chat")]);

        var chatCount = active.Chats.Count;
        HistorySearchToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        HistoryFilter.Text = "a filter that excludes new chats";
        NewChatButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var created = chat ?? throw new InvalidOperationException("The new chat was not selected.");
        var newRow = ChatList.Children.OfType<Border>().First();
        var newSelection = ((DockPanel)newRow.Child).Children.OfType<Button>().Last();
        var savedWorkspace = new StudyStore(Path.GetDirectoryName(store.StatePath)!).Data.Workspaces.Single(item => item.Id == active.Id);
        if (active.Chats.Count != chatCount + 1 || active.Chats.Last() != created || created.Messages.Count != 0 ||
            savedWorkspace.Chats.Last().Title != Conversation.DefaultTitle || page != "Lernchat" ||
            HistoryFilter.Text.Length != 0 || newRow.Visibility != Visibility.Visible || !Selector.GetIsSelected(newRow) ||
            System.Windows.Automation.AutomationProperties.GetItemStatus(newSelection) != "Aktiver Chat")
            throw new InvalidOperationException("The plus button did not save, show and select the new chat immediately.");

        const string question = "Question in a new chat";
        PutInComposer(question);
        await Send(composer ?? throw new InvalidOperationException("Missing test editor."));
        VerifyRequest([("user", question)]);
        if (chat != created || active.Chats.Count != chatCount + 1 || created.Title != question ||
            created.Messages.Count != 2)
            throw new InvalidOperationException("Sending the first message created a second chat or did not title the selected chat.");

        var row = ChatList.Children.OfType<Border>().First();
        var menuButton = ((DockPanel)row.Child).Children.OfType<Button>().First();
        menuButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var menu = menuButton.ContextMenu;
        if (!menu.IsOpen || !menu.Items.OfType<MenuItem>().Select(item => item.Header)
                .SequenceEqual(new[] { "Umbenennen", "Löschen" }))
            throw new InvalidOperationException("The chat actions did not open from the row.");
        menu.IsOpen = false;

        PutInComposer("Keep my draft");
        SetChatTitle(created, "Renamed test chat");
        if (Breadcrumb.Text != "Renamed test chat" || composer?.Text != "Keep my draft" ||
            active.Chats.Last().Title != "Renamed test chat" || Reload().Chats.Last().Title != "Renamed test chat")
            throw new InvalidOperationException("Renaming did not preserve the current chat and save its title.");
        DeleteChat(created);
        if (active.Chats.Contains(created) || Reload().Chats.Any(item => item.Title == "Renamed test chat") ||
            chat != secondChat || page != "Lernchat")
            throw new InvalidOperationException("Deleting did not save the removal and select the next chat.");

        showMeta = true;
        RenderInspector();
        var noteSections = (StackPanel)((ScrollViewer)InspectorHost.Content).Content;
        var noteChat = (StackPanel)noteSections.Children.OfType<Border>().Last().Child;
        var noteEditor = noteChat.Children.OfType<TextBox>().Single();
        noteEditor.Text = "Question about notes";
        await Send(noteEditor, meta: true);
        VerifyRequest([("assistant", "Notes marker"), ("user", "Question about notes")]);

        Workspace Reload() => new StudyStore(Path.GetDirectoryName(store.StatePath)!).Data.Workspaces.Single(item => item.Id == active.Id);

        async Task SendIn(Conversation target, string question)
        {
            SelectChat(target);
            PutInComposer(question);
            await Send(composer ?? throw new InvalidOperationException("Missing test editor."));
        }

        void VerifyRequest((string Role, string Text)[] messages)
        {
            var sent = requests[^1].EnumerateArray().Select(item =>
                (item.GetProperty("role").GetString() ?? throw new InvalidDataException("Missing message role."),
                 item.GetProperty("content").GetString() ?? throw new InvalidDataException("Missing message text."))).ToArray();
            if (!sent.SequenceEqual(messages))
                throw new InvalidOperationException("The request did not contain exactly the current conversation's full context.");
        }
    }

    internal async Task VerifyChatDelivery(TaskCompletionSource reply)
    {
        VerifyStreamingFormatting();
        await VerifyBurstPlayback();
        Navigate("Lernchat");
        UpdateLayout();
        const string original = "  Meine Testfrage  ";
        PutInComposer(original);
        var editor = composer ?? throw new InvalidOperationException("The composer was not created.");
        var question = (TextBlock)QuestionBubble(original, compact: false).Child;
        var replyDocument = CreateAnswer("Tutor", compact: false).View.Document;
        var chatTypeface = new Typeface(question.FontFamily, question.FontStyle, question.FontWeight, question.FontStretch);
        if (!chatTypeface.TryGetGlyphTypeface(out var face) ||
            !face.FamilyNames.Values.Contains("Cantarell") ||
            !face.CharacterToGlyphMap.ContainsKey('ä') ||
            !replyDocument.FontFamily.Equals(question.FontFamily) ||
            editor.FontFamily.Equals(question.FontFamily) || HomeNav.FontFamily.Equals(question.FontFamily))
            throw new InvalidOperationException("Cantarell was not loaded for message bodies only.");
        editor.Select(2, 5);
        var first = Send(editor);
        var clearedWhileSending = editor.Text.Length == 0 && draft.Length == 0 && editor.IsReadOnly &&
            !first.IsCompleted && chatTimeline?.Children.OfType<StackPanel>().Any() == true;
        var hasAnimation = !SystemParameters.ClientAreaAnimation ||
            MessageMotionLayer.Children.Count == 1 &&
            MessageMotionLayer.Children[0] is Border { RenderTransform: TransformGroup motion } &&
            motion.Children.All(transform => transform.HasAnimatedProperties);
        pending?.Cancel();
        await first;
        if (!clearedWhileSending || !hasAnimation)
            throw new InvalidOperationException("A question did not leave the composer immediately.");
        if (editor.Text != original || editor.SelectionStart != 2 || editor.SelectionLength != 5 ||
            editor.IsReadOnly || MessageMotionLayer.Children.Count != 0)
            throw new InvalidOperationException("Cancelling a question did not restore the draft and clear its animation.");

        var second = Send(editor);
        var clearedAgain = editor.Text.Length == 0;
        var liveAnswer = chatTimeline!.Children.OfType<StackPanel>().Last().Children.OfType<StackPanel>().Single();
        var liveView = liveAnswer.Children.OfType<RichTextBox>().Single();
        var originalTimeline = chatTimeline;
        var readingOffset = await VerifyChatWheel(originalTimeline);
        reply.SetResult();
        await second;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (originalTimeline.Parent is not ScrollViewer viewer || Math.Abs(viewer.VerticalOffset - readingOffset) > 1)
            throw new InvalidOperationException("The live answer pulled the chat away from the reading position.");
        if (!clearedAgain || composer?.Text.Length != 0 || MessageMotionLayer.Children.Count != 0 ||
            chat?.Messages.Count != 2 || chat.Messages[0].Text != original.Trim())
            throw new InvalidOperationException("A delivered question was not recorded exactly once with an empty composer.");
        if (chatTimeline != originalTimeline || liveAnswer.Children.OfType<RichTextBox>().Single() != liveView ||
            !new System.Windows.Documents.TextRange(liveView.Document.ContentStart, liveView.Document.ContentEnd)
                .Text.Contains("Explained well.", StringComparison.Ordinal))
            throw new InvalidOperationException("The streamed answer was replaced instead of completed in place.");
    }

    private async Task<double> VerifyChatWheel(StackPanel timeline)
    {
        if (timeline.Parent is not ScrollViewer viewer ||
            chatScroll is not { } motion)
            throw new InvalidOperationException("The chat scroll viewer was not created.");
        timeline.Children.Insert(0, new Border { Height = 1500 });
        motion.ScrollToEnd();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var bottom = viewer.VerticalOffset;
        if (bottom < 100 || !motion.IsAtEnd)
            throw new InvalidOperationException("The chat did not start at the bottom.");

        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120)
        {
            RoutedEvent = PreviewMouseWheelEvent
        };
        timeline.RaiseEvent(wheel);
        if (!wheel.Handled || (SystemParameters.ClientAreaAnimation &&
            Math.Abs(viewer.VerticalOffset - bottom) > 1))
            throw new InvalidOperationException("The chat did not ease into its wheel movement.");
        if (SystemParameters.ClientAreaAnimation && motion.IsAtEnd)
            throw new InvalidOperationException("Scrolling up did not immediately stop following replies.");

        await Task.Delay(650);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (bottom - viewer.VerticalOffset is < 40 or > 52 || motion.IsAtEnd)
            throw new InvalidOperationException("One wheel step did not move by roughly two lines.");
        return viewer.VerticalOffset;
    }

    private async Task VerifyBurstPlayback()
    {
        const string burst = "Diese simulierte Antwort kommt in einem Paket. Trotzdem werden ihre Wörter über mehrere sichtbare Schritte eingeblendet.";
        var answer = CreateAnswer("Tutor", compact: false);
        var steps = new List<(string Text, bool Complete)>();
        var animation = new ChatAnswerPlayback((text, complete) =>
        {
            steps.Add((text, complete));
            answer.Update(text, complete);
        }, enabled: true, CancellationToken.None);

        animation.Push(burst);
        var drained = animation.FinishAsync(burst);
        if (steps.Count != 1 || steps[0].Complete || steps[0].Text.Length >= burst.Length || drained.IsCompleted)
            throw new InvalidOperationException("A buffered answer appeared as one block.");
        await drained;
        if (steps.Count < 4 || steps[^1] != (burst, true) ||
            steps.Zip(steps.Skip(1)).Any(pair => !pair.Second.Text.StartsWith(pair.First.Text, StringComparison.Ordinal)))
            throw new InvalidOperationException("The buffered answer did not reveal progressively.");
        var displayed = new System.Windows.Documents.TextRange(answer.View.Document.ContentStart, answer.View.Document.ContentEnd);
        if (displayed.Text.TrimEnd() != burst)
            throw new InvalidOperationException("Paced reveal did not preserve the full response.");
    }

    private void VerifyStreamingFormatting()
    {
        const string sample = "## Überblick\r\n\r\nEin kurzer Einstieg.\n\n- Ein **fettes Wort** und \u0060Code\u0060.\n- Noch ein Punkt\n\n### Nächste Schritte\n1. Erst prüfen\n2. Dann üben\n\n\u0060\u0060\u0060\nCode  mit Abstand\n\u0060\u0060\u0060\n\nLetzter Absatz.";
        var live = CreateAnswer("Tutor", compact: false);
        var saved = CreateAnswer("Tutor", compact: false);
        for (int index = 1; index <= sample.Length; index++)
            live.Update(sample[..index], reveal: false);
        var first = live.View.Document.Blocks.FirstBlock;
        live.Update(sample, complete: true, reveal: false);
        saved.Update(sample, complete: true, reveal: false);
        if (live.View.Document.Blocks.FirstBlock != first || Plain(live) != Plain(saved) ||
            !Plain(live).Contains("•  Ein fettes Wort und Code.", StringComparison.Ordinal) ||
            !Plain(live).Contains("2.  Dann üben", StringComparison.Ordinal) ||
            !Plain(live).Contains("Code  mit Abstand", StringComparison.Ordinal) ||
            !Plain(live).Contains("Letzter Absatz.", StringComparison.Ordinal))
            throw new InvalidOperationException($"Split Markdown chunks did not preserve the final layout and text.\nStreamed: {Plain(live)}\nSaved: {Plain(saved)}");

        var blocks = live.View.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().ToArray();
        if (blocks.Length != 9 || blocks[0].FontSize <= blocks[4].FontSize ||
            blocks[4].FontSize <= blocks[1].FontSize || blocks[4].Margin.Top <= blocks[2].Margin.Top ||
            blocks[2].TextIndent >= 0 || blocks[3].Margin.Top >= blocks[2].Margin.Top ||
            blocks[5].TextIndent >= 0)
            throw new InvalidOperationException("The summary lost its heading hierarchy, paragraph spacing or list indents.");

        var fade = CreateAnswer("Tutor", compact: false);
        fade.Update("Erstes zweites drit");
        if (Plain(fade).Contains("drit", StringComparison.Ordinal))
            throw new InvalidOperationException("The stream exposed a partial word.");
        if (SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast &&
            !fade.View.Document.Blocks.OfType<System.Windows.Documents.Paragraph>()
                .SelectMany(paragraph => paragraph.Inlines.OfType<System.Windows.Documents.Run>())
                .Any(run => run.Foreground.HasAnimatedProperties))
            throw new InvalidOperationException("New words did not fade in.");

        static string Plain(ChatAnswer answer) =>
            new System.Windows.Documents.TextRange(answer.View.Document.ContentStart, answer.View.Document.ContentEnd).Text;
    }

    internal async Task VerifyWindowControls()
    {
        var surface = (FrameworkElement)Content;
        var window = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        const int caption = 2;
        const int client = 1;
        const int topResizeBorder = 12;
        if (HitTest(surface.PointToScreen(new Point(surface.ActualWidth / 2, 20))) != caption ||
            HitTest(surface.PointToScreen(new Point(surface.ActualWidth / 2, 1))) != topResizeBorder ||
            HitTest(HomeNav.PointToScreen(new Point(HomeNav.ActualWidth / 2, HomeNav.ActualHeight / 2))) != client ||
            HitTest(ResizeWindowButton.PointToScreen(new Point(18, 16))) != client)
            throw new InvalidOperationException("The integrated title bar did not expose its drag, resize and button areas.");

        var normalHeight = WindowToolbar.ActualHeight;
        await Click(ResizeWindowButton);
        if (WindowState != WindowState.Maximized)
            throw new InvalidOperationException("The maximize button did not maximize the window.");
        UpdateLayout();
        var topLeft = WindowToolbar.PointToScreen(new Point(0, 0));
        var rightEdge = WindowToolbar.PointToScreen(new Point(WindowToolbar.ActualWidth, 0));
        if (!TryGetMonitorWorkArea(window, out var workArea) ||
            Math.Abs(topLeft.X - workArea.Left) > 2 || Math.Abs(topLeft.Y - workArea.Top) > 2 ||
            Math.Abs(rightEdge.X - workArea.Right) > 2 || WindowToolbar.ActualHeight != normalHeight)
            throw new InvalidOperationException($"The maximized title bar is clipped or inset. " +
                $"Visible area starts at ({workArea.Left}, {workArea.Top}), toolbar starts at {topLeft}, height {WindowToolbar.ActualHeight}.");
        if (HitTest(WindowToolbar.PointToScreen(new Point(WindowToolbar.ActualWidth / 2, normalHeight - 2))) != caption)
            throw new InvalidOperationException("The maximized title bar cannot be dragged across its full height.");
        await Click(ResizeWindowButton);
        if (WindowState != WindowState.Normal || WindowFrame.Margin != new Thickness())
            throw new InvalidOperationException("The restore button did not restore the window.");
        await Click(MinimizeWindowButton);
        if (WindowState != WindowState.Minimized)
            throw new InvalidOperationException("The minimize button did not minimize the window.");
        SystemCommands.RestoreWindow(this);
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (WindowState != WindowState.Normal)
            throw new InvalidOperationException("The minimized window could not be restored.");

        async Task Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        int HitTest(Point screenPoint)
        {
            const uint wmNcHitTest = 0x0084;
            var packed = unchecked((int)((uint)(ushort)(int)screenPoint.X | ((uint)(ushort)(int)screenPoint.Y << 16)));
            return (int)SendMessage(window, wmNcHitTest, 0, packed);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    internal void VerifyLibraryControls()
    {
        if (page != "Home" || LibraryWidth.Width.Value != 0)
            throw new InvalidOperationException("The app did not start on the workspace overview.");
        Navigate("Lernchat");
        VerifyStatusOverlay();
        HistoryFilter.Text = "A search that matches nothing";
        if (ChatList.Children.OfType<Border>().Any(row => row.IsVisible))
            throw new InvalidOperationException("Conversation filtering failed.");
        HistoryFilter.Clear();
        LibraryBookmark.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (Library.Visibility != Visibility.Collapsed || LibraryWidth.Width.Value != 0 ||
            LibraryBookmark.Visibility != Visibility.Visible || LibraryBookmark.IsChecked != false ||
            Grid.GetColumn(LibraryBookmark) != 1 || Grid.GetRow(LibraryBookmark) != 1)
            throw new InvalidOperationException("The sidebar did not close and leave its bookmark at the left edge.");
        LibraryBookmark.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (Library.Visibility != Visibility.Visible || LibraryBookmark.Visibility != Visibility.Visible ||
            LibraryBookmark.IsChecked != true || LibraryWidth.Width.Value <= 0)
            throw new InvalidOperationException("The sidebar did not reopen with its bookmark attached.");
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

    private void VerifyStatusOverlay()
    {
        var editor = composer ?? throw new InvalidOperationException("Missing composer for layout check.");
        UpdateLayout();
        var size = PageHost.RenderSize;
        var position = editor.TranslatePoint(new Point(0, 0), this);
        Say("Anfrage wird an OpenAI gesendet …");
        UpdateLayout();
        if (!StatusText.IsVisible || StatusText.IsHitTestVisible || PageHost.RenderSize != size ||
            editor.TranslatePoint(new Point(0, 0), this) != position)
            throw new InvalidOperationException("The status overlay moved or blocked the chat.");
        Say("");
        UpdateLayout();
        if (StatusText.IsVisible || PageHost.RenderSize != size || editor.TranslatePoint(new Point(0, 0), this) != position)
            throw new InvalidOperationException("Removing the status overlay moved the chat.");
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
        if (tabs.SelectedContent is not ScrollViewer privacy || Find<CheckBox>(privacy).Count() != 1 ||
            !Find<TextBlock>(privacy).Any(label => label.Text.Contains("earlier messages", StringComparison.Ordinal)))
            throw new InvalidDataException("Privacy settings did not explain the tutor's chat history policy.");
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
        if (HistorySearch.Visibility != Visibility.Collapsed)
            throw new InvalidDataException("Chat history search should start collapsed.");
        HistorySearchToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (HistorySearch.Visibility != Visibility.Visible)
            throw new InvalidDataException("Chat history search did not open.");
        HistoryFilter.Text = "unmatched";
        if (ChatList.Children.OfType<Border>().Any(row => row.Visibility == Visibility.Visible))
            throw new InvalidDataException("Chat history search did not hide a non-matching chat.");
        HistorySearchToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        if (HistorySearch.Visibility != Visibility.Collapsed || HistoryFilter.Text.Length != 0 ||
            !ChatList.Children.OfType<Border>().Any(row => row.Visibility == Visibility.Visible))
            throw new InvalidDataException("Closing chat history search did not restore the list.");
        CaptureForReview("Lernchat", Path.Combine(root, "conversation.png"));
        BookmarkSlide.BeginAnimation(TranslateTransform.XProperty, null);
        CaptureForReview("Lernchat", Path.Combine(root, "conversation-narrow.png"), width: 820);
        libraryOpen = false;
        CaptureForReview("Lernchat", Path.Combine(root, "conversation-bookmark.png"), width: 820);
        libraryOpen = true;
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
