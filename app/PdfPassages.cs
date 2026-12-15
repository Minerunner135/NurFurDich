using System.Text.RegularExpressions;

namespace NurFurDich;

internal static partial class Documents
{
    [GeneratedRegex(@"\b(?:seite|page|s\.)\s*(\d{1,4})\b", RegexOptions.IgnoreCase)]
    private static partial Regex PageRequest();

    [GeneratedRegex(@"\b(?:übersicht|überblick|zusammenfassung|zusammenfassen|zusammen|quiz|frag mich|prüfe mich|summary|summari[sz]e|overview|test me)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OverviewRequest();

    internal static void SelectPassages(List<PdfText> pages, TutorSearch search,
        List<(SourceRef Source, string Name, string Excerpt)> results, CancellationToken cancel, bool hasIndex)
    {
        if (pages.Count == 0) return;
        var (question, cited) = search;
        int.TryParse(PageRequest().Match(question).Groups[1].Value, out int requestedPage);
        var terms = SearchTerms(question);
        bool overview = requestedPage == 0 && OverviewRequest().IsMatch(question) && terms.All(OverviewWords.Contains);
        var frequency = new int[terms.Length];
        var matches = new List<(PdfText Page, (int Term, int Index)[] Hits, bool Cited)>();
        foreach (var page in pages)
        {
            cancel.ThrowIfCancellationRequested();
            if (overview || requestedPage > 0 && page.Page != requestedPage) continue;
            var hits = terms.Select((term, i) => (Term: i, Index: FindTerm(page.Text, term)))
                .Where(hit => hit.Index >= 0).ToArray();
            foreach (var hit in hits) frequency[hit.Term]++;
            bool reused = cited.Contains(new SourceRef(page.Document.Id, page.Page));
            if (requestedPage > 0 || hits.Length > 0 || reused)
                matches.Add((page, hits, reused));
        }

        // Keep evidence scoped to the identified learning block, especially on pages
        // shared between multiple assessments. The full local search still ran above.
        if (hasIndex && results.Count > 0 && requestedPage == 0 &&
            (LearningBlocks.In(question).Any() || question.Contains("Lernziel", StringComparison.OrdinalIgnoreCase))) return;

        // A topic-specific summary still needs a match. Only a general overview
        // samples the entire range, including its last page.
        if (overview)
        {
            int room = 12000 - results.Sum(p => p.Excerpt.Length);
            if (room <= 0) return;
            if (pages.Count <= 48 && pages.Sum(p => (long)p.Text.Length) <= room)
            {
                foreach (var page in pages) Add(page, [], page.Text.Length, whole: true);
                return;
            }
            int count = Math.Min(Math.Clamp(room / 700, 1, 16), pages.Count);
            for (int i = 0; i < count; i++)
            {
                int index = (int)Math.Round(i * (pages.Count - 1.0) / Math.Max(1, count-1));
                Add(pages[index], [], room/count);
            }
            return;
        }

        // Common headings must not push a rare term off the end of an excerpt.
        // Give terms that appear on fewer pages more weight, then centre the
        // passage on the most specific term on that page.
        var weights = frequency.Select(n => 1 + Math.Log((pages.Count + 1d) / (n + 1d))).ToArray();
        foreach (var match in matches.OrderByDescending(m => m.Cited).ThenByDescending(m =>
                m.Hits.Sum(hit => weights[hit.Term] * (hit.Index < 100 ? 1.1 : 1))))
        {
            if (results.Count >= 8) break;
            var focus = match.Hits.Length == 0 ? Array.Empty<string>() :
                new[] { terms[match.Hits.MinBy(hit => frequency[hit.Term]).Term] };
            Add(match.Page, focus, 1800);
        }

        void Add(PdfText page, string[] focus, int limit, bool whole = false)
        {
            var reference = new SourceRef(page.Document.Id, page.Page);
            if (results.Any(p => p.Source == reference)) return;
            var excerpt = whole ? page.Text : ExtractSnippet(page.Text, focus);
            if (excerpt.Length > limit) excerpt = excerpt[..(char.IsHighSurrogate(excerpt[limit-1]) ? limit-1 : limit)];
            if (!string.IsNullOrWhiteSpace(excerpt)) results.Add((reference, page.Document.Name, excerpt));
        }
    }

    private static readonly HashSet<string> PromptWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "über","mich","macht","heisst","bedeutet","gibt","welcher","welchem","einem","einer","noch","einmal",
        "genauer","dazu","nochmal","nochmals","einfacher","kürzer","mehr","warum","wieso","daraus","erläutere",
        "general","allgemeinwissen","does","please","tell","me","my","your","more","that","again","it","simpler"
    };

    private static readonly HashSet<string> OverviewWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "wichtigsten","punkte","wichtigste","alle","allen","gesamten","gesamte","ganze","ganzen","inhalt",
        "frag","ab","stell","jeweils","warte","antwort","prüfe","zusammenfassen","quiz","kurze","kurz","fass",
        "übersicht","dokument","text","buch","lehrmittel","ask","one","at","time","wait","document","book",
        "all","points","key","main","important","me","test","entire","everything","materials","documents"
    };
}
