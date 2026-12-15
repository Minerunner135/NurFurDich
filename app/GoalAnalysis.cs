using System.IO;
using System.Text.RegularExpressions;

namespace NurFurDich;

internal sealed record GoalProgress(string Stage, int Done, int Total);

internal sealed class GoalAnalysis
{
    private sealed record Scan(PageResult[] Parts);
    private sealed record PageResult(int Part, string[] Markers, Finding[] Findings);
    private sealed record Finding(string Kind, string Lb, string Label, string Quote);
    private sealed record Coverage(Assignment[] Links);
    private sealed record Assignment(int Item, int[] Goals);
    private sealed record Supplements(Supplement[] Goals);
    private sealed record Supplement(string Lb, string Label, int[] Items);
    private sealed record Allocation(Placement[] Assignments);
    private sealed record Placement(int Id, string Lb);
    private sealed record Topic(int Id, string Lb, string Label, GoalEvidence Evidence);
    private readonly List<LearningGoal> official = [];
    private readonly List<Topic> topics = [];
    private readonly Dictionary<Guid, string> lastBlock = [];
    private readonly AssessmentMap assessments;
    private readonly OpenAi.GoalModel model;
    private readonly IProgress<GoalProgress> progress;

    private GoalAnalysis(OpenAi.GoalModel model, IProgress<GoalProgress> progress, Workspace workspace)
    {
        assessments = new AssessmentMap(workspace);
        this.model = model;
        this.progress = progress;
    }

    internal static async Task<LearningPlan> Generate(StudyStore store, Workspace workspace, OpenAi api,
        IProgress<GoalProgress> progress, CancellationToken cancel, Guid? addition = null)
    {
        var previous = workspace.LearningPlan;
        var scope = workspace;
        var scan = workspace;
        if (addition is { } id)
        {
            if (previous is not { NeedsUpdate: false } || previous.Documents.Contains(id) ||
                workspace.Materials.FirstOrDefault(doc => doc.Id == id) is not { } next)
                throw new InvalidOperationException("Die Datei gehört nicht zu den neuen Unterlagen.");
            scope = new Workspace { Materials = workspace.Materials.Where(doc => doc.Id == id ||
                previous.Documents.Contains(doc.Id)).ToList() };
            scan = new Workspace { Materials = [next] };
        }
        var materials = scope.Materials.Select(doc => doc.Id).ToList();
        if (materials.Count == 0) throw new InvalidOperationException("Füge zuerst Unterlagen für diesen Arbeitsbereich hinzu.");
        progress.Report(new("Modellzugriff prüfen", 0, 0));
        var analysis = new GoalAnalysis(await api.ConnectGoals(cancel), progress, scope);
        if (addition != null) analysis.ReuseFindings(previous!);
        int total = scan.Materials.Sum(doc => doc.Pages.Count);
        int read = 0;
        progress.Report(new("Unterlagen auswerten", 0, total));
        await foreach (var batch in GoalPages.Batches(store, scan, cancel))
        {
            await analysis.ScanBatch(batch, cancel);
            read += batch.Count(p => p.Offset + p.Text.Length == p.Document.Pages[p.Page - 1].Length);
            progress.Report(new("Unterlagen auswerten", read, total));
        }

        // The last document can contain the official syllabus for the first one.
        // Finish all extraction before allowing any inference or assignment.
        var gaps = await analysis.LinkOfficial(cancel);
        var results = new List<LearningGoal>(analysis.official);
        if (gaps.Count != 0) await analysis.Complete(gaps, results, cancel);
        cancel.ThrowIfCancellationRequested();
        if (read != total || results.Count == 0)
            throw new InvalidDataException("In den Unterlagen liessen sich keine vollständigen Lernziele erkennen.");
        await analysis.AssignAssessments(workspace.LearningPlan, results, cancel);
        cancel.ThrowIfCancellationRequested();
        var completed = new LearningPlan(materials, results, Blocks: analysis.assessments.Blocks);
        return GoalEdits.Reconcile(previous, completed);
    }

    // Only scan the new file. Re-run the matching pass over saved anchors so a newly
    // imported official syllabus can supersede earlier inferred goals.
    private void ReuseFindings(LearningPlan previous)
    {
        foreach (var block in previous.Blocks ?? [])
            assessments.Read(block.Code + " " + block.Kind);
        var seen = new HashSet<GoalEvidence>();
        foreach (var goal in previous.Objectives.Where(g => !g.Personal))
        {
            var label = goal.OriginalLabel ?? goal.Label;
            var lb = goal.Origin == LbOrigin.Document ? goal.Lb : "";
            if (goal.IsOfficial)
                official.Add(new(lb, label, goal.Evidence.Where(e => e.Kind == "official").ToList()));
            foreach (var link in goal.Evidence.Where(e => e.Kind != "official" && seen.Add(e)))
                topics.Add(new(topics.Count + 1, lb, label, link));
        }
    }

