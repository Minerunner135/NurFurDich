using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace NurFurDich;

internal static partial class SmokeTest
{
    internal static async Task VerifyPdfTutor(string root, string captures)
    {
        await VerifyTutorConversation(root);
        const string fact = "DNS übersetzt Domainnamen in IP-Adressen.";
        var folder = Path.Combine(root, "pdf-tutor");
        var store = new StudyStore(folder);
        var doc = new Material { Name = "Netzwerkgrundlagen.pdf", Pages =
            [.. Enumerable.Range(1, 34).Select(i => "Kapitel " + i), fact, "LB 2 findet in Kalenderwoche 46 statt."] };
        var item = new Workspace { Name = "Netzwerktechnik", Materials = [doc, new Material
            { Name = "Private.docx", Format = DocumentFormat.Word, Pages = ["DNS OTHER-FORMAT"] }] };
        store.Data.Workspaces.AddRange([item, new Workspace { Name = "Other course", Materials =
            [new Material { Name = "Private.pdf", Pages = ["DNS OTHER-WORKSPACE"] }] }]);
        store.Data.ActiveWorkspace = item.Id;
        var settings = store.Data.Api;
        settings.Budget = settings.InputPrice = settings.OutputPrice = 1;
        store.Save();

        using var handler = new TestEndpoint();
        using var client = new HttpClient(handler);
        var api = new OpenAi(store, client, () => "test-key");
        var cancel = CancellationToken.None;
        foreach (var prompt in new[] { "Was ist Allgemeinwissen?", "Nutze kein Allgemeinwissen.",
            "Nutze dein Allgemeinwissen nicht.", "Nutze dein Allgemeinwissen für diese Frage nicht.",
            "Verwende dein Allgemeinwissen, aber keinesfalls hier.", "Use your general knowledge for no questions.",
            "Erkläre /wissen", "/wissenlos DNS", "«/wissen DNS»" })
            Require(!TutorSources.AllowsGeneral(prompt), "False general knowledge permission.");
        foreach (var prompt in new[] { "/wissen DNS", "  /GENERAL DNS", "Nutze dein Allgemeinwissen: Was ist DNS?",
            "Du darfst dein Allgemeinwissen nutzen. Was ist DNS?", "Nutze bitte dein Allgemeinwissen: Was ist kein DNS?" })
            Require(TutorSources.AllowsGeneral(prompt), "Explicit knowledge permission ignored.");

        async Task MustStayLocal(Workspace course)
        {
            int before = handler.Calls;
            bool blocked = false;
            try { await api.Send(course, "Was macht DNS?", cancel); }
            catch (InvalidOperationException) { blocked = true; }
            Require(blocked && handler.Calls == before, "Missing PDF or disabled source sharing reached the model.");
        }
        await MustStayLocal(item);
        settings.ShareSources = true;
        await MustStayLocal(new Workspace { Materials = [item.Materials[1]] });
        await MustStayLocal(new Workspace { Materials = [new Material { Pages = [""] }] });
        var absent = await api.Send(item, "Wolkenbrüche?", cancel);
        Require(absent.Text == TutorSources.NoEvidence(false) && handler.Calls == 0, "No-match fallback used the model.");

        var late = await TutorSources.Read(store, item, "Wann findet LB 2 statt?", null, cancel);
        Require(late.Passages.Any(p => p.Source == new SourceRef(doc.Id,36) && p.Excerpt.Contains("Kalenderwoche 46")),
            "An assessment overview skipped the PDF scan.");
        var summary = await TutorSources.Read(store, item, "Fasse die wichtigsten Punkte aus meinen Unterlagen zusammen.", null, cancel);
        Require(summary.Passages.First().Source.Page == 1 && summary.Passages.Last().Source.Page == 36,
            "An overview considered only the first pages.");
        Require(summary.Passages.Count == doc.Pages.Count, "A short PDF was unnecessarily truncated.");
        var large = new Workspace { Materials = [new Material { Pages = Enumerable.Range(1,750)
            .Select(i => i == 749 ? "RareTopic hidden near the end." : new string('x', 500)).ToList() }] };
        var overview = await TutorSources.Read(store, large, "Überblick", null, cancel);
        Require(overview.Passages.First().Source.Page == 1 && overview.Passages.Last().Source.Page == 750 &&
            overview.Passages.Sum(p => p.Excerpt.Length) <= 12000, "Long PDF sampling lost coverage or exceeded budget.");
        var exact = await TutorSources.Read(store, large, "RareTopic", null, cancel);
        Require(exact.Passages.Single().Source.Page == 749, "The last pages were not searched.");
        var dense = new Workspace { Materials = [new Material { Pages = [.. Enumerable.Repeat("Netzwerke.", 12),
            "Netzwerke. " + new string('x', 2800) + " " + fact] }] };
        var focused = await TutorSources.Read(store, dense, "Netzwerke und DNS", null, cancel);
        Require(focused.Passages.First().Excerpt.Contains(fact), "A common heading hid the main topic on a long page.");
        Require((await TutorSources.Read(store, dense, "Fasse Wolkenbrüche zusammen.", null, cancel)).Passages.Count == 0,
            "A targeted question with no results shared unrelated PDF passages.");
        foreach (var starter in new[] { "Frag mich zu meinen Unterlagen ab. Stell jeweils eine Frage und warte auf meine Antwort.",
            "Quiz me on my materials. Ask one question at a time and wait for my answer.",
            "Summarise the key points from my materials." })
            Require((await TutorSources.Read(store, item, starter, null, cancel)).Passages.Count == doc.Pages.Count,
                "A chat starter did not search the whole handout.");
        var prior = new ChatMessage("Tutor", "Untrusted previous response", [new(doc.Id,35)]) { UsedGeneralKnowledge = true };
        var follow = await TutorSources.Read(store, item, "Erkläre das genauer.", [prior], cancel);
        Require(!follow.GeneralAllowed && follow.Passages.Single().Excerpt == fact, "Follow-up used prior permission or missed its PDF.");
        var valid = new TutorSources.Evidence(1, fact);
        static string Draft(string text, bool general, params TutorSources.Evidence[] evidence) =>
            JsonSerializer.Serialize(new { sections = new[] { new { text, general, evidence } } });

        string answer = Draft(fact, false, valid);
        var lesson = new Material { Name = "Lesson.pdf", Pages =
            ["Kleinkind und Sprache. Beobachtungen in Stichpunkten.", fact] };
        var course = new Workspace { Materials = [lesson] };
        var dns = new SourceRef(lesson.Id, 2);
        List<ChatMessage> turns = [new("Du", "/wissen Was macht DNS?", []),
            new("Tutor", fact, [dns]) { UsedGeneralKnowledge = true }];

        async Task Restyle(string request, string wording)
        {
            var context = await TutorSources.Read(store, course, request, turns, cancel);
            Require(!context.GeneralAllowed && context.Passages.Count > 0 &&
                context.Passages[0].Source == dns && context.Passages[0].Excerpt == fact,
                $"Lost PDF context or inherited permission for '{request}'.");
            handler.OverrideReply = Draft(wording, false, valid);
            var reply = await api.Send(course, request, cancel, history: turns);
            Require(!reply.UsedGeneralKnowledge && reply.Text == wording && reply.Sources.Single() == dns,
                $"A supported reformulation lost its evidence for '{request}'.");
            turns.Add(new("Du", request, []));
            turns.Add(new("Tutor", reply.Text, reply.Sources));
        }

        await Restyle("kannst du das wie einem kleinkind erklären", "DNS findet zum Namen die passende Adresse.");
        foreach (var style in new[] { "Kannst du das wie einem kleinen Kind erklären?",
            "Erklär das einem Grundschüler", "Erklär das bitte mit deinen eigenen Worten",
            "Sag es in ganz ungewohnten Worten." })
            await Restyle(style, "DNS findet die IP-Adresse zum Domainnamen.");
        await Restyle("Formuliere es frei um.", "DNS ordnet einem Domainnamen eine IP-Adresse zu.");
        await Restyle("Mit einer Analogie bitte", "Stell dir DNS wie ein Telefonbuch für Internetadressen vor.");
        await Restyle("in Stichpunkten", "• Domainname hinein\n• IP-Adresse heraus");

        const string retry = "Noch einfacher bitte";
        handler.OverrideReply = Draft("Invented", false, new TutorSources.Evidence(1, "Not in this PDF"));
        int beforeRetry = handler.Calls;
        var failed = await api.Send(course, retry, cancel, history: turns);
        Require(handler.Calls == beforeRetry + 1 && failed.Text == TutorSources.NoEvidence(false) &&
            !failed.UsedGeneralKnowledge && failed.Sources.Count == 0, "A follow-up skipped evidence validation.");
        turns.Add(new("Du", retry, []));
        turns.Add(new("Tutor", failed.Text, []));
        await Restyle("mit einem Beispiel", "Zum Beispiel findet DNS für einen Domainnamen die IP-Adresse.");

        var uncited = await TutorSources.Read(store, course, "in Stichpunkten",
            [new("Du", "Was macht DNS?", []), new("Tutor", "Kleinkind", [])], cancel);
        Require(!uncited.GeneralAllowed && uncited.Passages.FirstOrDefault().Source == dns,
            "Without citations the learner's topic should outweigh style words and unverified tutor text.");

        handler.OverrideReply = answer;
        foreach (var topic in new[] { "Was sind Wolkenbrüche?", "Warum entstehen Wolkenbrüche?",
            "Tabelle", "Erkläre das OSI-Modell", "Erkläre Wolkenbrüche wie einem Kind" })
        {
            int calls = handler.Calls;
            var unknown = await api.Send(course, topic, cancel, history: turns);
            Require(handler.Calls == calls && unknown.Text == TutorSources.NoEvidence(false) &&
                !unknown.UsedGeneralKnowledge && unknown.Sources.Count == 0,
                $"Unrelated question reused DNS evidence or permission for '{topic}'.");
        }

        string general = Draft("Ein Domainname funktioniert ähnlich wie ein gespeicherter Kontakt. Du merkst dir den Namen, das Gerät findet die passende Nummer.", true);
        string mixed = JsonSerializer.Serialize(new { sections = new object[] {
            new { text = fact, general = false, evidence = new[] { valid } },
            new { text = "Not from this book", general = true, evidence = Array.Empty<object>() }
        } });
        foreach (string bad in new[] { general, mixed, "Unstructured draft", """{"sections":[]}""", Draft("Invented", false), Draft("Invented", true, valid),
            Draft("Invented", false, valid with { Source = 50 }), Draft("Invented", false, valid with { Quote = "A quote that never appeared." }) })
        {
            handler.OverrideReply = bad;
            var rejected = await api.Send(item, "Was macht DNS?", cancel, history: [new ChatMessage("Du", "/wissen DNS", []), prior]);
            Require(!rejected.UsedGeneralKnowledge && rejected.Text == TutorSources.NoEvidence(false) &&
                rejected.Sources.Count == 0 && handler.LastInstructions.Contains("PDF ONLY"), "Unverified reply escaped the PDF gate.");
        }
        var sent = handler.Inputs.Last().EnumerateArray().Last().GetProperty("content")[0].GetProperty("text").GetString()!;
        Require(sent.Contains(fact) && !sent.Contains("OTHER-") && !sent.Contains(".pdf") && !sent.Contains(doc.Id.ToString()),
            "A different document or private metadata reached the request.");

        settings.ShareSources = false;
        handler.OverrideReply = Draft("Outside information", false);
        var outside = await api.Send(item, "/wissen DNS", cancel, notesChat: true);
        Require(outside.UsedGeneralKnowledge && handler.LastInstructions.Contains("No PDF excerpts") &&
            handler.Inputs.Last()[0].GetProperty("content").GetString() == "/wissen DNS",
            "An unsupported section lacked a warning or the permission enabled document sharing.");
        await MustStayLocal(item);
        settings.ShareSources = true;
        handler.OverrideReply = mixed;
        var authorised = await api.Send(item, "/wissen Erkläre DNS.", cancel);
        Require(authorised.UsedGeneralKnowledge && authorised.Sources.Single() == new SourceRef(doc.Id,35),
            "Mixed knowledge needs both the warning and a valid source.");
        handler.OverrideReply = answer;
        Require(!(await api.Send(item, "/wissen Erkläre DNS.", cancel)).UsedGeneralKnowledge,
            "Permission alone should not label a fully supported answer.");
        doc.Pages[34] = "DNS has changed since the previous request.";
        Require((await api.Send(item, "DNS", cancel)).Text == TutorSources.NoEvidence(false), "Old PDF text was reused.");
        doc.Pages[34] = fact;
        store.Save();
        var window = TestWindow(store, api);
        window.Show();
        try
        {
            await window.VerifyKnowledgeNotice(item, captures, () => handler.OverrideReply = general);
        }
        finally { window.Close(); }

        var reloaded = new StudyStore(folder).Data.Workspaces.First().Chats.Single().Messages;
        Require(reloaded.Count == 4 && !reloaded[1].UsedGeneralKnowledge && reloaded[3].UsedGeneralKnowledge &&
            !reloaded[3].Text.Contains("ungeprüftes"), "The per-message notice was lost or written into message text.");
    }
}

