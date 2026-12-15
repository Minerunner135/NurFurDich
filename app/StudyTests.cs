using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NurFurDich;

internal static partial class SmokeTest
{
    internal static async Task VerifyStudyFeatures(string data, string captures)
    {
        var root = Path.Combine(data, "study-tests");
        var store = new StudyStore(root);
        var item = new Workspace { Name = "Network basics" };
        var other = new Workspace { Name = "Independent course" };
        store.Data.Workspaces.AddRange([item, other]);
        store.Data.ActiveWorkspace = item.Id;
        store.Data.Api.Budget = store.Data.Api.InputPrice = store.Data.Api.OutputPrice = 1;
        store.Save();
        using var handler = new TestEndpoint();
        using var client = new HttpClient(handler);
        var api = new OpenAi(store, client, () => "test-key");
        var window = TestWindow(store, api);
        window.Show();
        try
        {
            Require(!store.MemoryFor(item).HasData, "Memory must start private.");
            await window.VerifyMemory(item, captures, handler.Inputs);
            var memory = store.MemoryFor(item);
            Require(memory.Entries.Single().Approved && memory.Share && !store.MemoryFor(other).HasData,
                "Memory approval leaked across workspaces.");
            var answer = item.Chats.First().Messages.First();
            Require(memory.Suggest(new("gap", "Invented concept", "unrelated"), answer) is null &&
                memory.Suggest(new("invented", "Invented kind", "verbindet IP-Netze"), answer) is null &&
                memory.Suggest(new("concept", "Duplicate", "verbindet IP-Netze"), answer) is null,
                "An ungrounded memory suggestion was accepted.");
            var again = new StudyStore(root);
            Require(again.MemoryFor(again.Data.Workspaces.First()).Entries.Single() == memory.Entries.Single(),
                "Study memory was not persistent.");
            var backup = Path.Combine(root, "Memory.zip");
            store.Export(item, backup);
            var copy = store.Restore(backup);
            var restoredMemory = store.MemoryFor(copy);
            Require(!restoredMemory.Collect && !restoredMemory.Share && restoredMemory.Entries.Count == 1,
                "Memory restore lost evidence or enabled sharing without permission.");
            store.DeleteWorkspace(copy);
            Require(!File.Exists(Path.Combine(root, "Memory", $"{copy.Id:N}.json")), "A deleted profile was retained.");
            window.VerifyForget(item);
            Require(store.MemoryFor(item).Entries.Count == 0, "Deleting a conversation retained a derived memory.");
            await window.VerifyPractice(item, captures, handler.Inputs);
            await window.VerifyCards(item, captures);
            await window.VerifyExams(item, captures);
            await window.VerifyOfficeFiles(item, captures);
            await window.VerifyChatActions(item, captures, handler.Inputs);
            window.VerifyFormulaLayout(item, captures);
            await window.VerifyDailyBackups(item, other);
            await window.VerifyLanguages(item, captures);
            Require(handler.LastInstructions.Contains("Reply in English.") && !handler.LastInstructions.Contains("in German"),
                "The tutor did not receive the selected language.");
            Require(new StudyStore(root).Data.Language == AppLanguage.English, "The language was lost on restart.");
        }
        finally { window.Close(); }
    }
}

