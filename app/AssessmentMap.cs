using System.IO;
using System.Text.RegularExpressions;

namespace NurFurDich;

// An assessment overview can be in a different PDF from every objective.
// Keep short, verbatim excerpts for the assignment pass only. The saved plan
// needs just the verified codes, optional formats and origin of each assignment.
internal sealed partial class AssessmentMap
{
    private sealed class Entry
    {
        public HashSet<string> Formats { get; } = [];
        public List<string> Excerpts { get; } = [];
        public string Kind => Formats.Count == 1 ? Formats.Single() : "";
    }

    private readonly Dictionary<string, Entry> entries = [];
    internal int Count => entries.Count;
    internal IEnumerable<string> Codes => entries.Keys;
    internal List<AssessmentBlock> Blocks => entries
        .OrderBy(pair => LearningBlocks.SortKey(pair.Key), StringComparer.Ordinal)
        .Select(pair => new AssessmentBlock(pair.Key, pair.Value.Kind)).ToList();

    internal IEnumerable<object> Descriptions => Blocks.Select(block => new
    {
        block.Code, block.Kind, excerpts = entries[block.Code].Excerpts
    });

    internal AssessmentMap(Workspace workspace)
    {
        foreach (var material in workspace.Materials)
        {
            Read(Path.GetFileNameWithoutExtension(material.Name).Replace('_', ' '));
            foreach (var page in material.Pages) Read(page);
        }
    }

    [GeneratedRegex(@"\b(?:theorie\w*|theoretisch\w*|wissenstest\w*|wissensprüfung\w*|wissensfragen?|multiple[\s-]*choice|theory|theoretical)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Theory();

    [GeneratedRegex(@"\b(?:praxis\w*|praktisch\w*|handlungsaufgaben?|practical|hands[\s-]*on)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Practice();

    internal static string Format(string description)
    {
        bool theory = Theory().IsMatch(description), practice = Practice().IsMatch(description);
        return theory == practice ? "" : theory ? "Theorie" : "Praxis";
    }

    internal void Read(string text)
    {
        var markers = LearningBlocks.Markers(text).ToArray();
        for (int i = 0; i < markers.Length; i++)
        {
            var (code, start, end) = markers[i];
            if (!entries.TryGetValue(code, out var entry)) entries[code] = entry = new();
            int next = i + 1 < markers.Length ? markers[i + 1].Start : text.Length;
            int previous = i > 0 ? markers[i - 1].End : 0;
            int left = Math.Max(previous, start - 80);
            var prefix = text[left..start];
            left += prefix.LastIndexOf('\n') + 1;
            // In "Theory (LB 2)" the format precedes the code. Do not accidentally
            // read the following row's format as the description of this LB.
            var before = text[left..start].TrimEnd();
            var leading = before.EndsWith('(') || before.EndsWith(':') ? Format(before) : "";
            int stop = Math.Min(next, end + 300);
            if (leading != "")
            {
                start = left;
                int newline = text.IndexOf('\n', end, stop - end);
                if (newline >= 0) stop = newline;
            }
            string excerpt = Regex.Replace(text[start..stop], @"\s+", " ").Trim();
            string kind = leading != "" ? leading : Format(excerpt[..Math.Min(155, excerpt.Length)]);
            if (kind != "") entry.Formats.Add(kind);
            if ((leading == "" && excerpt.Length <= end - start) || entry.Excerpts.Contains(excerpt)) continue;
            if (kind != "") entry.Excerpts.Insert(0, excerpt);
            else entry.Excerpts.Add(excerpt);
            if (entry.Excerpts.Count > 3) entry.Excerpts.RemoveAt(3);
        }
    }

    // These cues are useful only if the course explicitly distinguishes the
    // two formats. Never assume that a specific LB number means theory.
    [GeneratedRegex(@"\b(?:installieren|einrichten|konfigurieren|planen|erstellen|durchführen|implementieren|umsetzen|ausführen|programmieren|bedienen|berechnen|aufbauen|erarbeiten|entwickeln|erproben|testen|anwenden|dokumentieren|fertigen|messen|gestalten|realisieren|beheben|überprüfen|bearbeiten|einsetzen|umwandeln|lösen|zeichnen|aufsetzen|praktisch\w*)\b")]
    private static partial Regex PracticalAction();

    [GeneratedRegex(@"\b(?:wissen|kennen|verstehen|erläutern|beschreiben|erklären|nennen|benennen|aufzählen|begründen|unterscheiden|definieren|darlegen|erkennen|wiedergeben|vergleichen|zuordnen|einordnen|bezeichnungen?|grundlagen|begriffe?|definitionen?|theoretisch\w*)\b")]
    private static partial Regex ConceptualAction();

    internal string Suggest(LearningGoal goal)
    {
        if (Count == 1) return Codes.Single();
        if (Count != 2 || !entries.Values.Any(e => e.Kind == "Theorie") ||
            !entries.Values.Any(e => e.Kind == "Praxis")) return "";
        var wording = LearningBlocks.Key(goal.Label + " " + goal.Evidence.FirstOrDefault(e => e.Kind == "official")?.Quote);
        string kind = PracticalAction().IsMatch(wording) ? "Praxis" :
            ConceptualAction().IsMatch(wording) ? "Theorie" : "";
        return entries.FirstOrDefault(pair => pair.Value.Kind == kind).Key ?? "";
    }

    // Only upgrade unversioned plans. Loading a library or a backup never issues a model request.
    internal static void Upgrade(Workspace workspace)
    {
        if (workspace.LearningPlan is not { Blocks: null } plan || !plan.Current(workspace)) return;
        var map = new AssessmentMap(workspace);
        // Legacy scans may have a transcribed code even if there is no usable page text.
        foreach (var code in plan.Objectives.Select(g => g.Lb).Where(lb => lb != "").Distinct())
            map.Read(code);
        var documents = workspace.Materials.ToDictionary(m => m.Id);
        var pages = new Dictionary<SourceRef, string>();
        string DirectCode(GoalEvidence link)
        {
            var doc = documents[link.Source.MaterialId];
            var page = doc.Pages[link.Source.Page - 1];
            if (!pages.TryGetValue(link.Source, out var code))
            {
                var codes = LearningBlocks.In(page).ToArray();
                if (codes.Length == 0) codes = LearningBlocks.In(Path.GetFileNameWithoutExtension(doc.Name)).ToArray();
                pages[link.Source] = code = codes.Length == 1 ? codes[0] : "";
            }
            if (code.Length > 0) return code;
            var row = LearningBlocks.RowCode(page, link);
            return map.entries.ContainsKey(row) ? row : "";
        }

        LearningGoal Assign(LearningGoal goal)
        {
            if (goal.Lb != "" || map.Count == 0) return goal;
            bool official = goal.IsOfficial;
            var direct = goal.Evidence.Where(e => !official || e.Kind == "official")
                .Select(DirectCode).Where(code => code != "").Distinct().ToArray();
            if (direct.Length == 1) return goal with { Lb = direct[0] };
            var suggestion = map.Suggest(goal);
            return suggestion == "" ? goal : goal with { Lb = suggestion, Origin = LbOrigin.Suggested };
        }

        workspace.LearningPlan = plan with { Blocks = map.Blocks, Objectives = plan.Objectives.Select(Assign).ToList() };
    }
}