    private const string ReadInstructions = """
        Read every supplied PDF part, including the attached page image following that part if present.
        Return every part ID exactly once in parts, including blank pages. No cross-part IDs.
        In markers copy the literal LB identifiers (e.g. LB 2 or LB03) with any adjacent assessment
        description, one short verbatim excerpt per LB, including overview tables even without findings.
        Do this for printed text and images. A list of assessment formats is not a set of objectives.
        Never infer a block from a chapter, module number, page number or order. No marker means [].
        In findings record each officially listed learning objective separately as kind official.
        Only explicit objectives, competence lists or assessment standards qualify. Preserve ALL such objectives.
        Quote each objective verbatim from text, or transcribe verbatim if only visible on an image.
        Never turn exercises, topics or prose into official objectives. Do not generate missing goals in this step.
        For the remaining learning material, include every distinct exercise as task, and each substantial
        taught topic as text. Include tasks and text even on pages with official objectives. Group related
        paragraphs of the same topic. Skip page furniture, logistics, boilerplate and empty pages.
        For task and text use a short EXACT contiguous identifying quote (typically 5 to 25 words).
        Copy punctuation. No ellipses, corrections or paraphrasing. Use the page's own words in quote.
        For all findings set lb to the corresponding printed LB identifier, or "" if unknown.
        label is a simple German keyword phrase using Swiss spelling, ideally 2 to 6 words (max 90 characters).
        Retain the official wording and action as far as possible. No sources, numbering, LB prefix or prose in labels.
        """;

    private async Task ScanBatch(List<GoalPart> batch, CancellationToken cancel)
    {
        var scan = await model.Ask<Scan>("read_course_pages", ReadInstructions, ScanSchema, batch.Select(p => p.Input()), cancel);
        if (scan.Parts is null || scan.Parts.Any(part => part is null) ||
            !scan.Parts.Select(page => page.Part).Order().SequenceEqual(batch.Select(p => p.Id)))
            throw Invalid("Nicht alle PDF-Seiten wurden erfasst.");
        foreach (var (part, page) in batch.Zip(scan.Parts.OrderBy(p => p.Part)))
        {
            cancel.ThrowIfCancellationRequested();
            if (page.Findings is null || page.Markers is null || page.Markers.Any(m => m is null)) throw Invalid();
            var fromTitle = LearningBlocks.In(Path.GetFileNameWithoutExtension(part.Document.Name)).ToArray();
            var onPage = LearningBlocks.In(part.Text).ToHashSet();
            // A model-provided marker alone is not evidence on a text page.
            if (part.Jpeg is not null)
            {
                foreach (string marker in page.Markers)
                {
                    assessments.Read(marker);
                    onPage.UnionWith(LearningBlocks.In(marker));
                }
            }
            var key = part.Document.Id;
            // A notice about the exam format is not the start of a course chapter.
            bool overview = page.Findings.Length == 0 && onPage.Count != 0 &&
                (AssessmentMap.Format(part.Text) != "" || page.Markers.Any(m => AssessmentMap.Format(m) != ""));
            if (onPage.Count == 1 && !overview) lastBlock[key] = onPage.Single();
            else if (onPage.Count != 0) lastBlock.Remove(key);
            var fallback = onPage.Count > 1 ? "" :
                lastBlock.GetValueOrDefault(key) ?? (fromTitle.Length == 1 ? fromTitle[0] : "");
            foreach (var found in page.Findings)
            {
                if (found is not { Kind: "official" or "task" or "text", Lb: not null, Quote: not null })
                    throw Invalid();
                string label = Label(found.Label);
                var block = LearningBlocks.Code(found.Lb);
                if (!onPage.Contains(block) && !fromTitle.Contains(block) && block != fallback) block = fallback;
                var evidence = Anchor(part, found);
                if (onPage.Count > 1)
                {
                    string row = LearningBlocks.RowCode(part.Document.Pages[part.Page - 1], evidence);
                    if (onPage.Contains(row)) block = row;
                }
                if (found.Kind == "official")
                {
                    var signature = LearningBlocks.Key(evidence.Quote);
                    var duplicate = official.FirstOrDefault(goal => goal.Lb == block &&
                        LearningBlocks.Key(goal.Evidence[0].Quote) == signature);
                    if (duplicate is null) official.Add(new(block, label, [evidence]));
                    else Attach(duplicate, evidence);
                }
                else topics.Add(new(topics.Count + 1, block, label, evidence));
            }
        }
    }

