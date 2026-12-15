using System.Text.RegularExpressions;

namespace NurFurDich;

// A citation on a goal stays local. Text anchors point into the saved page. A scan
// keeps the transcription instead, since there is no dependable text offset.
internal sealed record GoalEvidence(SourceRef Source, string Kind, string Quote, int Offset);
internal enum LbOrigin { Document, Suggested, Manual }
internal sealed record AssessmentBlock(string Code, string Kind);
internal sealed record LearningGoal(string Lb, string Label, List<GoalEvidence> Evidence, LbOrigin Origin = LbOrigin.Document)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public bool Personal { get; init; }
    public string? OriginalLabel { get; init; }
    internal bool IsOfficial => Evidence.Any(link => link.Kind == "official");
}

internal sealed record LearningPlan(List<Guid> Documents, List<LearningGoal> Objectives, bool NeedsUpdate = false,
    List<AssessmentBlock>? Blocks = null)
{
    internal bool Current(Workspace workspace) =>
        !NeedsUpdate && Documents.Count == workspace.Materials.Count &&
        Documents.ToHashSet().SetEquals(workspace.Materials.Select(m => m.Id));

    internal bool IsValid(Workspace workspace)
    {
        if (Documents is null || Objectives is null || Documents.Distinct().Count() != Documents.Count) return false;
        if (Blocks is not null && (Blocks.Any(b => b is not { Code.Length: > 0, Kind: "" or "Theorie" or "Praxis" } ||
                LearningBlocks.Code(b.Code) != b.Code) || Blocks.Select(b => b.Code).Distinct().Count() != Blocks.Count)) return false;
        var available = workspace.Materials.ToDictionary(m => m.Id);
        if (Documents.Any(id => !available.ContainsKey(id))) return false;
        var included = Documents.ToHashSet();
        var seen = new HashSet<Guid>();
        return Objectives.All(goal => goal is { Lb: not null, Label: { Length: > 0 and <= 90 }, Evidence: not null } &&
            goal.Id != Guid.Empty && seen.Add(goal.Id) && !string.IsNullOrWhiteSpace(goal.Label) &&
            (goal.OriginalLabel is null or { Length: > 0 and <= 90 }) &&
            (goal.Personal ? goal.Evidence.Count == 0 && goal.Origin == LbOrigin.Manual : goal.Evidence.Count > 0) &&
            Enum.IsDefined(goal.Origin) && (goal.Lb.Length == 0 || LearningBlocks.Code(goal.Lb) == goal.Lb &&
                (Blocks is null || Blocks.Any(b => b.Code == goal.Lb))) &&
            goal.Evidence.All(link => link is { Source: not null, Quote.Length: > 0 and <= 3000, Kind: "official" or "task" or "text" } &&
                included.Contains(link.Source.MaterialId) && link.Source.Page >= 1 &&
                link.Source.Page <= available[link.Source.MaterialId].Pages.Count &&
                Anchored(link, available[link.Source.MaterialId])));

        static bool Anchored(GoalEvidence link, Material material)
        {
            var page = material.Pages[link.Source.Page - 1];
            if (link.Offset == -1)
                return string.IsNullOrWhiteSpace(page) || material.VisualPages is null || material.VisualPages.Contains(link.Source.Page);
            return link.Offset >= 0 && link.Offset <= page.Length - link.Quote.Length &&
                page.AsSpan(link.Offset, link.Quote.Length).SequenceEqual(link.Quote);
        }
    }

    internal LearningPlan? Without(Guid id)
    {
        if (!Documents.Contains(id)) return this;
        var remaining = Documents.Where(doc => doc != id).ToList();
        if (remaining.Count == 0 && !Objectives.Any(g => g.Personal)) return null;
        var updated = new List<LearningGoal>();
        foreach (var goal in Objectives)
        {
            if (goal.Personal)
            {
                updated.Add(remaining.Count == 0 ? goal with { Lb = "" } : goal);
                continue;
            }
            var links = goal.Evidence.Where(link => link.Source.MaterialId != id).ToList();
            if (links.Count == 0 || goal.IsOfficial && !links.Any(link => link.Kind == "official")) continue;
            updated.Add(goal with { Evidence = links });
        }
        return new(remaining, updated, remaining.Count > 0, remaining.Count == 0 ? [] : Blocks);
    }

    internal LearningPlan Remap(Dictionary<Guid, Guid> ids) => new(
        Documents.Select(id => ids[id]).ToList(),
        Objectives.Select(goal => goal with
        {
            Evidence = goal.Evidence.Select(link => link with
            {
                Source = link.Source with { MaterialId = ids[link.Source.MaterialId] }
            }).ToList()
        }).ToList(), NeedsUpdate, Blocks);

    internal IEnumerable<IGrouping<string, LearningGoal>> Groups() => Objectives
        .GroupBy(goal => goal.Lb)
        .OrderBy(group => LearningBlocks.SortKey(group.Key), StringComparer.Ordinal);
}

internal static partial class LearningBlocks
{
    // Only names actually present in the course materials may become section headings.
    [GeneratedRegex(@"(?<![\p{L}])(?:LB|Leistungsbeurteilung|Leistungsnachweis|Lernbereich|Lernblock)(?:[\s_.:#-]*(?:Nr\.?\s*)?(\d{1,4}(?:\.\d{1,3})?[a-z]?)|[ _.:#-]+([a-z]))(?![\p{L}\d])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Marker();

    internal static IEnumerable<(string Code, int Start, int End)> Markers(string text)
    {
        foreach (Match match in Marker().Matches(text))
        {
            var number = (match.Groups[1].Success ? match.Groups[1] : match.Groups[2]).Value.ToUpperInvariant();
            yield return ("LB " + Regex.Replace(number, @"^0+(?=\d)", ""), match.Index, match.Index + match.Length);
        }
    }

    internal static IEnumerable<string> In(string text) =>
        Markers(text).Select(marker => marker.Code).Distinct(StringComparer.Ordinal);

    internal static string Code(string text) => In(text).FirstOrDefault() ?? "";

    // A page with several assessment columns or rows has no single default.
    // Only use a row if its marker is unambiguous and close to this anchor.
    internal static string RowCode(string page, GoalEvidence link)
    {
        if (link.Offset < 0) return "";
        int left = Math.Max(0, link.Offset - 80);
        int right = Math.Min(page.Length, link.Offset + link.Quote.Length + 80);
        left += page[left..link.Offset].LastIndexOf('\n') + 1;
        int newline = page.IndexOf('\n', link.Offset, right - link.Offset);
        if (newline >= 0) right = newline;
        var codes = In(page[left..right]).ToArray();
        return codes.Length == 1 ? codes[0] : "";
    }

    internal static string SortKey(string code) => code.Length == 0 ? "~" :
        Regex.Replace(code, @"\d+", m => m.Value.PadLeft(5, '0'));

    internal static string Key(string value) => Regex.Replace(value.Normalize().ToLowerInvariant(),
        @"[^\p{L}\p{N}+#]+", " ").Trim();
}
