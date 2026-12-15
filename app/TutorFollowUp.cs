using System.Text.RegularExpressions;

namespace NurFurDich;

internal static partial class Documents
{
    internal sealed record TutorSearch(string Query, HashSet<SourceRef> Cited);

    // A style request can refer back through several retries. Stop at the first
    // actual question, even if it had no answer. Never search assistant prose.
    internal static TutorSearch ResolveSearch(string question, IReadOnlyList<ChatMessage>? history)
    {
        var query = TutorDialogue.WithoutGreeting(TutorSources.SearchText(question));
        var cited = new HashSet<SourceRef>();
        if (history == null || !(IsRephrasing(query) || TutorDialogue.ClarifiesMiss(question, history))) return new(query, cited);

        for (int i = history.Count - 1; i >= Math.Max(0, history.Count - OpenAi.HistoryLimit); i--)
        {
            var message = history[i];
            if (message.Role is "Tutor" or "Assistant" or "assistant")
            {
                if (cited.Count == 0) cited.UnionWith(message.Sources);
                continue;
            }
            if (message.Role is not ("Du" or "You" or "user")) break;
            var previous = TutorDialogue.WithoutGreeting(TutorSources.SearchText(message.Text));
            if (!IsRephrasing(previous)) return new(previous, cited);
        }
        return new(query, cited);
    }

    internal static bool IsRephrasing(string text)
    {
        if (!Words().IsMatch(text) || PageRequest().IsMatch(text) ||
            text.Contains("Lernziel", StringComparison.OrdinalIgnoreCase)) return false;

        // "Fass das zusammen" refers to the answer. A document summary or
        // a summary with an explicit new subject starts its own search.
        if (OverviewRequest().IsMatch(text))
            return Recap().IsMatch(text);
        return SearchTerms(text).Length == 0;
    }

    [GeneratedRegex(@"^\s*(?:(?:bitte|kannst du|könntest du)\s+)*(?:fasse?\s+)?(?:mir\s+)?(?:das|es|diese antwort|deine antwort)\s+(?:(?:bitte|nochmals?|noch einmal|kurz|knapp|ganz|in stichpunkten)\s+)*(?:zusammen|zusammenfassen)[.!?\s]*$", RegexOptions.IgnoreCase)]
    private static partial Regex Recap();

    // A format can itself be the subject of a question.
    [GeneratedRegex(@"^\s*(?:was\s+(?:ist|isch|sind|bedeutet)|wie\s+funktioniert|what\s+(?:is|are)|how\s+does)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DefinitionRequest();

    // Remove only the phrasing instruction. Any remaining subject still
    // blocks history reuse, e.g. "Formuliere Wolkenbrüche frei um".
    [GeneratedRegex(@"\b(?:als\s+(?:eine\s+)?tabelle|as\s+(?:a\s+)?table|frei\s+um(?:formulieren)?|(?:einfaches|anschauliches|kurzes|praktisches)\s+(?:beispiel|lernbeispiel)|ich\s+verstehe?\s+(?:das|es|dich)?\s*(?:noch\s+)?nicht|(?:als\s+wäre\s+ich|wie|like|am|bin)\s+\d{1,2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex StylePhrase();

    // Only consume a free-form audience or wording after a back-reference.
    // A named topic before that reference remains searchable.
    [GeneratedRegex(@"\b(?:das|es)\s+(?:bitte\s+)?(?:(?:wie\s+)?(?:einem|einer)\s+(?:[\p{L}-]+\s+){0,2}[\p{L}-]+|(?:mit|in)\s+(?:[\p{L}-]+\s+){0,4}worten)(?:\s+(?:erklären|sagen|formulieren|bitte))?[.!?\s]*$", RegexOptions.IgnoreCase)]
    private static partial Regex AudienceOrWording();

    private static string[] SearchTerms(string text)
    {
        bool definition = DefinitionRequest().IsMatch(text);
        var query = definition ? DefinitionRequest().Replace(text, " ") :
            StylePhrase().Replace(AudienceOrWording().Replace(text, " "), " ");
        return Words().Matches(PageRequest().Replace(query, " ")).Select(m => m.Value)
            .Where(t => !CommonTerms.Contains(t) && !PromptWords.Contains(t) && (definition || !StyleWords.Contains(t)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToArray();
    }

    private static readonly HashSet<string> StyleWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "kleinkind","kleinkinder","kind","kinder","kindgerecht","kindlicher","kindersprache","kindergarten",
        "bin","wäre","wär","fünf","jahre","alt","anfänger","einfach","ganz","vereinfacht","leichter","leicht",
        "einfachen","einfacher","simpler","kindgerechter","kinderleicht","leichterer","einfachere","simpel","verständlich","verständlicher","ausführlicher","kurz",
        "erklär","erkläre","erklärst","erklärt","erklärung","sag","sagen","mach","machen","gib","geben",
        "zeig","zeige","schreib","schreibe","schreiben","formuliere","umformulieren","anders","anderen",
        "worten","wiederholen","erneut","weiter","mal","daran","davon","damit","darauf","so",
        "deine","letzte","antwort","nur","jetzt","dann","aber","könntest","würdest","habe","verstanden",
        "nicht","ohne","fachbegriffe","fachwörter","fachsprache","beispiele","weiteres","konkretes",
        "vergleich","analogie","alltagsbeispiel","stichpunkten","stichpunkte","stichworten","stichworte",
        "liste","tabellarisch","sätzen","satz","schritt","punkten","übersetze","übersetzen",
        "sprache","deutsch","englisch","französisch","italienisch","spanisch","schweizerdeutsch",
        "like","as","if","am","five","years","old","toddler","child","eli5","using","kid","kids","simple","easier",
        "make","give","show","example","examples","analogy","another","words","rephrase","rewrite",
        "bullet","points","bullets","list","shorter","short","briefly","plain","language",
        "translate","into","english","german","french","italian","spanish","continue","further"
    };
}
