using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace NurFurDich;

public partial class MainWindow
{
    // Synthetic course material only. The handler checks the actual wire format without network access.
    private sealed class GoalEndpoint : HttpMessageHandler
    {
        internal bool Available = true, Pause, BadQuote, DropPart, WrongAssignment;
        internal bool ContextReceived, BadAllocation, NoChoice;
        internal int Calls, Images;
        internal List<string> Stages { get; } = [];
        internal List<string> SupplementLabels { get; } = [];
        internal HashSet<string> Pages { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            bool plan = request.Headers.Authorization?.Parameter == "test-plan-token";
            Check(plan || request.Headers.Authorization?.Parameter == "test-key", "Unexpected goal credential.");
            if (request.Method == HttpMethod.Get)
            {
                Check(request.RequestUri?.AbsolutePath == (plan ? "/v1/models" : "/v1/models/" + OpenAi.GoalModelId),
                    "Unexpected model access check.");
                object catalog = plan ? new { models = new object[] {
                    new { slug = "tutor", visibility = "list", display_name = "Tutor model" },
                    new { slug = OpenAi.GoalModelId, visibility = Available ? "list" : "hidden", display_name = "GPT-6.3 Astra" }
                } } : new { id = Available ? OpenAi.GoalModelId : "wrong-model" };
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(catalog)) };
            }
            Calls++;
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancel));
            var body = json.RootElement;
            var format = body.GetProperty("text").GetProperty("format");
            var name = format.GetProperty("name").GetString()!;
            var input = body.GetProperty("input");
            var content = input[input.GetArrayLength() - 1].GetProperty("content");
            if (name == "tutor_reply")
            {
                ContextReceived = content.ValueKind == JsonValueKind.Array &&
                    content[0].GetProperty("text").GetString()!.Contains("Routingtabellen lesen") &&
                    content[1].GetProperty("text").GetString()!.Contains("Zielnetz") &&
                    content[2].GetProperty("text").GetString()!.Contains("LB 2");
                using var passages = JsonDocument.Parse(content[1].GetProperty("text").GetString()!.Split('\n', 2)[1]);
                int number = passages.RootElement.EnumerateArray().First(p => p.GetProperty("excerpt")
                    .GetString()!.Contains("Zielnetz")).GetProperty("number").GetInt32();
                return Response(new { sections = new[] { new { text = "Testantwort", general = false,
                    evidence = new[] { new { source = number, quote = "Bestimme das Zielnetz." } } } } });
            }
            Check(body.GetProperty("model").GetString() == OpenAi.GoalModelId &&
                format.GetProperty("strict").GetBoolean() && !body.GetProperty("store").GetBoolean() &&
                body.GetProperty("stream").GetBoolean() && !body.TryGetProperty("tools", out _) &&
                body.TryGetProperty("max_output_tokens", out _) != plan && input.GetArrayLength() == 1 &&
                !body.GetRawText().Contains("EXCLUDED-DATA"), "Goal generation sent unexpected data or used a different model.");
            Stages.Add(name);
            if (Pause) await Task.Delay(Timeout.Infinite, cancel);
            if (name == "read_course_pages")
            {
                var parts = new List<object>();
                foreach (var piece in content.EnumerateArray())
                {
                    if (piece.GetProperty("type").GetString() == "input_image")
                    {
                        var url = piece.GetProperty("image_url").GetString()!;
                        Check(url.StartsWith("data:image/jpeg;base64,/9j/"), "The scan was not a JPEG.");
                        Images++;
                        continue;
                    }
                    using var part = JsonDocument.Parse(piece.GetProperty("text").GetString()!);
                    var data = part.RootElement;
                    var text = data.GetProperty("text").GetString()!;
                    int id = data.GetProperty("part").GetInt32();
                    string pdf = data.GetProperty("pdf").GetString()!;
                    int page = data.GetProperty("page").GetInt32();
                    Pages.Add($"{pdf}/{page}");
                    var rows = new List<object>();
                    if (data.GetProperty("imageFollows").GetBoolean()) rows.Add(new
                        { kind = "official", lb = "", label = "DNS erklären", quote = "DNS and IP addresses" });
                    else if (text.Contains("A DNS query can resolve")) rows.Add(new
                        { kind = "text", lb = "", label = "DNS erklären", quote = "A DNS query can resolve" });
                    else if (text.StartsWith("LB ") || text.StartsWith("Übung"))
                    {
                        var lines = text.Split('\n');
                        foreach (var line in lines.Skip(1))
                        {
                            var fields = line.Split('|');
                            if (fields.Length != 3) continue;
                            rows.Add(new { kind = fields[0], label = fields[1],
                                lb = lines[0] == "Übung" ? "LB 99" : lines[0],
                                quote = BadQuote ? "invented source" : fields[2] });
                        }
                    }
                    var markers = data.GetProperty("imageFollows").GetBoolean() ? Array.Empty<string>() : ["LB 99"];
                    parts.Add(new { part = id, markers, findings = rows });
                }
                if (DropPart) parts.RemoveAt(0);
                return Response(new { parts });
            }
            using var compact = JsonDocument.Parse(content[0].GetProperty("text").GetString()!);
            var items = compact.RootElement.GetProperty("items").EnumerateArray().ToList();
            if (name == "assign_assessments")
            {
                var blocks = compact.RootElement.GetProperty("blocks").EnumerateArray().ToList();
                Check(blocks.Count == 2 && blocks[0].GetProperty("code").GetString() == "LB 1" &&
                    blocks[0].GetProperty("kind").GetString() == "Praxis" &&
                    blocks[1].GetProperty("code").GetString() == "LB 2" &&
                    blocks[1].GetProperty("kind").GetString() == "Theorie" &&
                    blocks[1].GetProperty("excerpts")[0].GetString()!.Contains("Wissensfragen") &&
                    items.All(i => i.GetProperty("context").GetArrayLength() > 0),
                    "The assignment pass lost the assessment overview or original wording.");
                return Response(new { assignments = items.Select(item => new
                {
                    id = BadAllocation ? 9000 : item.GetProperty("id").GetInt32(),
                    lb = NoChoice ? "" : item.GetProperty("label").GetString() switch
                    {
                        "Tabellen erstellen" or "Abfragen testen" or "Bericht gestalten" => "LB 1",
                        _ => "LB 2"
                    }
                }) });
            }
            if (name == "match_official_goals")
            {
                var catalog = compact.RootElement.GetProperty("goals").EnumerateArray().ToList();
                return Response(new { links = items.Select(item => new
                {
                    item = item.GetProperty("id").GetInt32(),
                    goals = WrongAssignment ? new[] { 9000 } : catalog.Where(g => g.GetProperty("label").GetString() ==
                        item.GetProperty("label").GetString()).Select(g => g.GetProperty("id").GetInt32()).ToArray()
                }) });
            }
            Check(name == "complete_learning_goals", "Unknown workflow stage.");
            SupplementLabels.AddRange(items.Select(item => item.GetProperty("label").GetString()!));
            return Response(new { goals = items.Select(item => new
            {
                label = item.GetProperty("label").GetString(), lb = "LB 99", items = new[] { item.GetProperty("id").GetInt32() }
            }) });
        }

        private static HttpResponseMessage Response(object data)
        {
            var evt = JsonSerializer.Serialize(new { type = "response.completed", response = new
            {
                status = "completed", usage = new { input_tokens = 500, output_tokens = 100 },
                output = new[] { new { type = "message", content = new[] { new { type = "output_text", text = JsonSerializer.Serialize(data) } } } }
            } });
            return new(HttpStatusCode.OK) { Content = new StringContent("data: " + evt + "\n\n", Encoding.UTF8, "text/event-stream") };
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    private static (Material, byte[]) GoalDocument(string name, params string[] pages)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(name + string.Join("\n", pages));
        return (new Material { Name = name, Pages = pages.ToList(), VisualPages = [],
            Hash = Convert.ToHexString(SHA256.HashData(bytes)) }, bytes);
    }

    private async Task VerifyImageAnalysis(Workspace workspace, Material document)
    {
        if (document.Pages.Count != 14 || !document.Pages.All(p => p.Contains("A DNS query can resolve"))) return;
        using var handler = new GoalEndpoint();
        using var client = new HttpClient(handler);
        var testApi = new OpenAi(store, client, () => "test-key", _ => Task.FromResult("test-plan-token"));
        var first = document.Pages[0];
        var settings = store.Data.Api;
        store.Data.Api = new ApiSettings { UseChatGptPlan = true };
        try
        {
            // Simulate a scan on the first page. It must be supplied as an actual Windows-rendered JPEG.
            document.Pages[0] = "";
            var plan = await GoalAnalysis.Generate(store, workspace, testApi, new Progress<GoalProgress>(), CancellationToken.None);
            var objective = plan.Objectives.Single();
            Check(plan.IsValid(workspace) && objective.Evidence.Count == 14 && handler.Images == 1 &&
                objective.Evidence[0].Offset == -1 && objective.Evidence[0].Source.Page == 1 &&
                handler.Pages.Count == 14 && !handler.Stages.Contains("complete_learning_goals"),
                "The reader did not connect all 14 pages and the rendered scan.");
        }
        finally { document.Pages[0] = first; store.Data.Api = settings; }
    }

    internal static async Task VerifyGoals(string root, string captures)
    {
        Check(!LearningBlocks.In("LBs, Lernbereiche, Kapitel 3 und Modul 121").Any() &&
            LearningBlocks.In("M117_LB01_Handbuch LB 2.1 LB-A LB04b").SequenceEqual(
                new[] { "LB 1", "LB 2.1", "LB A", "LB 4B" }), "LB extraction misread plural words or document names.");
        VerifyOfflineAssessments();
        var library = new StudyStore(Path.Combine(root, "learning-goals"));
        var course = new Workspace { Name = "Netzwerktechnik", Notes = "EXCLUDED-DATA" };
        var chat = new Conversation { Title = "Netzwerke" };
        chat.Messages.Add(new ChatMessage("Du", "EXCLUDED-DATA", []));
        course.Chats.Add(chat);
        library.Data.Workspaces.Add(course);
        library.Data.Workspaces.Add(new Workspace { Name = "Another course", Materials =
            [new Material { Name = "EXCLUDED-DATA.pdf", Pages = ["EXCLUDED-DATA"] }] });
        library.Data.ActiveWorkspace = course.Id;
        library.Data.Api = new ApiSettings { Budget = 50, Model = "tutor", InputPrice = 1, OutputPrice = 1 };
        using var endpoint = new GoalEndpoint();
        using var client = new HttpClient(endpoint);
        var gateway = new OpenAi(library, client, () => "test-key", _ => Task.FromResult("test-plan-token"));
        var window = SmokeTest.TestWindow(library, gateway);
        window.Show();
        try { await window.GoalActions(course, endpoint, captures); }
        finally { window.Close(); }
    }

    private async Task GoalActions(Workspace course, GoalEndpoint endpoint, string root)
    {
        Navigate("Lernchat");
        PutInComposer("EXCLUDED-DATA draft");
        Press(Navigation, "Lernziele");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        bool HasText(string value) => FindControls<TextBlock>(PageHost).Any(t => t.Text.Contains(value));
        Check(page == "Lernziele" && composer is null && chatTimeline is null && !ChatTools.IsVisible &&
            !HistoryScroll.IsVisible && HasText("Noch nicht generiert") && !FindControls<TextBox>(PageHost).Any(),
            "The goal tab contains a chat or is missing its empty state.");
        var pages = Enumerable.Range(1, 18).Select(i => "Kursinformation " + i).ToArray();
        pages[0] = "LB 02\ntask|Routingtabellen lesen|Aufgabe 1. Bestimme das Zielnetz.";
        pages[1] = "LB 02\ntext|Routingtabellen lesen|Der nächste Hop ist ein Gateway.";
        pages[2] = "LB 10\ntask|Firewall-Regeln prüfen|Prüfe die Reihenfolge der Regeln.";
        pages[3] = "LB 1\ntext|IPv4-Subnetze berechnen|Subnetzmasken trennen die Netz- und Hostbits.";
        var first = GoalDocument("Übungen.pdf", pages);
        var last = GoalDocument("Lehrplan.pdf",
            "LB 02\nofficial|Routingtabellen lesen|Ich kann eine Routingtabelle lesen.\n" +
            "official|DNS und DHCP unterscheiden|Ich kann DNS und DHCP unterscheiden.\n" +
            "official|Netzwerkfehler eingrenzen|Ich kann Netzwerkfehler eingrenzen.",
            "LB 1\nofficial|Netzwerkgeräte unterscheiden|Ich kann Router und Switches unterscheiden.\n" +
            "official|IPv4-Subnetze berechnen|Ich kann IPv4-Subnetze berechnen.\n" +
            "official|Private Adressbereiche erkennen|Ich erkenne private IP-Adressbereiche.");
        store.CommitImport(course, [first, last]);
        CaptureForReview("Lernziele", Path.Combine(root, "goals-empty.png"), width: 1160, height: 760);
        CheckDialog(root, () => Press(PageHost, "Lernziele generieren"), "Lernziele generieren", "Abbrechen",
            capture: "goals-confirm.png");
        Check(endpoint.Calls == 0 && course.LearningPlan is null, "The cancelled confirmation sent course material.");
        CheckDialog(root, () => Press(PageHost, "Lernziele generieren"), "Lernziele generieren", "Jetzt generieren");
        await WaitFor(() => !Busy, "The goal generation never stopped.");
        await Task.Delay(230);
        var plan = course.LearningPlan ?? throw new Exception("Missing plan. " +
            string.Join(" ", FindControls<TextBlock>(PageHost).Select(t => t.Text)));
        Check(endpoint.Pages.Count == 20 && endpoint.Stages.SequenceEqual(
            new[] { "read_course_pages", "read_course_pages", "match_official_goals", "complete_learning_goals" }) &&
            endpoint.SupplementLabels.SequenceEqual(new[] { "Firewall-Regeln prüfen" }),
            "The workflow missed pages, invented existing objectives or inferred before finishing the scan.");
        Check(plan.Current(course) && plan.Objectives.Count == 7 && plan.Objectives.Count(g => g.IsOfficial) == 6 &&
            plan.Groups().Select(g => g.Key).SequenceEqual(new[] { "LB 1", "LB 2", "LB 10" }),
            "Learning blocks, official goals or supplementary goals were lost.");
        var routing = plan.Objectives.Single(g => g.Label == "Routingtabellen lesen");
        Check(routing.Evidence.Count == 3 && routing.Evidence[0].Quote == "Ich kann eine Routingtabelle lesen." &&
            routing.Evidence[0].Source.MaterialId == last.Item1.Id && routing.Evidence.Any(link =>
                link.Source == new SourceRef(first.Item1.Id, 1) && link.Kind == "task"), "Incorrect cross-document links.");
        Check(api.Used == .032m && store.Data.Api.Model == "tutor" && course.Chats.Single().Messages.Count == 1,
            "The Astra ledger, conversation or tutor settings are incorrect.");
        Check(!HasText("Zielnetz") && !HasText(".pdf") && !HasText("Ich kann") && HasText("Routingtabellen lesen"),
            "Background material leaked into the goal list.");
        CaptureWindow(this, Path.Combine(root, "goals.png"));
        Press(PageHost, "LB 2");
        Check(Session(course).CollapsedBlocks.Contains("LB 2"), "A section could not be collapsed.");
        Press(BlockNavigation, "Zu LB 2");
        Check(!Session(course).CollapsedBlocks.Contains("LB 2"), "A section link did not expand its destination.");
        CaptureForReview("Lernziele", Path.Combine(root, "goals-narrow.png"), width: 790, height: 575);
        Navigate("Lernchat");
        Check(composer?.Text == "EXCLUDED-DATA draft", "The goals tab lost the chat draft.");
        Check(GoalContext.ForQuestion(course, "Erkläre mir LB2 Lernziel 1")?.Contains("Zielnetz") == true &&
            GoalContext.ForQuestion(course, "Erkläre mir LB1 Lernziel 1")?.Contains("Zielnetz") == false &&
            GoalContext.ForQuestion(course, "Anderes Thema") is null, "Linked learning context was mixed across topics.");
        const string question = "Erkläre mir LB 2 Lernziel 1";
        PutInComposer(question);
        await Send(composer!);
        Check(!endpoint.ContextReceived && chat?.Messages.Count == 1 && composer?.Text == question,
            "Disabled sharing did not block the request and preserve its draft.");
        store.Data.Api.ShareSources = true;
        PutInComposer(question);
        await Send(composer!);
        Check(endpoint.ContextReceived && chat?.Messages.Count == 3 && chat.Messages[^1].Text == "Testantwort" && chat.Messages[^2].Text == question &&
            chat.Messages[^1].Sources.Count == 0 && !chat.Messages.Any(m => m.Text.Contains("Zielnetz")),
            "The linked task was missing from tutor context or leaked into the conversation.");
        store.Data.Api.ShareSources = false;

        var reopened = new StudyStore(Path.GetDirectoryName(store.StatePath)!);
        var loaded = reopened.Data.Workspaces.Single(w => w.Id == course.Id);
        Check(loaded.LearningPlan?.Objectives.Count == 7 && GoalContext.ForQuestion(loaded, "LB 2")!.Contains("Zielnetz"),
            "The plan did not survive a restart.");
        var damagedGoal = loaded.LearningPlan!.Objectives.First();
        var realLink = damagedGoal.Evidence[0];
        damagedGoal.Evidence[0] = realLink with { Quote = "Wrong quote" };
        Check(!loaded.LearningPlan.IsValid(loaded), "Changed goal text was not checked against its source.");
        damagedGoal.Evidence[0] = realLink;
        var archive = Path.Combine(root, "goals.zip");
        reopened.Export(loaded, archive);
        // Keep the running window's library untouched while testing a restore on another device.
        var destination = new StudyStore(Path.Combine(root, "goal-restore"));
        var copy = destination.Restore(archive);
        Check(copy.LearningPlan?.IsValid(copy) == true && copy.LearningPlan.Current(copy) &&
            !copy.LearningPlan.Documents.Intersect(plan.Documents).Any() &&
            GoalContext.ForQuestion(copy, "LB 2")!.Contains("Zielnetz"), "The backup did not remap goal references.");
        destination.RemoveMaterial(copy, copy.Materials.Last());
        Check(copy.LearningPlan?.NeedsUpdate == true && copy.LearningPlan.Objectives.Count == 1 &&
            copy.LearningPlan.IsValid(copy) && loaded.LearningPlan?.Objectives.Count == 7,
            "Removing the official list left stale links or changed the original course.");

        Navigate("Lernziele");
        var baseline = api.Used;
        int before = endpoint.Calls;
        var budget = store.Data.Api.Budget;
        store.Data.Api.Budget = baseline + .01m;
        await GenerateGoals(course);
        Check(HasText("Monatsbudget") && endpoint.Calls == before && api.Used == baseline &&
            course.LearningPlan == plan, "A low budget allowed a billable request.");
        store.Data.Api.Budget = budget;
        endpoint.Available = false;
        await GenerateGoals(course);
        Check(HasText("nicht verfügbar") && endpoint.Calls == before && course.LearningPlan == plan,
            "An unexpected API model ID was accepted.");
        store.Data.Api.UseChatGptPlan = true;
        await GenerateGoals(course);
        Check(HasText("nicht verfügbar") && endpoint.Calls == before && course.LearningPlan == plan,
            "A missing Astra model used a fallback or replaced saved results.");
        endpoint.Available = true;
        endpoint.Pause = true;
        var paused = GenerateGoals(course);
        await WaitFor(() => endpoint.Calls > before, "The cancellation check did not start.");
        await Task.Delay(240);
        CaptureWindow(this, Path.Combine(root, "goals-progress.png"));
        FindControls<Button>(PageHost).Single(b => Equals(b.Content, "Abbrechen")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await paused;
        endpoint.Pause = false;
        Check(course.LearningPlan == plan && !Busy, "Cancellation replaced the existing goal list.");
        endpoint.BadQuote = true;
        await GenerateGoals(course);
        Check(course.LearningPlan == plan && HasText("nicht bestätigt"), "A fabricated official objective was accepted.");
        endpoint.BadQuote = false;
        endpoint.DropPart = true;
        await GenerateGoals(course);
        Check(course.LearningPlan == plan && HasText("Nicht alle PDF-Seiten"), "An incomplete page set replaced the plan.");
        endpoint.DropPart = false;
        endpoint.WrongAssignment = true;
        await GenerateGoals(course);
        Check(course.LearningPlan == plan && HasText("unvollständig"), "An unknown goal ID replaced the plan.");
        endpoint.WrongAssignment = false;
        using (File.OpenRead(store.StatePath))
        {
            await GenerateGoals(course);
            Check(course.LearningPlan == plan, "An unsuccessful save replaced the old list.");
        }

        var dense = new string('x', 15_999) + "\U0001F4D6" + new string('y', 63_999);
        var sections = new List<GoalPart>();
        var longPage = new Workspace { Materials = [GoalDocument("Long.pdf", dense).Item1] };
        await foreach (var parts in GoalPages.Batches(store, longPage, CancellationToken.None))
            sections.AddRange(parts);
        Check(sections.Count > 1 && string.Concat(sections.Select(part => part.Text)) == dense &&
            sections.All(part => !char.IsHighSurrogate(part.Text[^1])), "Splitting a long page lost Unicode text.");

        var simple = new Workspace { Name = "Datenbanken" };
        store.Data.Workspaces.Add(simple);
        store.CommitImport(simple, [GoalDocument("Grundlagen.pdf",
            "Übung\ntext|Primärschlüssel erkennen|Bestimme den Primärschlüssel.\n" +
            "task|Tabellen verknüpfen|Verbinde die Tabellen mit einem Join.")]);
        SelectWorkspace(simple);
        Navigate("Lernziele");
        Check(HasText("Noch nicht generiert"), "Workspace isolation failed.");
        endpoint.Stages.Clear();
        await GenerateGoals(simple);
        Check(simple.LearningPlan?.Groups().Single().Key == "" && simple.LearningPlan.Objectives.Count == 2 &&
            simple.LearningPlan.Objectives.All(goal => !goal.IsOfficial) && HasText("Alle Lernziele") &&
            !BlockScroll.IsVisible && api.Used == baseline && endpoint.Stages.SequenceEqual(
                new[] { "read_course_pages", "complete_learning_goals" }),
            "A course without LBs or official objectives did not use one shared category.");
        CaptureForReview("Lernziele", Path.Combine(root, "goals-single.png"), width: 920);
        store.CommitImport(simple, [GoalDocument("Prüfung.pdf",
            "Übung\nofficial|Primärschlüssel erkennen|Den Primärschlüssel erkennen.\n" +
            "official|Tabellen verknüpfen|Die Tabellen verknüpfen.")]);
        Render();
        Check(HasText("geändert") && GoalContext.ForQuestion(simple, "Lernziele") is null,
            "New materials did not invalidate stale goal context.");
        endpoint.Stages.Clear();
        endpoint.Pages.Clear();
        await GenerateGoals(simple, simple.Materials[1]);
        Check(endpoint.Pages.SetEquals(["Prüfung.pdf/1"]), "An incremental update read the original PDF again.");
        Check(simple.LearningPlan!.Current(simple) && simple.LearningPlan.Objectives.All(goal => goal.IsOfficial) &&
            !endpoint.Stages.Contains("complete_learning_goals"), "A complete official list triggered inferred goals.");
        Navigate("Materials");
        CheckDialog(root, () => RenameMaterial(simple, simple.Materials[1]), "Rename PDF", "Save", "LB 04 Übersicht");
        Check(!simple.LearningPlan.Current(simple), "Renaming a PDF to another LB did not invalidate stale context.");
        Navigate("Lernziele");
        await GenerateGoals(simple);
        Check(simple.LearningPlan.Current(simple) && simple.LearningPlan.Groups().Single().Key == "LB 4",
            "An LB named only in the PDF filename was ignored.");
        await VerifyAssessmentOverview(endpoint, root);
    }

    private static void VerifyOfflineAssessments()
    {
        var schedule = new Workspace { Materials = [GoalDocument("Plan.pdf",
            "LB1 findet in Kalenderwoche 8 statt.\nLB2 ist praktisch. Die LB2 wird in der\nKalenderwoche 14 durchgeführt.\nLB3 findet in Kalenderwoche 19 statt.").Item1] };
        var info = GoalContext.ForQuestion(schedule, "Wann findet die LB 2 statt?");
        Check(info != null && info.Contains("Kalenderwoche 14") && !info.Contains("Kalenderwoche 8") &&
            !info.Contains("Kalenderwoche 19"), "The assessment schedule was missing or mixed across LBs.");
        const string table = "LB 3  Diagramme erstellen\nDiagramme erklären  LB 7";
        var extracted = GoalDocument("Tabelle.pdf", table).Item1;
        var rows = new Workspace { Materials = [extracted], LearningPlan = new([extracted.Id],
            new[] { "Diagramme erstellen", "Diagramme erklären" }.Select(label => new LearningGoal("", label,
                [new(new(extracted.Id, 1), "official", label, table.IndexOf(label, StringComparison.Ordinal))])).ToList()) };
        AssessmentMap.Upgrade(rows);
        Check(rows.LearningPlan.IsValid(rows) && rows.LearningPlan.Objectives.Select(g => g.Lb)
            .SequenceEqual(new[] { "LB 3", "LB 7" }) && rows.LearningPlan.Objectives.All(g => g.Origin == LbOrigin.Document),
            "Assessment tags printed on individual rows were ignored.");

        var doc = GoalDocument("Kurs.pdf", "Theorie (LB 3)\nPraxis (LB 7)", "Daten erläutern",
            "Daten erfassen und dokumentieren", "Datensatz", "LB 3\nText erstellen").Item1;
        var course = new Workspace { Materials = [doc] };
        LearningGoal FromPage(int page)
        {
            var text = doc.Pages[page - 1];
            int start = text.LastIndexOf('\n') + 1;
            return new("", text[start..], [new(new(doc.Id, page), "official", text[start..], start)]);
        }
        var original = new LearningPlan([doc.Id], [FromPage(2), FromPage(3), FromPage(4), FromPage(5)]);
        course.LearningPlan = original with { NeedsUpdate = true };
        AssessmentMap.Upgrade(course);
        Check(course.LearningPlan.Blocks is null, "A stale plan used changed PDFs for classification.");
        course.LearningPlan = original;
        AssessmentMap.Upgrade(course);
        var upgraded = course.LearningPlan!;
        Check(upgraded.IsValid(course) && upgraded.Objectives.Select(goal => goal.Lb)
            .SequenceEqual(new[] { "LB 3", "LB 7", "", "LB 3" }) &&
            upgraded.Objectives[3].Origin == LbOrigin.Document &&
            upgraded.Groups().Select(g => g.Key).SequenceEqual(new[] { "LB 3", "LB 7", "" }),
            "Local grouping guessed an ambiguous objective or overrode a printed LB.");
        AssessmentMap.Upgrade(course);
        Check(ReferenceEquals(upgraded, course.LearningPlan), "An upgraded list was classified twice.");
        Check(!(upgraded with { Blocks = [new("LB 999", "")] }).IsValid(course),
            "The saved assessment list accepted dangling LB references.");
    }

    private async Task VerifyAssessmentOverview(GoalEndpoint endpoint, string root)
    {
        var course = new Workspace { Name = "Datenanalyse", Notes = "EXCLUDED-DATA" };
        store.Data.Workspaces.Add(course);
        var pages = Enumerable.Range(1, 18).Select(i => "Kapitel " + i).ToArray();
        pages[0] = "Übung\nofficial|Tabellen erklären|Ich kann die Funktion von Tabellen erklären.\n" +
            "official|Tabellen erstellen|Ich kann eigene Tabellen erstellen.\n" +
            "official|Datentypen nennen|Ich kann unterschiedliche Datentypen nennen.";
        pages[6] = "Übung\ntask|Tabellen erstellen|Erstelle eine Tabelle mit drei Spalten.\n" +
            "text|Tabellen erklären|Grundlagen zum Tabellenaufbau.";
        pages[10] = "Übung\nofficial|Abfragen testen|Ich kann eine Abfrage testen.\n" +
            "official|Schlüssel unterscheiden|Ich kann Schlüssel unterscheiden.\n" +
            "task|Bericht gestalten|Gestalte einen Bericht.";
        pages[17] = "Hinweis auf LBV-200-1 und Modul 200.";
        var handout = GoalDocument("Unterlagen.pdf", pages);
        var overview = GoalDocument("Prüfungsübersicht.pdf",
            "LB 02 – theoretische Wissensfragen\nLB1 – praktische Aufgaben\nLB1 dauert eine Stunde.");
        store.CommitImport(course, [handout, overview]);
        SelectWorkspace(course);
        Navigate("Lernziele");
        endpoint.Stages.Clear();
        await GenerateGoals(course);
        await Task.Delay(220);
        var plan = course.LearningPlan ?? throw new Exception("No plan for the separate overview.");
        Check(plan.IsValid(course) && plan.Blocks?.Count == 2 && plan.Objectives.Count == 6 &&
            plan.Objectives.Count(goal => goal.IsOfficial) == 5 &&
            plan.Objectives.All(goal => goal.Origin == LbOrigin.Suggested) &&
            plan.Groups().Select(group => (group.Key, group.Count())).SequenceEqual(new[] { ("LB 1", 3), ("LB 2", 3) }) &&
            endpoint.Stages.SequenceEqual(new[] { "read_course_pages", "read_course_pages", "match_official_goals",
                "complete_learning_goals", "assign_assessments" }),
            "A separate assessment schedule did not group all official and additional objectives.");
        Check(BlockScroll.IsVisible && GoalContext.ForQuestion(course, "LB 1 Lernziel 1") is { } context &&
            context.Contains("drei Spalten") && context.Contains("suggested LB") && context.Contains("LB 1 · Praxis") &&
            !GoalContext.ForQuestion(course, "LB 2")!.Contains("drei Spalten"),
            "The tutor mixed proposed assessments or lost the supporting task.");
        CaptureForReview("Lernziele", Path.Combine(root, "goals-overview.png"), width: 1160, height: 760);
        CaptureForReview("Lernziele", Path.Combine(root, "goals-overview-small.png"), width: 790, height: 575);

        // Simulate an installation that has already paid for a complete but ungrouped result.
        var ungrouped = plan with { Blocks = null, Objectives = plan.Objectives.Select(g =>
            g with { Lb = "", Origin = LbOrigin.Document }).ToList() };
        store.SaveLearningPlan(course, ungrouped);
        int before = endpoint.Calls;
        var path = Path.GetDirectoryName(store.StatePath)!;
        var reopened = new StudyStore(path).Data.Workspaces.Single(w => w.Id == course.Id);
        var restored = reopened.LearningPlan!;
        Check(endpoint.Calls == before && restored.IsValid(reopened) &&
            restored.Objectives.Zip(plan.Objectives).All(pair => pair.First.Label == pair.Second.Label &&
                pair.First.Lb == pair.Second.Lb && pair.First.Origin == LbOrigin.Suggested &&
                pair.First.Evidence.SequenceEqual(pair.Second.Evidence)),
            "The offline upgrade lost objectives, links or assessment formats.");
        course.LearningPlan = restored;
        Render();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var more = FindControls<Button>(PageHost).Single(b =>
            AutomationProperties.GetName(b) == "Lernzieloptionen für Tabellen erstellen");
        more.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var menu = more.ContextMenu!;
        Check(menu.IsOpen && menu.Items.OfType<MenuItem>().Select(m => m.Header).SequenceEqual(new[] { "Zu LB 2 · Theorie", "Üben", "Bearbeiten" }), "The assessment correction menu did not open.");
        var move = (MenuItem)menu.Items[0];
        Check(Equals(move.Header, "Zu LB 2 · Theorie"), "The menu did not offer the other assessment.");
        menu.IsOpen = false;
        move.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        static bool Corrected(LearningPlan current) => current.Objectives.Single(g => g.Label == "Tabellen erstellen")
            is { Lb: "LB 2", Origin: LbOrigin.Manual, Evidence.Count: 2 };
        Check(Corrected(course.LearningPlan) && Corrected(new StudyStore(path).Data.Workspaces
            .Single(w => w.Id == course.Id).LearningPlan!) && endpoint.Calls == before &&
            GoalContext.ForQuestion(course, "LB 2")!.Contains("drei Spalten") &&
            !GoalContext.ForQuestion(course, "LB 1")!.Contains("drei Spalten"), "A correction was not saved locally.");

        var previous = course.LearningPlan;
        endpoint.BadAllocation = true;
        await GenerateGoals(course);
        Check(ReferenceEquals(course.LearningPlan, previous), "A fabricated allocation ID replaced a saved plan.");
        endpoint.BadAllocation = false;
        endpoint.NoChoice = true;
        await GenerateGoals(course);
        endpoint.NoChoice = false;
        Check(!ReferenceEquals(previous, course.LearningPlan) && Corrected(course.LearningPlan) &&
            course.LearningPlan.Objectives.All(g => g.Lb != ""), "A refresh lost a correction or failed to use format cues.");
        var backup = Path.Combine(root, "goals-moved.zip");
        store.Export(course, backup);
        var copy = store.Restore(backup);
        Check(Corrected(copy.LearningPlan!) && copy.LearningPlan!.IsValid(copy) &&
            copy.LearningPlan.Blocks!.SequenceEqual(plan.Blocks!), "Backup restoration lost a manual correction.");

        // A schedule split across pages must not turn the last assessment into
        // the implicit heading of all later objectives in the same document.
        var spread = new Workspace { Name = "Kursunterlagen" };
        store.Data.Workspaces.Add(spread);
        store.CommitImport(spread, [GoalDocument("Kurs.pdf",
            "LB 2 – theoretische Wissensfragen", "LB 1 – praktische Aufgaben", pages[0], pages[6], pages[10])]);
        SelectWorkspace(spread);
        Navigate("Lernziele");
        endpoint.Stages.Clear();
        await GenerateGoals(spread);
        Check(spread.LearningPlan?.Objectives.Select(g => g.Lb).SequenceEqual(plan.Objectives.Select(g => g.Lb)) == true &&
            endpoint.Stages.Last() == "assign_assessments", "One assessment incorrectly captured an entire handout.");
    }
}