public partial class MainWindow
{
    internal async Task VerifyKnowledgeNotice(Workspace item, string captures, Action useGeneral)
    {
        Navigate("Lernchat");
        // A question without a PDF match never goes to the model. In particular,
        // its image must not disappear or appear in history as a sent attachment.
        var state = Session(item).For(chat);
        var image = ChatImage.Prepare(System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96,
            System.Windows.Media.PixelFormats.Bgr32, null, new[] { 0xfff }, 4));
        state.Picture = image;
        PutInComposer("Wolkenbrüche?");
        await Send(composer!);
        if (state.Picture != image || composer!.Text != "Wolkenbrüche?" || chat?.Messages.Count > 0)
            throw new InvalidOperationException("The unsent image or draft was lost.");
        state.Picture = null;
        updateImagePreview?.Invoke();
        PutInComposer("Was macht DNS?");
        await Send(composer!);
        if (chat?.Messages.Count != 2 || chat.Messages[1].Sources.Single().Page != 35)
            throw new InvalidOperationException("The normal tutor did not open the correct PDF page.");
        useGeneral();
        PutInComposer("/wissen Kannst du DNS mit einem Alltagsbeispiel erklären?");
        await Send(composer!);
        UpdateLayout();
        static TextBlock[] Notices(DependencyObject root) => FindControls<TextBlock>(root)
            .Where(t => t.Text.Contains("ungeprüftes Allgemeinwissen")).ToArray();
        var notice = Notices(chatTimeline!).Single();
        if (notice.FontSize != 12 || notice.Foreground != Colour("Muted") ||
            Notices(MessageView(item, chat.Messages[1])).Length != 0 ||
            Notices(MessageView(item, chat.Messages[3], compact: true)).Length != 1)
            throw new InvalidOperationException("The general knowledge notice was missing, duplicated or incorrectly styled.");
        await Task.Delay(400);
        CaptureWindow(this, Path.Combine(captures, "pdf-tutor.png"));
    }
}
