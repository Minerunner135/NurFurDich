using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JustForYou;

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
        var goals = Documents.ExtractGoals(imported.Material).ToArray();
        Require(imported.Material.Pages.Count == 114, "Expected 114 pages.");
        if (!goals.Any(g => g.Page == 13))
            throw new InvalidDataException("Expected original learning goals on page 13. Extracted page follows.\n" +
                imported.Material.Pages[12]);
        Require(goals.All(g => imported.Material.Pages[g.Page - 1].Contains(g.Text, StringComparison.Ordinal)),
            "An extracted goal is not in the source text.");
        Require(goals.Any(g => g.Page == 62 && g.Text.Contains("Subnetzmaske") && g.Text.Contains("und korrekt anwenden")),
            "A wrapped learning goal was split into two.");
        var store = new StudyStore(root);
        var module = new Workspace { Name = "Networking module" };
        store.Data.Workspaces.Add(module);
        store.Data.ActiveWorkspace = module.Id;
        store.CommitImport(module, [imported]);
        var sourceGoal = module.Goals.First(g => g.Page == 13);
        var references = Documents.FindSources(module, "Network subnets", sourceGoal);
        Require(references.Count != 0 && references[0].Source.Page == 13, "Goal page not found.");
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
        var reply = await gateway.Send("Assessmentsanfrage zu einem lokalen Testbeleg", 1, true, CancellationToken.None,
            text => streamed = text);
        Require(reply.Score == 2 && reply.Sources.SequenceEqual([1]), "Assessment or citation validation failed.");
        Require(streamed == "Explained well.\nKeep going.", "Streamed text was not decoded.");
        Require(gateway.Used == 0.0002m, "Actual usage did not settle the reservation.");
        var spent = gateway.Used;
        settings.Budget = spent;
        try
        {
            await gateway.Send("Check budget", 0, false, CancellationToken.None);
            throw new InvalidDataException("The budget did not stop the API call.");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("monthly budget")) { }
        Require(handler.Calls == 1, "The budget check allowed a second transport call.");

        module.Evidence.Add(new Evidence(sourceGoal.Id, "Test answer", reply.Score, reply.Feedback, DateTimeOffset.Now));
        store.Save();
        var reopened = new StudyStore(root);
        Require(reopened.Data.Workspaces.Single().Evidence.Single().GoalId == sourceGoal.Id, "Learning evidence did not survive reopen.");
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
        window.CaptureForReview("Study chat", Path.Combine(Path.GetDirectoryName(report)!, "study-chat.png"));
        window.CaptureForReview("Learning objectives", Path.Combine(Path.GetDirectoryName(report)!, "learning-objectives.png"),
            new SourceRef(imported.Material.Id, 13), bitmap);
        window.CaptureForReview("Settings", Path.Combine(Path.GetDirectoryName(report)!, "settings.png"));
        window.CaptureForReview("Review", Path.Combine(Path.GetDirectoryName(report)!, "review.png"));
        window.Width = 820;
        window.CaptureForReview("Study chat", Path.Combine(Path.GetDirectoryName(report)!, "narrow.png"), width: 820);
        window.Close();
        File.WriteAllText(report, $"PASS — {goals.Length} extracted learning goals; PDF page 13; source ranking; mocked API, citations, budget; local persistence; ZIP export, restore and delete; WPF render.");
    }

    internal static async Task VerifyStudyTools(string root)
    {
        var store = new StudyStore(Path.Combine(root, "mcp"));
        store.Data.Api.Budget = 1;
        store.Data.Api.InputPrice = 1;
        store.Data.Api.OutputPrice = 1;
        var material = new Material { Name = "Practice", Pages = ["Subnetting divides a network into smaller networks."] };
        var workspace = new Workspace { Materials = [material] };
        List<(SourceRef Source, string Name, string Excerpt)> sources = [];
        var tools = new StudyTools(workspace, null, sources);
        using var handler = new ToolEndpoint();
        using var client = new HttpClient(handler);
        var api = new OpenAi(store, client, () => "test-key");
        var answer = await api.Send("What is subnetting?", 0, false, CancellationToken.None,
            studyTools: tools, citationCount: () => sources.Count);
        Require(answer.Sources.SequenceEqual([1]) && sources.Single().Source == new SourceRef(material.Id, 1),
            "MCP lookup did not yield a valid citation.");
        Require(handler.Calls == 2 && store.Data.Charges.Count == 2, "Each request must be budgeted.");
    }

    private sealed class ToolEndpoint : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            using var data = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancel));
            var payload = data.RootElement;
            Require(!payload.GetProperty("store").GetBoolean(), "Tool requests must be stateless.");
            Require(payload.GetProperty("tools")[0].GetProperty("name").GetString() == "search_study_sources",
                "The MCP tool was not advertised.");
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
                    result.GetProperty("output").GetString()!.Contains("smaller networks"),
                    "The local search output was not returned to the model.");
                var reply = JsonSerializer.Serialize(new { text = "It divides a network.", sources = new[] { 1, 99 }, score = -1, feedback = "" });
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
            const string modelOutput = "{\"text\":\"Explained well.\\nKeep going.\",\"sources\":[1,9,1],\"score\":2,\"feedback\":\"The main idea is correct.\"}";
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
        HistoryFilter.Text = "A search that matches nothing";
        if (ChatList.Children.OfType<System.Windows.Controls.Button>().Any(b => b.IsVisible))
            throw new InvalidOperationException("Conversation filtering failed.");
        HistoryFilter.Clear();
        ToggleLibrary(this, new RoutedEventArgs());
        if (LibraryWidth.Width.Value != 0) throw new InvalidOperationException("The sidebar did not close.");
        ToggleLibrary(this, new RoutedEventArgs());
        foreach (var title in new[] { "Materials", "Review", "Progress", "Learning objectives", "Study chat" })
        {
            var button = Navigation.Children.OfType<System.Windows.Controls.Button>().Single(b =>
                System.Windows.Automation.AutomationProperties.GetName(b).EndsWith("  " + title, StringComparison.Ordinal));
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (page != title || PageHost.Content is null) throw new InvalidOperationException("Navigation: " + title);
        }
        PutInComposer("Practice question");
        if (draft != "Practice question") throw new InvalidOperationException("Chat input failed.");
        PutInComposer("");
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