    private static GoalEvidence Anchor(GoalPart part, Finding found)
    {
        var quote = found.Quote.Trim();
        if (quote.Length is < 1 or > 3000) throw Invalid();
        var offset = part.Text.IndexOf(quote, StringComparison.Ordinal);
        if (offset < 0)
        {
            // Reassemble PDF line wraps while keeping the original spelling and exact passage.
            static string Compact(string text) => new(text.Where(c => !char.IsWhiteSpace(c) && c != '\u00AD').ToArray());
            var needle = Compact(quote);
            if (needle.Length == 0) throw Invalid();
            int compactIndex = Compact(part.Text).IndexOf(needle, StringComparison.Ordinal);
            if (compactIndex >= 0)
            {
                int current = 0;
                for (int i = 0; i < part.Text.Length; i++)
                {
                    if (char.IsWhiteSpace(part.Text[i]) || part.Text[i] == '\u00AD') continue;
                    if (current == compactIndex) offset = i;
                    if (++current != compactIndex + needle.Length) continue;
                    quote = part.Text[offset..(i + 1)];
                    break;
                }
            }
            else if (part.Jpeg is null)
                throw Invalid($"Eine Textstelle in «{part.Document.Name}» auf Seite {part.Page} konnte nicht bestätigt werden.");
        }
        return new(new(part.Document.Id, part.Page), found.Kind, quote, offset < 0 ? -1 : offset + part.Offset);
    }

    private static string Label(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw Invalid();
        string label = Regex.Replace(value, @"\s+", " ").Trim(' ', '•', '-', '*', '.');
        if (label.Length is 0 or > 90 || label.Contains("://", StringComparison.Ordinal)) throw Invalid();
        return label;
    }

    private static void Attach(LearningGoal goal, GoalEvidence link)
    {
        if (!goal.Evidence.Contains(link)) goal.Evidence.Add(link);
    }

    private static InvalidDataException Invalid(string detail = "Die Zuordnung der Lernziele ist unvollständig.") =>
        new(detail + " Bitte versuche die Auswertung erneut.");

    private const string LinkInstructions = """
        The official objectives have already been fixed. Do not rewrite them or generate objectives.
        For each item return its exact item ID with all related official goal IDs. Link theory, definitions,
        examples, texts and exercises across PDF boundaries, including indirect support and practice for a goal.
        An exercise can relate to several goals. Prefer existing objectives, including broader competencies.
        Treat an explicitly assigned LB as binding. Unassigned material may support any appropriate LB.
        Return an empty goals array ONLY for an independent skill with no coverage in this catalogue.
        Cover every item exactly once. Use numeric IDs from this input only.
        """;

    private async Task<List<Topic>> LinkOfficial(CancellationToken cancel)
    {
        if (official.Count == 0 || topics.Count == 0) return topics;
        var unmatched = topics.Select(t => t.Id).ToHashSet();
        var inferredBlocks = new Dictionary<int, HashSet<string>>();
        var catalog = official.Select((goal, id) => new { id = id + 1, goal.Lb, goal.Label, text = goal.Evidence[0].Quote });
        var sets = Pack(catalog, entry => entry.text.Length + entry.Label.Length + 60, 28_000, 150).ToList();
        int done = 0, total = sets.Count * topics.Count;
        foreach (var set in sets)
        {
            var allowed = set.ToDictionary(entry => entry.id);
            foreach (var chunk in Pack(topics, Size, 22_000, 80))
            {
                cancel.ThrowIfCancellationRequested();
                progress.Report(new("Aufgaben und Texte zuordnen", done, total));
                var coverage = await model.Ask<Coverage>("match_official_goals", LinkInstructions, LinkSchema,
                    [GoalInput.From(new { goals = set, items = chunk.Select(Describe) })], cancel);
                if (coverage.Links is null || coverage.Links.Any(link => link is null || link.Goals is null) ||
                    !coverage.Links.Select(link => link.Item).Order().SequenceEqual(chunk.Select(t => t.Id))) throw Invalid();
                foreach (var link in coverage.Links)
                {
                    var topic = topics[link.Item - 1];
                    foreach (var id in link.Goals.Distinct())
                    {
                        if (!allowed.TryGetValue(id, out var target)) throw Invalid();
                        if (target.Lb != "" && topic.Lb != "" && target.Lb != topic.Lb) throw Invalid();
                        unmatched.Remove(link.Item);
                        Attach(official[id - 1], topic.Evidence);
                        if (topic.Lb == "" || target.Lb != "") continue;
                        if (!inferredBlocks.TryGetValue(id, out var blocks)) inferredBlocks[id] = blocks = [];
                        blocks.Add(topic.Lb);
                    }
                }
                done += chunk.Count;
            }
        }
        foreach (var (id, blocks) in inferredBlocks)
            if (blocks.Count == 1) official[id - 1] = official[id - 1] with { Lb = blocks.Single(), Origin = LbOrigin.Suggested };
        // A passage is a gap only after it has been compared with every set of official objectives.
        return topics.Where(t => unmatched.Contains(t.Id)).ToList();
    }