public partial class MainWindow
{
    internal async Task VerifyMemory(Workspace item, string root, IReadOnlyList<JsonElement> inputs)
    {
        Session(item).StudySection = "Memory";
        Navigate("Study");
        void Enable(string name)
        {
            var box = FindControls<CheckBox>(PageHost).Single(c => AutomationProperties.GetName(c) == name);
            box.IsChecked = true;
            box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        Enable("Suggest memories");
        Enable("Use approved memories in Lernchat");
        Navigate("Lernchat");
        PutInComposer("/wissen Ein Router verbindet IP-Netze.");
        await Send(composer!);
        if (store.MemoryFor(item).Entries.Single().Approved || store.MemoryFor(item).TutorContext() is not null)
            throw new InvalidOperationException("A suggested memory became active before approval.");
        CaptureForReview("Study", Path.Combine(root, "study-memory.png"), width: 1100, height: 725);
        Press(PageHost, "Approve memory");
        NewChatClicked(this, new RoutedEventArgs());
        PutInComposer("/wissen Erkläre mir einen Switch.");
        await Send(composer!);
        var request = inputs.Last();
        var parts = request[0].GetProperty("content");
        if (request.GetArrayLength() != 1 || parts.GetArrayLength() != 2 ||
            !parts[0].GetProperty("text").GetString()!.Contains("Aufgabe des Routers") ||
            parts[0].GetProperty("text").GetString()!.Contains("verbindet IP-Netze") ||
            parts[1].GetProperty("text").GetString() != "/wissen Erkläre mir einen Switch.")
            throw new InvalidOperationException("Memory guidance exposed raw chat history or changed the latest question.");
        await api.Send(item, "/general Notes", CancellationToken.None, notesChat: true, memory: store.MemoryFor(item));
        if (inputs.Last()[0].GetProperty("content").GetString() != "/general Notes")
            throw new InvalidOperationException("Study memory was included in the notes chat.");
        Navigate("Study");
        CheckDialog(root, () => Press(PageHost, "Edit memory"), "Edit memory", "Save", "Kennt die Funktion eines Routers.");
        if (store.MemoryFor(item).Entries.Single().Summary != "Kennt die Funktion eines Routers.")
            throw new InvalidOperationException("Editing a memory was not saved.");
    }

    private void StudyClick(string caption)
    {
        var button = FindControls<Button>(PageHost).Single(b => Equals(b.Content, caption));
        Check(button.IsEnabled, "Disabled action " + caption);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    internal async Task VerifyPractice(Workspace item, string root, IReadOnlyList<JsonElement> inputs)
    {
        Navigate("Lernziele");
        CheckDialog(root, () => Press(PageHost, "Lernziel hinzufügen"), "Lernziel hinzufügen", "Speichern", "Router erklären");
        var first = item.LearningPlan!.Objectives.Single();
        Check(first.Personal && item.LearningPlan.IsValid(item), "A manual goal must not need an invented source.");
        CheckDialog(root, () => EditObjective(item, first), "Lernziel bearbeiten", "Speichern", "Routing erklären");
        var goal = item.LearningPlan!.Objectives.Single();
        Check(goal.Id == first.Id && goal.Label != first.Label, "A rename changed the identity of a goal.");
        Press(PageHost, "Üben · Routing erklären");
        Check(page == "Study" && Session(item).StudySection == "Practice", "A goal did not start a separate exercise.");
        var text = FindControls<TextBox>(PageHost).Single();
        text.Text = "Ein Router verbindet verschiedene Netze.";
        Navigate("Home");
        CaptureForReview("Study", Path.Combine(root, "practice-step.png"), width: 1030);
        Check(FindControls<TextBox>(PageHost).Single().Text == text.Text, "A practice draft was lost.");
        StudyClick("Self-check");
        StudyClick("Try again");
        StudyClick("Continue");
        Check(Session(item).Practice is { Complete: false, Index: 1 } && item.Study.Attempts.Count == 1,
            "A missed task was not queued for another attempt.");
        FindControls<TextBox>(PageHost).Single().Text = "Ein Router leitet Pakete anhand von Zielnetzen weiter.";
        StudyClick("Self-check");
        StudyClick("Got it");
        StudyClick("See results");
        StudyClick("Done");
        var score = SkillProgress.For(item, goal.Id);
        Check(!score.Secure && score.Count == 2 && score.RecentScore == null, "Self-checks should not prove mastery.");
        var course = new Workspace { Materials = [new Material { Name = "Routing.pdf",
            Pages = ["Routing mit einem Router. Ein Router verbindet IP-Netze."] }] };
        store.Data.Api.ShareSources = true;
        var exercise = await api.MakeExercise(course, goal, 1, CancellationToken.None);
        var correction = await api.CheckExercise(course, goal, exercise, "Mit einem Router", CancellationToken.None);
        store.Data.Api.ShareSources = false;
        Check(correction.Score == 90 && inputs[^1][0].GetProperty("content").GetString()!.Contains(exercise.Question),
            "Tutor exercise or correction was unusable.");
        var now = DateTimeOffset.UtcNow;
        var attempts = Enumerable.Range(0, 3).Select(i => new StudyAttempt(Guid.NewGuid(), goal.Id, goal.Label,
            exercise.Question, "Router", correction.Feedback, correction.Score, MarkedBy.Tutor, now.AddDays(-i))).ToList();
        Check(SkillProgress.From(attempts) is { Secure: true, Level: 3 } &&
            !SkillProgress.From(attempts.Select(a => a with { Created = now })).Secure,
            "Spaced evidence did not distinguish one sitting from several days.");
        item.Study.Attempts.AddRange(attempts);
        item.LearningPlan.Objectives.AddRange(new[] { "Subnetze berechnen", "DNS erklären", "Switches konfigurieren" }
            .Select(label => new LearningGoal("", label, [], LbOrigin.Manual) { Personal = true }));
        Check(PracticeRun.Select(item, true, now).First() != goal.Id, "Skills check skipped an untested objective.");
        var original = new LearningGoal("LB 1", "Old label", [new(new(Guid.NewGuid(), 1), "official", "Old objective", 0)]);
        var changed = original with { OriginalLabel = original.Label, Label = "Edited label" };
        var fresh = original with { Id = Guid.NewGuid() };
        var combined = GoalEdits.Reconcile(new([], [changed, goal]), new([], [fresh]));
        Check(combined.Objectives.First().Id == original.Id && combined.Objectives.First().Label == changed.Label &&
            combined.Objectives.Last() == goal, "Refreshing goals discarded a personal goal or edit.");
        store.Save();
        var again = new StudyStore(Path.GetDirectoryName(store.StatePath)!);
        var saved = again.Data.Workspaces.First(w => w.Id == item.Id);
        Check(saved.Study.Attempts.Count == 5 && saved.LearningPlan!.Objectives.First().Id == goal.Id, "Progress was not saved.");
        CaptureForReview("Study", Path.Combine(root, "practice.png"), width: 1120, height: 770);
    }

    internal async Task VerifyCards(Workspace item, string root)
    {
        const string first = "Welche Aufgabe hat DNS?";
        Session(item).StudySection = "Cards";
        Navigate("Study");
        CheckDialog(root, () => EditCard(item, front: first, back: "DNS löst Namen in IP-Adressen auf."),
            "New flashcard", "Save card");
        var card = item.Study.Cards.Single();
        Check(card.Front == first && card.Reviews == 0, "A new flashcard was not ready to review.");
        StudyClick("Review due (1)");
        Check(!FindControls<TextBlock>(PageHost).Any(t => t.Text == card.Back), "Answer revealed too early.");
        StudyClick("Show answer");
        Width = 1020;
        Height = 700;
        await Task.Delay(300);
        CaptureWindow(this, Path.Combine(root, "flashcard.png"));
        Check(FindControls<TextBlock>(PageHost).Single(t => t.Text == card.Back).Opacity > .95,
            "The revealed answer did not finish fading in.");
        StudyClick("Good · 1 day");
        var reviewed = item.Study.Cards.Single();
        Check(reviewed.Reviews == 1 && reviewed.Streak == 1 && reviewed.Due > DateTimeOffset.Now.AddHours(23),
            "A recalled card was not scheduled for tomorrow.");
        var now = DateTimeOffset.UtcNow;
        Check(reviewed.Rate(100, now).Due == now.AddDays(3) && reviewed.Rate(0, now).Due == now.AddMinutes(10) &&
            reviewed.Rate(0, now).Streak == 0, "Review intervals are inconsistent.");
        var zip = Path.Combine(root, "deck.zip");
        store.Export(item, zip);
        var copy = store.Restore(zip);
        Check(copy.Study.Cards.Single() == reviewed && copy.Study.Attempts.Count == item.Study.Attempts.Count,
            "Backup lost flashcards or attempts.");
        store.DeleteWorkspace(copy);
        CheckDialog(root, () => Press(PageHost, "Delete card"), "Delete card", "Delete");
        Check(item.Study.Cards.Count == 0, "A deleted card remained.");
    }

    internal async Task VerifyExams(Workspace item, string root)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var first = new ExamDate(Guid.NewGuid(), "Networking basics", today.AddDays(5), "", 15, 40, "One page of notes");
        var second = new ExamDate(Guid.NewGuid(), "Routing", today.AddDays(8), "", 30, 60, "Calculator");
        item.Study.Exams.AddRange([first, second]);
        Check(first.Countdown(today) == "5 days left" && first.Topics(item).Count == 4, "Exam scope or countdown changed.");
        var plan = first.Schedule(item, today, DateTimeOffset.Now).ToList();
        Check(plan.SelectMany(day => day.Topics).Select(g => g.Id).Distinct().Count() == 4 &&
            plan.All(day => day.Date >= today && day.Date < first.Date), "Study plan scheduling failed.");
        Session(item).StudySection = "Exams";
        CaptureForReview("Study", Path.Combine(root, "exams.png"), width: 1110, height: 760);
        CheckDialog(root, () => StartMock(item, first), "Mock exam", "Start timer");
        var current = item.Study.Mock!;
        Check(current.Questions.Count == 4 && !current.Submitted, "Mock exam did not start.");
        FindControls<TextBox>(PageHost).Single().Text = "A complete answer";
        StudyClick("Next");
        var again = new StudyStore(Path.GetDirectoryName(store.StatePath)!);
        var reopened = again.Data.Workspaces.First(w => w.Id == item.Id).Study.Mock!;
        Check(reopened.Questions[0].Answer == "A complete answer" && reopened.Index == 1 &&
            reopened.Deadline == current.Deadline, "The mock timer reset after reopening.");
        CaptureForReview("Study", Path.Combine(root, "mock-exam.png"), width: 1020, height: 720);
        current.Deadline = DateTimeOffset.UtcNow.AddMilliseconds(260);
        await WaitFor(() => current.Submitted && !FindControls<TextBox>(PageHost).Any(), "Mock exam did not lock.");
        var marks = FindControls<ComboBox>(PageHost).ToArray();
        Check(marks.Length == 4 && marks.Count(c => c.IsEnabled) == 1, "Blank responses received credit.");
        marks.Single(c => c.IsEnabled).SelectedIndex = 2;
        StudyClick("Save result");
        Check(item.Study.Mock == null && item.Study.Results.Single().Grade == 2.3m, "Unexpected practice grade.");
        var perfect = current.Questions.Select(q => q with { Score = 100, Answer = "Correct" }).ToList();
        item.Study.Results.Add(new ExamResult(second.Id, DateTimeOffset.Now, perfect));
        Check(item.Study.WeightedGrade() == 4.5m && item.Study.Valid(), "Exam weights were not applied.");
        var zip = Path.Combine(root, "exams.zip");
        store.Export(item, zip);
        var copy = store.Restore(zip);
        Check(copy.Study.WeightedGrade() == 4.5m && copy.Study.Exams.Count == 2, "Exam results lost on restore.");
        store.DeleteWorkspace(copy);
        CaptureForReview("Study", Path.Combine(root, "exams-small.png"), width: 790, height: 575);
    }

    internal async Task VerifyOfficeFiles(Workspace item, string root)
    {
        var directory = Path.GetDirectoryName(store.StatePath)!;
        string Package(string name, params (string Part, string Xml)[] parts)
        {
            var path = Path.Combine(directory, name);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (part, xml) in parts)
            {
                using var entry = new StreamWriter(zip.CreateEntry(part).Open());
                entry.Write(xml);
            }
            return path;
        }
        string doc = Package("Addressing.docx", ("word/document.xml",
            """<w:document xmlns:w="urn:word"><w:body><w:p><w:r><w:t>IP-Netze</w:t></w:r></w:p><w:p><w:r><w:t>Der Router verbindet Netzwerke.</w:t><w:br w:type="page"/><w:t>Subnetze berechnen</w:t></w:r></w:p></w:body></w:document>"""));
        string slides = Package("Routing.pptx",
            ("ppt/presentation.xml", """<presentation xmlns:r="urn:office/relationships"><sldIdLst><sldId id="8" r:id="second"/><sldId id="9" r:id="first"/></sldIdLst></presentation>"""),
            ("ppt/_rels/presentation.xml.rels", """<Relationships><Relationship Id="first" Target="slides/slide1.xml"/><Relationship Id="second" Target="slides/slide2.xml"/></Relationships>"""),
            ("ppt/slides/slide1.xml", "<p><t>Routingtabellen lesen</t></p>"),
            ("ppt/slides/slide2.xml", "<p><t>Routing verstehen</t></p>"));
        string invalid = Package("Unreadable.docx", ("word/document.xml", "<document>"));
        Navigate("Materials");
        await ImportFiles(item, [doc, invalid]);
        Check(item.Materials.Count == 0 && !Directory.EnumerateFiles(Path.Combine(directory, "Documents")).Any(),
            "A partial Office import remained.");
        await ImportFiles(item, [doc, slides]);
        await ImportFiles(item, [doc]);
        Check(item.Materials.Count == 2, "Office files were lost or duplicated.");
        var word = item.Materials.Single(m => m.Format == DocumentFormat.Word);
        var deck = item.Materials.Single(m => m.Format == DocumentFormat.PowerPoint);
        Check(word.Pages.Count == 2 && word.Pages[1] == "Subnetze berechnen" &&
            deck.Pages.SequenceEqual(new[] { "Routing verstehen", "Routingtabellen lesen" }) &&
            Documents.FindSources(item, "Routingtabellen").Any(p => p.Source == new SourceRef(deck.Id, 2)),
            "Slide order, page breaks or text search failed.");
        Check(CourseSize(item).Contains("2 Abschnitte") && CourseSize(item).Contains("2 Folien") &&
            CourseSize(item, false).Contains("2 sections") && CourseSize(item, false).Contains("2 slides"),
            "The document totals mixed slides and Word sections with PDF pages.");
        var actions = new StackPanel();
        AddAnswerActions(actions, item, new ChatMessage("Tutor", "Routing", [new(word.Id, 1), new(deck.Id, 2)]), false);
        Press(actions, "Routing.pptx, Folie 2");
        Check(shownSource == new SourceRef(deck.Id, 2), "The slide citation did not open its actual slide.");
        Press(actions, "Addressing.docx, Abschnitt 1");
        Check(shownSource == new SourceRef(word.Id, 1), "The Word citation did not open its actual section.");
        CloseInspectorClicked(this, new RoutedEventArgs());
        var batches = new List<GoalPart>();
        await foreach (var batch in GoalPages.Batches(store, item, CancellationToken.None)) batches.AddRange(batch);
        Check(batches.Count == 4 && batches.All(p => p.Jpeg == null), "Office text was treated as a rendered PDF.");
        CheckDialog(root, () => MoveDocument(item, word), "Move to folder", "Move", "Theory");
        Check(word.Folder == "Theory" && materialRows!.Children.OfType<Border>().Count() == 1, "Folder filter failed.");
        OpenSource(new(word.Id, 1), "Router");
        var box = FindControls<TextBox>(InspectorHost).Single(b => b.IsReadOnly);
        Check(box.SelectedText == "Router", "Office preview lost search selection.");
        CheckDialog(root, () => Press(InspectorHost, "Highlight"), "Add highlight", "Save", "Review before the exam", allowBlank: true);
        Check(word.Marks is [{ Comment: "Review before the exam", Quote: "Router" }] && word.ValidExtras(),
            "The selected passage moved.");
        CaptureForReview("Materials", Path.Combine(root, "document-notes.png"), new(word.Id, 1), width: 1210);
        var reader = CreateReader(deck, 1, "Routingtabellen");
        reader.Show();
        await WaitFor(() => reader.Tag is 2, "The slide reader did not find text.");
        await Task.Delay(250);
        CaptureWindow(reader, Path.Combine(root, "slide-reader.png"));
        reader.Close();
        var backup = Path.Combine(directory, "Documents.zip");
        store.Export(item, backup);
        var restored = store.Restore(backup);
        var copy = restored.Materials.Single(m => m.Format == DocumentFormat.Word);
        Check(copy.Marks.Single() == word.Marks.Single() && copy.Folder == "Theory" &&
            File.ReadAllBytes(store.OriginalPath(copy)).SequenceEqual(File.ReadAllBytes(doc)),
            "A restored document lost its original file, comments or highlights.");
        store.DeleteWorkspace(restored);
        Check(!File.Exists(store.OriginalPath(copy)) && File.Exists(store.OriginalPath(word)), "Wrong original removed.");
    }

