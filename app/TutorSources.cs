using System.Text.Json;
using System.Text.RegularExpressions;

namespace NurFurDich;

// A new set of numbered passages is built for each question. No model, profile,
// attachment or earlier message can grant permission for a later turn.
internal sealed partial class TutorSources
{
    [GeneratedRegex("""
        ^(?:
              /(?:wissen|general)(?=\s|:|$)
            | (?:bitte\s+)? (?:
                  (?:nutze|benutze|verwende|nimm)\s+(?:dafür\s+)?(?:bitte\s+)?(?:auch\s+)?(?:dein\s+)?allgemeinwissen
                | du\s+darfst\s+(?:dafür\s+)?(?:auch\s+)?(?:dein\s+)?allgemeinwissen\s+(?:nutzen|benutzen|verwenden)
                | (?:please\s+)?(?:use|include)\s+(?:your\s+)?general\s+knowledge
              ) (?=[.!:,]\s|[.!:]?$|\s+(?:für|um|und|to|for)\s)
        )
        """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex Permission();

    [GeneratedRegex(@"\b(?:nicht|nie|niemals|keinesfalls|kein(?:e|em|en|er|es)?|ohne|ausschliesslich|ausschließlich|never|not|no|don['’]t|without)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Restriction();

    internal static string SearchText(string question) => Permission().Replace(question.TrimStart(), "", 1);

    internal static bool AllowsGeneral(string question)
    {
        string text = question.TrimStart();
        var permission = Permission().Match(text);
        if (!permission.Success) return false;
        // A command is explicit. For prose, check the entire instruction first:
        // "Nutze dein Allgemeinwissen für diese Frage nicht" is a refusal.
        if (text.StartsWith('/')) return true;
        var tail = text.AsSpan(permission.Length);
        int end = tail.IndexOfAny(".!?:\r\n");
        return !Restriction().IsMatch(end < 0 ? tail : tail[..end]);
    }

    internal static string? Requirement(Workspace item, bool sharing, bool english)
    {
        if (!item.Materials.Any(m => m.IsPdf))
            return english ? "Add a PDF to this workspace first." : "Füge diesem Arbeitsbereich zuerst ein PDF hinzu.";
        if (!sharing)
            return english ? "Enable document source search in Settings." : "Aktiviere die Quellensuche unter «Quellen» oder in den Einstellungen.";
        return null;
    }

    internal static string NoEvidence(bool english) => english
        ? "I couldn't verify this in the PDFs. Can you specify a page or a keyword?"
        : "Dafür finde ich in den PDFs keinen ausreichenden Beleg. Kannst du eine Seite oder ein Stichwort nennen?";

    internal readonly List<(SourceRef Source, string Name, string Excerpt)> Passages = [];
    internal static TutorSources Conversation() => new() { IsConversation = true };
    internal bool IsConversation { get; private init; }
    internal bool GeneralAllowed { get; private init; }
    internal string? CourseIndex { get; private set; }
    internal bool HasText { get; private set; }
    internal bool Incomplete { get; private set; }

    internal object[] Numbered() => Passages.Select((p, i) =>
        (object)new { number = i + 1, page = p.Source.Page, excerpt = p.Excerpt }).ToArray();

    internal static async Task<TutorSources> Read(StudyStore store, Workspace item, string question,
        IReadOnlyList<ChatMessage>? history, CancellationToken cancel, LearningGoal? exercise = null)
    {
        cancel.ThrowIfCancellationRequested();
        var result = new TutorSources { GeneralAllowed = exercise == null && AllowsGeneral(question) };
        var settings = store.Data.Api;
        if (Requirement(item, settings.ShareSources, store.Data.Language == AppLanguage.English) is { } reason)
        {
            if (!result.GeneralAllowed) throw new InvalidOperationException(reason);
            return result;
        }

        // Run a full local pass even when the course index already has a matching goal.
        // The cloud receives only selected excerpts and no file paths or material IDs.
        await Task.Run(async () =>
        {
            var search = Documents.ResolveSearch(question, exercise == null ? history : null);
            if (exercise == null)
                result.CourseIndex = GoalContext.ForQuestion(item, search.Query, result.Add);
            else
                foreach (var link in exercise.Evidence.OrderBy(e => e.Kind == "official" ? 0 : 1))
                {
                    var doc = item.Materials.FirstOrDefault(m => m.Id == link.Source.MaterialId && m.IsPdf);
                    if (doc != null && link.Source.Page >= 1 && link.Source.Page <= doc.Pages.Count)
                        result.Add(doc, link.Source.Page, link.Quote);
                }
            var pages = await PdfText.Read(store, item, cancel);
            result.HasText = pages.Count > 0;
            result.Incomplete = pages.Count < item.Materials.Where(m => m.IsPdf).Sum(m => m.Pages.Count);
            Documents.SelectPassages(pages, search,
                result.Passages, cancel, result.CourseIndex != null);
        }, cancel);
        cancel.ThrowIfCancellationRequested();
        return result;
    }

    private int? Add(Material doc, int page, string excerpt)
    {
        if (!doc.IsPdf || string.IsNullOrWhiteSpace(excerpt) ||
            !doc.Pages[page-1].Contains(excerpt, StringComparison.Ordinal)) return null;
        var source = new SourceRef(doc.Id, page);
        int existing = Passages.FindIndex(p => p.Source == source && p.Excerpt.Contains(excerpt, StringComparison.Ordinal));
        if (existing >= 0) return existing + 1;
        if (Passages.Count >= 8) return null;
        int end = Math.Min(1400, excerpt.Length);
        if (char.IsHighSurrogate(excerpt[end-1])) end--;
        Passages.Add((source, doc.Name, excerpt[..end]));
        return Passages.Count;
    }

    internal sealed record Evidence(int Source, string Quote);
    internal static readonly object EvidenceSchema = new
    {
        type = "array", items = new
        {
            type = "object", additionalProperties = false, required = new[] { "source", "quote" },
            properties = new { source = new { type = "integer" }, quote = new { type = "string" } }
        }
    };

    // Validate the actual passage sent in this request, not just an integer within range.
    internal bool Matches(Evidence[]? evidence)
    {
        if (evidence is not { Length: > 0 }) return false;
        foreach (var proof in evidence)
        {
            if (proof is null || proof.Source < 1 || proof.Source > Passages.Count ||
                string.IsNullOrWhiteSpace(proof.Quote)) return false;
            string passage = Normalise(Passages[proof.Source-1].Excerpt);
            string quote = Normalise(proof.Quote);
            if (quote.Length < Math.Min(12, passage.Length) || !quote.Any(char.IsLetterOrDigit) ||
                !passage.Contains(quote, StringComparison.Ordinal)) return false;
        }
        return true;

        static string Normalise(string text) => Regex.Replace(text.Trim(), @"\s+", " ");
    }

    private sealed record Section(string Text, bool? General, Evidence[] Evidence);
    private sealed record Draft(Section[] Sections, MemoryHint? Memory);
    internal static readonly object ReplySchema = new
    {
        type = "object", additionalProperties = false, required = new[] { "sections" },
        properties = new
        {
            sections = new
            {
                type = "array", items = new
                {
                    type = "object", additionalProperties = false, required = new[] { "text", "general", "evidence" },
                    properties = new { text = new { type = "string" }, general = new { type = "boolean" }, evidence = EvidenceSchema }
                }
            }
        }
    };

    internal TutorReply Validate(string raw, bool english)
    {
        var unavailable = new TutorReply(IsConversation
            ? (english ? "What would you like to do next?" : "Was möchtest du als Nächstes machen?")
            : NoEvidence(english), []);
        Draft? draft;
        try { draft = JsonSerializer.Deserialize<Draft>(raw, OpenAi.GoalJson); }
        catch (JsonException) { return unavailable; }
        if (draft?.Sections is not { Length: > 0 } sections) return unavailable;
        bool general = false;
        var references = new List<SourceRef>();
        foreach (var section in sections)
        {
            if (section?.General is null || string.IsNullOrWhiteSpace(section.Text) || section.Evidence is null)
                return unavailable;
            if (IsConversation)
            {
                if (section.General.Value || section.Evidence.Length != 0) return unavailable;
                continue;
            }
            if (section.General.Value || section.Evidence.Length == 0)
            {
                if (!GeneralAllowed) return unavailable;
                general = true;
            }
            if (section.Evidence.Length == 0) continue;
            if (!Matches(section.Evidence)) return unavailable;
            foreach (var proof in section.Evidence)
            {
                var source = Passages[proof.Source-1].Source;
                if (!references.Contains(source)) references.Add(source);
            }
        }
        // The course index and its page references stay private for objective questions.
        return new TutorReply(string.Join("\n\n", sections.Select(s => s.Text.Trim())),
            CourseIndex == null ? references : [], draft.Memory, general);
    }
}