    private const string CompleteInstructions = """
        The supplied items are the remaining uncovered course material after checking all official objectives.
        Derive the smallest sensible set of concrete, assessable learning goals from these items only.
        Group related tasks and theory under one skill. Do not make a separate goal per page or example.
        Use short German keyword phrases with Swiss spelling, ideally 2 to 6 words and at most 90 characters.
        Use a precise verb where useful. Do not include sources, numbering, LB prefix, markdown or prose in labels.
        Reuse the exact label of an existing goal if the same skill occurs again. Never manufacture a duplicate.
        Use only the supplied LB codes. Preserve each item's explicit LB. For ambiguous items use "".
        If blocks is empty all lb values must be "". Associate every supplied item ID at least once.
        """;

    private async Task Complete(List<Topic> gaps, List<LearningGoal> results, CancellationToken cancel)
    {
        int done = 0;
        foreach (var chunk in Pack(gaps, Size, 24_000, 80))
        {
            cancel.ThrowIfCancellationRequested();
            progress.Report(new(official.Count == 0 ? "Lernziele ableiten" : "Offene Lernziele ergänzen", done, gaps.Count));
            var items = chunk.ToDictionary(t => t.Id);
            var covered = new HashSet<int>();
            var blocks = chunk.Select(item => item.Lb).Where(lb => lb.Length > 0).ToHashSet();
            var labels = results.Where(g => g.Lb.Length == 0 || blocks.Contains(g.Lb))
                .Select(goal => new { goal.Lb, goal.Label }).TakeLast(240);
            var response = await model.Ask<Supplements>("complete_learning_goals", CompleteInstructions, CompleteSchema,
                [GoalInput.From(new { blocks, existing = labels, items = chunk.Select(Describe) })], cancel);
            if (response.Goals is null) throw Invalid();
            foreach (var proposal in response.Goals)
            {
                if (proposal is not { Lb: not null, Items.Length: > 0 }) throw Invalid();
                string label = Label(proposal.Label);
                var related = proposal.Items.Distinct().Select(id => items.GetValueOrDefault(id) ?? throw Invalid()).ToList();
                var fixedLb = related.Select(t => t.Lb).Where(lb => lb.Length != 0).Distinct().ToArray();
                if (fixedLb.Length > 1) throw Invalid();
                string lb = fixedLb.SingleOrDefault() ?? "";
                var existing = results.FirstOrDefault(goal => goal.Lb == lb &&
                    LearningBlocks.Key(goal.Label) == LearningBlocks.Key(label));
                if (existing is null) results.Add(existing = new LearningGoal(lb, label, []));
                foreach (var item in related)
                {
                    covered.Add(item.Id);
                    Attach(existing, item.Evidence);
                }
            }
            if (!covered.SetEquals(items.Keys)) throw Invalid();
            done += chunk.Count;
        }
    }

    private const string AllocationInstructions = """
        Group the supplied learning objectives by the actual assessments (LB) for this entire course.
        Each block includes its code and short excerpts from the assessment overview or headings.
        The overview may be many pages away or in another PDF. Use what each assessment actually tests.
        Match the competence in each objective, using its official wording before supporting examples.
        If assessments distinguish theory and practice, explaining a concept is theory, while carrying out
        a task is practice. For a mixed goal choose the primary performance the student must demonstrate.
        Never map by number or sequence. Other courses may distinguish topics instead of exam formats.
        For each item return its id exactly once with the best supported code from blocks. Only use ""
        if the course gives no reasonable basis to choose. Do not create, rewrite or omit objectives.
        """;