    internal async Task VerifyChatActions(Workspace item, string root, IReadOnlyList<JsonElement> inputs)
    {
        var original = new Conversation { Title = "Netzwerke" };
        var first = new ChatMessage("Du", "Was ist LAN?", []);
        var question = new ChatMessage("Du", "/wissen Was ist DNS?", []);
        var response = new ChatMessage("Tutor", "Die ursprüngliche Antwort.", []);
        original.Messages.AddRange([first, new("Tutor", "Ein lokales Netz.", []), question, response]);
        item.Chats.Insert(0, original);
        SelectChat(original);
        PinChat(original);
        Check(ChatList.Children.OfType<Border>().First().Tag == original &&
            new StudyStore(Path.GetDirectoryName(store.StatePath)!).Data.Workspaces.First(w => w.Id == item.Id)
                .Chats.First().Pinned, "Pinned chat order was not saved.");
        PutInComposer("Keep this question");
        CheckDialog(root, () => EditQuestion(question), "Nachricht bearbeiten", "Entwurf öffnen", "Was ist ein DNS-Server?");
        Check(chat != original && chat?.Messages.Count == 2 && draft == "Was ist ein DNS-Server?" &&
            Session(item).For(original).Draft == "Keep this question", "The edit changed the original conversation.");
        SelectChat(original);
        await Regenerate(response);
        Check(chat != original && chat?.Messages.Count == 4 && original.Messages.Last() == response &&
            inputs.Last().GetArrayLength() == 3 && inputs.Last()[2].GetProperty("content").GetString() == question.Text,
            "Regeneration used a later reply or overwrote the original chat.");
        var imagePath = Path.Combine(Path.GetDirectoryName(store.StatePath)!, "synthetic.png");
        var sample = BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgr32, null,
            new int[] { 0xffffff, 0, 0x4488ee, 0, 0xffffff, 0x4488ee }, 12);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(sample));
        using (var output = File.Create(imagePath)) encoder.Save(output);
        var image = ChatImage.Read(imagePath);
        Check(ChatImage.Prepare(sample, 6).Preview.PixelHeight == 3, "Rotated attachment has the wrong size.");
        var state = Session(item).For(chat);
        state.Picture = image;
        PutInComposer("/wissen Was zeigt das Bild?");
        CaptureForReview("Lernchat", Path.Combine(root, "image-draft.png"), width: 1050);
        var before = inputs.Count;
        await Send(composer!);
        var parts = inputs.Last().EnumerateArray().Last().GetProperty("content");
        Check(inputs.Count == before + 1 && parts[0].GetProperty("image_url").GetString()!
            .StartsWith("data:image/jpeg;base64,/9j/", StringComparison.Ordinal) && state.Picture == null &&
            !File.ReadAllText(store.StatePath).Contains("image/jpeg") && chat!.Messages[^2].HadImage,
            "An image was not sent once or was stored on disk.");
        PutInComposer("/wissen Weiter");
        await Send(composer!);
        Check(!inputs.Last().GetRawText().Contains("image_url"), "A previous image was sent again.");
        PinChat(original);
        Check(!original.Pinned, "Unpin failed.");
    }

    internal void VerifyFormulaLayout(Workspace item, string root)
    {
        const string sample = """
            Für die Gleichung \(a x^2 + b x + c = 0\) mit \(a \neq 0\) gilt

            \[
            x_{1,2} = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}
            \]

            Die Diskriminante ist $D = b^2 - 4ac$. Ist sie positiv, gibt es zwei verschiedene reelle Lösungen.

            \x60$\alpha$\x60 und \(\unknown{a}\) bleiben Text.
            """;
        var demo = sample.Replace(@"\x60", "\u0060");
        var answer = CreateAnswer("Tutor", false);
        for (int n = 1; n < demo.Length; n++) answer.Update(demo[..n], reveal: false);
        answer.Update(demo, complete: true, reveal: false);
        var controls = answer.View.Document.Blocks.OfType<System.Windows.Documents.Paragraph>()
            .SelectMany(p => p.Inlines.OfType<System.Windows.Documents.InlineUIContainer>()).ToList();
        Check(controls.Count == 4 && controls.All(c => c.Child is Image), "Streamed TeX parsing failed.");
        Check(MathLayout.TryRender(new string('{', 150) + "x" + new string('}', 150), false, 16, Brushes.Black, answer.View) == null,
            "Nested TeX exceeded the layout budget.");
        var session = new Conversation { Title = "Quadratische Gleichungen" };
        session.Messages.AddRange([new("Du", "Wie funktioniert die Lösungsformel?", []), new("Tutor", demo[..demo.IndexOf('\u0060')].TrimEnd(), [])]);
        item.Chats.Add(session);
        SelectChat(session);
        CaptureForReview("Lernchat", Path.Combine(root, "formulas.png"), width: 1090, height: 730);
    }

    internal async Task VerifyDailyBackups(Workspace item, Workspace other)
    {
        var folder = store.BackupFolder(item.Id);
        Check(!Directory.Exists(folder) && !dailyTimer.IsEnabled, "Daily copies must be off by default.");
        settingsSection = 2;
        Navigate("Settings");
        void Toggle()
        {
            var toggle = FindControls<CheckBox>(PageHost).Single(c => AutomationProperties.GetName(c) == "Back up daily");
            toggle.IsChecked = !toggle.IsChecked;
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            StudyClick("Save settings");
        }
        Toggle();
        await WaitFor(() => dailyOperation == null, "A background backup did not finish.");
        var today = DateOnly.FromDateTime(DateTime.Today);
        Check(Directory.Exists(folder) && dailyDates.GetValueOrDefault(item.Id) == today &&
            !Directory.Exists(store.BackupFolder(other.Id)) && dailyTimer.IsEnabled, "Daily copies crossed workspaces.");
        var first = Directory.GetFiles(folder).Single();
        var original = File.ReadAllBytes(first);
        store.SaveDailyCopy(item, today, CancellationToken.None);
        Check(original.SequenceEqual(File.ReadAllBytes(first)), "A second backup replaced today's snapshot.");
        for (int i = 1; i < 4; i++) store.SaveDailyCopy(item, today.AddDays(i), CancellationToken.None);
        Check(Directory.GetFiles(folder).Length == 3 && !original.SequenceEqual(File.ReadAllBytes(first)),
            "The fourth daily copy did not replace the oldest of three.");
        var copy = store.Restore(first);
        Check(copy.Study.Results.Count == item.Study.Results.Count && copy.Materials.Count == item.Materials.Count &&
            !store.Data.DailyBackups.Contains(copy.Id), "A daily copy changed content or opted the restored workspace in.");
        store.DeleteWorkspace(copy);
        var knownGood = File.ReadAllBytes(first);
        try
        {
            store.SaveDailyCopy(item, today.AddDays(4), new CancellationToken(true));
            throw new Exception("Daily backup ignored cancellation.");
        }
        catch (OperationCanceledException) { }
        var blocked = Path.Combine(folder, "Daily-2.zip");
        var blockedOriginal = File.ReadAllBytes(blocked);
        try
        {
            File.WriteAllText(blocked, "unrelated");
            var skipped = new List<string>();
            var third = Path.Combine(folder, "Daily-3.zip");
            var thirdBefore = File.ReadAllBytes(third);
            var next = today.AddDays(4);
            Check(store.RotateDailyCopies(item, next, CancellationToken.None, skipped) == next &&
                skipped.SequenceEqual(["Daily-2.zip"]) && File.ReadAllText(blocked) == "unrelated" &&
                File.ReadAllBytes(first).SequenceEqual(knownGood) && !File.ReadAllBytes(third).SequenceEqual(thirdBefore),
                "A bad slot blocked rotation or changed the wrong file.");
            File.Delete(third);
            store.SaveDailyCopy(item, next.AddDays(1), CancellationToken.None);
            Check(File.Exists(third) && File.ReadAllText(blocked) == "unrelated" &&
                File.ReadAllBytes(first).SequenceEqual(knownGood), "An empty backup slot was not used first.");
            var withAllBlocked = File.ReadAllBytes(third);
            using (File.Open(first, FileMode.Open, FileAccess.Read, FileShare.None))
            using (File.Open(third, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try
                {
                    store.SaveDailyCopy(item, next.AddDays(2), CancellationToken.None);
                    throw new Exception("An unavailable folder was reported as saved.");
                }
                catch (InvalidDataException error)
                {
                    Check(error.Message.Contains("Daily-2.zip"), "No specific file in the daily backup error.");
                }
            }
            Check(File.ReadAllBytes(first).SequenceEqual(knownGood) && File.ReadAllBytes(third).SequenceEqual(withAllBlocked)
                && File.ReadAllText(blocked) == "unrelated", "Rotation overwrote a protected copy.");
        }
        finally { File.WriteAllBytes(blocked, blockedOriginal); }
        Toggle();
        Check(!dailyTimer.IsEnabled && Directory.GetFiles(folder).Length == 3 &&
            new StudyStore(Path.GetDirectoryName(store.StatePath)!).Data.DailyBackups.Count == 0,
            "Disabling automatic backups removed a copy or did not persist.");
        settingsSection = 0;
        Navigate("Home");
    }

    internal async Task VerifyLanguages(Workspace item, string root)
    {
        void Choose(AppLanguage language)
        {
            Navigate("Settings");
            var picker = FindControls<ComboBox>(PageHost).Single(c => AutomationProperties.GetName(c) == T("Language"));
            picker.SelectedIndex = (int)language;
            Check(store.Data.Language == language && page == "Settings", "The language picker lost its selection.");
        }
        Choose(AppLanguage.German);
        Check(PathPage.Text == "Einstellungen" && AutomationProperties.GetName(OverviewLink) == "Übersicht",
            "Static and dynamic navigation disagree.");
        CheckDialog(root, () => Press(PageHost, "Kurzanleitung"), "Kurzanleitung", "Fertig", capture: "guide-de.png");
        item.Name = "Materials";
        Navigate("Home");
        Check(WorkspaceLabel.Text == "Materials", "An editable workspace name was translated.");
        item.Name = "Netzwerktechnik";
        CaptureForReview("Materials", Path.Combine(root, "materials-de.png"), width: 790, height: 575);
        Session(item).StudySection = "Exams";
        CaptureForReview("Study", Path.Combine(root, "exams-de.png"), width: 790, height: 575);
        Session(item).StudySection = "Memory";
        CaptureForReview("Study", Path.Combine(root, "memory-de.png"), width: 790, height: 575);
        CaptureForReview("Home", Path.Combine(root, "overview-de.png"), width: 1090, height: 750);
        Session(item).StudySection = "Practice";
        CaptureForReview("Study", Path.Combine(root, "study-de.png"), width: 790, height: 575);
        Check(PathPage.Text == "Lernen" && FindControls<TabItem>(PageHost).Any(c => AutomationProperties.GetName(c) == "Üben"),
            "Study routes were not retained in German.");
        CaptureForReview("Settings", Path.Combine(root, "settings-de.png"), width: 790, height: 575);
        Choose(AppLanguage.English);
        CaptureForReview("Lernziele", Path.Combine(root, "goals-en.png"), width: 900);
        Check(PathPage.Text == "Objectives" && item.LearningPlan!.Objectives.Any(g => g.Label == "Routing erklären"),
            "Course content changed with the interface language.");
        var goal = item.LearningPlan!.Objectives.First();
        Check(Enumerable.Range(0, 3).Select(n => PracticeRun.Prompt(goal, 1, true, n).Question).Distinct().Count() == 3,
            "An offline retry did not vary the question.");
        CaptureForReview("Lernchat", Path.Combine(root, "chat-en.png"), width: 990);
        Check(page == "Lernchat" && PathPage.Text == "Study chat" && composer is not null &&
            AutomationProperties.GetName(composer) == "Message your tutor", "English study chat did not open.");
        await api.Send(item, "/general Please explain.", CancellationToken.None);
    }

    internal void VerifyForget(Workspace item)
    {
        DeleteChat(item.Chats.First());
    }
}
