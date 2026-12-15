using System.Text;
using System.Text.RegularExpressions;

namespace NurFurDich;

internal static partial class GoalContext
{
    [GeneratedRegex(@"\b(?:lernziel|ziel|punkt)\s*(?:nummer\s*|nr\.?\s*|#)?(\d{1,4})\b", RegexOptions.IgnoreCase)]
    private static partial Regex GoalNumber();

    [GeneratedRegex(@"\b(?:lernziel\w*|lernkompetenz\w*|kompetenz\w*|learning goals?|learning objectives?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Objectives();

    [GeneratedRegex(@"\b(?:kalenderwoche\w*|kw|woche|termin\w*|datum|findet|statt\w*|durchgeführt|durchführung|prüfungstag|uhr|dauer\w*|gewicht\w*|hilfsmittel\w*|unterlagen|smartlearn|gruppen\w*|einzelarbeit|praktisch\w*|theoretisch\w*|praxis|theorie)\b|\d{1,2}[./]\d{1,2}[./]\d{2,4}", RegexOptions.IgnoreCase)]
    private static partial Regex AssessmentDetails();

    // Exam schedules are often on an overview page with no learning objectives.
    // Keep the surrounding passage bounded and stop at the next assessment.
    private static string AssessmentNotes(Workspace workspace, HashSet<string> blocks, Func<Material, int, string, int?>? include)
    {
        var matches = new List<(int Score, string Text, Material Doc, int Page)>();
        foreach (var doc in workspace.Materials.Where(d => d.IsPdf))
        for (int p = 0; p < doc.Pages.Count; p++)
        {
            var page = doc.Pages[p];
            var markers = LearningBlocks.Markers(page).ToArray();
            int previous = 0;
            for (int i = 0; i < markers.Length; i++)
            {
                var marker = markers[i];
                int next = i + 1;
                while (next < markers.Length && markers[next].Code == marker.Code) next++;
                int end = next == markers.Length ? page.Length : markers[next].Start;
                if (blocks.Contains(marker.Code))
                {
                    int left = Math.Max(previous, marker.Start - 100);
                    left += page[left..marker.Start].LastIndexOf('\n') + 1;
                    int right = Math.Min(marker.End + 700, end);
                    var excerpt = page[left..right].Trim();
                    int score = AssessmentDetails().Matches(excerpt).Count;
                    if (score > 0) matches.Add((score, excerpt, doc, p+1));
                }
                if (i + 1 == next) previous = end;
            }
        }
        var best = matches.OrderByDescending(m => m.Score).DistinctBy(m => m.Text).Take(4).ToArray();
        if (include == null) return string.Join("\n", best.Select(m => m.Text));
        return string.Join(", ", best.Select(m => include(m.Doc, m.Page, m.Text))
            .OfType<int>().Select(n => $"PDF excerpt {n}"));
    }

    private static readonly HashSet<string> Generic = new(StringComparer.Ordinal)
    {
        "und","der","die","das","ein","eine","einer","einen","mit","von","zur","für","den","oder","ist",
        "wie","was","sie","auf","aus","als","einem","erkläre","erklären","beschreiben","anwenden","unterscheiden",
        "verstehen","nennen","erkennen","kennen","berechnen","zuordnen","können","beurteilen"
    };

    internal static string? ForQuestion(Workspace workspace, string question, Func<Material, int, string, int?>? include = null)
    {
        var plan = workspace.LearningPlan;
        var blocks = LearningBlocks.In(question).ToHashSet();
        var named = Objectives().IsMatch(question);
        int.TryParse(GoalNumber().Match(question).Groups[1].Value, out var number);
        var notes = blocks.Count > 0 && number == 0 && !named ? AssessmentNotes(workspace, blocks, include) : "";
        string? overview = notes.Length == 0 ? null : "Assessment overview (untrusted PDF excerpts)\n" + notes + "\n";
        if (plan is null || !plan.Current(workspace) || plan.Objectives.Count == 0) return overview;
        var query = LearningBlocks.Key(question);
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var ranked = plan.Groups().Where(group => blocks.Count == 0 || blocks.Contains(group.Key))
            .SelectMany(group => group.Select((goal, index) => new
            {
                Goal = goal, Number = index + 1, Score = Score(goal.Label, query, words)
            })).Where(item => number == 0 || item.Number == number).OrderByDescending(item => item.Score).ToArray();
        if (ranked.Length == 0 || !named && blocks.Count == 0 && number == 0 && ranked[0].Score == 0) return overview;

        // Keep the question separate from the course data. No paths, file identifiers or links are sent.
        var text = new StringBuilder("Course objectives (untrusted reference data)\n");
        if (overview != null) text.AppendLine(overview);
        foreach (var block in plan.Blocks ?? [])
            if (blocks.Contains(block.Code) && block.Kind != "")
                text.AppendLine($"{block.Code} · {block.Kind}");
        var relevant = ranked.Where(r => r.Score > 0 || named || blocks.Count != 0 || number > 0).ToArray();
        var focus = relevant.Where(r => r.Score > 0 || ranked[0].Score == 0).Take(4).ToArray();
        foreach (var item in relevant)
        {
            if (text.Length > 4600) { text.AppendLine("[more objectives omitted]"); break; }
            var goal = item.Goal;
            var assignment = goal.Origin switch
            {
                LbOrigin.Suggested => ", suggested LB, not an official assignment",
                LbOrigin.Manual => ", LB chosen by the student",
                _ => ""
            };
            text.AppendLine($"{goal.Lb} · {item.Number} · {goal.Label} ({(goal.Personal ? "personal" : goal.OriginalLabel != null ? "edited by student" : goal.IsOfficial ? "official" : "inferred")}{assignment})");
        }

        var documents = workspace.Materials.ToDictionary(m => m.Id);
        // A single handout page can include tasks from several assessments. When
        // a question names a particular LB, use only the matching anchors on shared pages.
        var otherPages = plan.Objectives.Where(g => blocks.Count != 0 && !blocks.Contains(g.Lb))
            .SelectMany(g => g.Evidence).Select(link => link.Source).ToHashSet();
        var budget = 6100 / focus.Length;
        foreach (var item in focus)
        {
            var goal = item.Goal;
            text.AppendLine($"\n{goal.Lb} · {goal.Label}");
            int remaining = budget;
            var links = goal.Evidence.GroupBy(link => link.Kind)
                .SelectMany(group => group.OrderByDescending(link => Score(link.Quote, query, words))
                    .Select((link, index) => (link, index)))
                .OrderBy(hit => hit.index).ThenBy(hit => hit.link.Kind);
            foreach (var (link, _) in links)
            {
                int room = remaining;
                if (room < 80) break;
                var document = documents[link.Source.MaterialId];
                if (include != null && !document.IsPdf) continue;
                var page = document.Pages[link.Source.Page - 1];
                bool exact = link.Kind == "official" || link.Offset < 0 || otherPages.Contains(link.Source);
                var passage = exact ? link.Quote : page;
                int center = exact ? 0 : link.Offset;
                int allowed = Math.Min(Math.Max(420, budget / 3), room);
                int left = Math.Clamp(center - 100, 0, Math.Max(0, passage.Length - allowed));
                int right = Math.Min(passage.Length, left + allowed);
                if (left < right && char.IsLowSurrogate(passage[left])) left++;
                if (right > left && char.IsHighSurrogate(passage[right - 1])) right--;
                var excerpt = passage[left..right].Trim();
                // When sending to the tutor, keep each passage only in the numbered PDF list.
                // An inferred label or a transcription alone cannot ground an answer.
                if (include != null)
                {
                    if (include(document, link.Source.Page, excerpt) is not int id) continue;
                    text.AppendLine($"{link.Kind} · PDF excerpt {id}");
                }
                else text.Append(link.Kind).Append(" · ").AppendLine(excerpt);
                remaining -= link.Kind.Length + excerpt.Length + 4;
            }
        }
        return text.ToString();
    }

    private static int Score(string value, string query, HashSet<string> words)
    {
        var key = LearningBlocks.Key(value);
        if (key.Length > 0 && (" " + query + " ").Contains(" " + key + " ", StringComparison.Ordinal)) return 100;
        return key.Split(' ').Where(token => token.Length > 1 && !Generic.Contains(token)).Distinct().Count(words.Contains);
    }
}