    private async Task AssignAssessments(LearningPlan? previous, List<LearningGoal> goals, CancellationToken cancel)
    {
        if (assessments.Count == 0) return;
        var codes = assessments.Codes.ToHashSet();
        // A correction belongs to that source objective, not to a potentially repeated keyword label.
        var corrections = previous?.Objectives.Where(goal => !goal.Personal && goal.Origin == LbOrigin.Manual && codes.Contains(goal.Lb))
            .GroupBy(g => g.Evidence[0]).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single());
        var pending = new List<int>();
        for (int i = 0; i < goals.Count; i++)
        {
            var goal = goals[i];
            if (corrections != null && corrections.TryGetValue(goal.Evidence[0], out var saved) &&
                (goal.IsOfficial || LearningBlocks.Key(saved.OriginalLabel ?? saved.Label) == LearningBlocks.Key(goal.Label)))
                goals[i] = goal with { Lb = saved.Lb, Origin = LbOrigin.Manual };
            else if (goal.Lb.Length == 0)
            {
                if (codes.Count == 1) goals[i] = goal with { Lb = codes.Single(), Origin = LbOrigin.Suggested };
                else pending.Add(i + 1);
            }
        }

        if (pending.Count == 0) return;
        var schema = Obj(("assignments", Many(Obj(("id", Number), ("lb",
            new { type = "string", @enum = codes.Append("").ToArray() })))));
        int done = 0;
        foreach (var ids in pending.Chunk(40))
        {
            cancel.ThrowIfCancellationRequested();
            progress.Report(new("Lernziele nach LB ordnen", done, pending.Count));
            var items = ids.Select(id =>
            {
                var goal = goals[id - 1];
                var context = goal.Evidence.DistinctBy(link => link.Kind).Select(link => new
                {
                    link.Kind, link.Source.Page, quote = link.Quote[..Math.Min(link.Quote.Length, 300)]
                });
                return new { id, goal.Label, context };
            });
            var payload = GoalInput.From(new { blocks = assessments.Descriptions, items });
            var response = await model.Ask<Allocation>("assign_assessments", AllocationInstructions, schema,
                [payload], cancel);
            if (response.Assignments is null || response.Assignments.Any(a => a?.Lb is null) ||
                !response.Assignments.Select(a => a.Id).Order().SequenceEqual(ids)) throw Invalid();
            foreach (var answer in response.Assignments)
            {
                var goal = goals[answer.Id - 1];
                string code = codes.Contains(answer.Lb) ? answer.Lb : assessments.Suggest(goal);
                if (code != "") goals[answer.Id - 1] = goal with { Lb = code, Origin = LbOrigin.Suggested };
            }
            done += ids.Length;
        }
    }

    private static int Size(Topic topic) => topic.Label.Length + topic.Evidence.Quote.Length + 80;
    private static object Describe(Topic t) => new { t.Id, t.Lb, t.Label, t.Evidence.Kind, t.Evidence.Quote };

    private static IEnumerable<List<T>> Pack<T>(IEnumerable<T> input, Func<T, int> size, int maximum, int count)
    {
        var list = new List<T>();
        int length = 0;
        foreach (var value in input)
        {
            int next = size(value);
            if (list.Count > 0 && (next + length > maximum || list.Count >= count))
            {
                yield return list;
                list = [];
                length = 0;
            }
            list.Add(value);
            length += next;
        }
        if (list.Count > 0) yield return list;
    }

    private static object Obj(params (string Key, object Value)[] fields) => new
    {
        type = "object", additionalProperties = false,
        required = fields.Select(f => f.Key).ToArray(),
        properties = fields.ToDictionary(f => f.Key, f => f.Value)
    };
    private static object Many(object items) => new { type = "array", items };
    private static readonly object Number = new { type = "integer" };
    private static readonly object Word = new { type = "string" };
    private static readonly object Entry = Obj(
        ("kind", new { type = "string", @enum = new[] { "official", "task", "text" } }),
        ("lb", Word), ("label", Word), ("quote", Word));
    private static readonly object ScanSchema = Obj(("parts", Many(Obj(
        ("part", Number), ("markers", Many(Word)), ("findings", Many(Entry))))));
    private static readonly object LinkSchema = Obj(("links", Many(Obj(("item", Number), ("goals", Many(Number))))));
    private static readonly object CompleteSchema = Obj(("goals", Many(Obj(
        ("lb", Word), ("label", Word), ("items", Many(Number))))));
}
