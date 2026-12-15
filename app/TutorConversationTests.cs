using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace NurFurDich;

internal static partial class SmokeTest
{
    private static async Task VerifyTutorConversation(string root)
    {
        const string marker = "SYNTHETIC_PRIVATE_CANARY";
        var store = new StudyStore(Path.Combine(root, "tutor-conversation"));
        var empty = new Workspace { Name = "Empty" };
        var course = new Workspace { Name = "Lesson", Materials =
            [new Material { Name = "HiddenLesson.pdf", Pages = [marker + " Lernstrategie 20 Minuten Tic Tac Toe 5"] }] };
        store.Data.Workspaces.AddRange([empty, course]);
        var settings = store.Data.Api;
        settings.Budget = settings.InputPrice = settings.OutputPrice = 1;
        using var handler = new TestEndpoint();
        using var client = new HttpClient(handler);
        var api = new OpenAi(store, client, () => "test-key");
        var cancel = CancellationToken.None;
        static string Dialogue(string text) => JsonSerializer.Serialize(new
        {
            sections = new[] { new { text, general = false, evidence = Array.Empty<TutorSources.Evidence>() } }
        });

        var uiStore = new StudyStore(Path.Combine(root, "conversation-window"));
        var learner = new Workspace { Name = "Study plan" };
        uiStore.Data.Workspaces.Add(learner);
        uiStore.Data.ActiveWorkspace = learner.Id;
        var uiSettings = uiStore.Data.Api;
        uiSettings.ShareSources = false;
        uiSettings.Budget = uiSettings.InputPrice = uiSettings.OutputPrice = 1;
        uiStore.Save();
        using var endpoint = new TestEndpoint();
        using var uiClient = new HttpClient(endpoint);
        var window = TestWindow(uiStore, new OpenAi(uiStore, uiClient, () => "test-key"));
        window.Show();
        try
        {
            await window.VerifyStrategyConversation(learner, text => endpoint.OverrideReply = Dialogue(text),
                () => endpoint.Calls);
        }
        finally { window.Close(); }

        async Task Turn(Workspace item, List<ChatMessage> history, string prompt, string response)
        {
            int before = handler.Calls;
            handler.OverrideReply = Dialogue(response);
            var reply = await api.Send(item, prompt, cancel, history: history);
            Require(handler.Calls == before + 1 && reply.Text == response &&
                !reply.UsedGeneralKnowledge && reply.Sources.Count == 0,
                $"Conversation required citations or general permission for '{prompt}'.");
            var input = handler.Inputs.Last().GetRawText();
            if (history.Count > 0)
                Require(input.Contains(history[0].Text), $"Missing conversation starter for '{prompt}'.");
            foreach (var value in new[] { marker, "HiddenLesson.pdf", course.Materials[0].Id.ToString() })
                Require(!input.Contains(value) && !handler.LastInstructions.Contains(value),
                    "A conversation exposed unrelated PDF content or metadata.");
            history.Add(new("Du", prompt, []));
            history.Add(new("Tutor", reply.Text, reply.Sources));
        }

        foreach (var (item, share) in new[] { (empty, false), (empty, true), (course, false), (course, true) })
        {
            settings.ShareSources = share;
            store.Data.ActiveWorkspace = item.Id;
            List<ChatMessage> game = [];
            await Turn(item, game, "lass uns tic tac toe spielen", "Du bist X. Wähle ein Feld von 1 bis 9.");
            await Turn(item, game, "5", "Dein X steht in der Mitte. Ich setze O oben links.");
            await Turn(item, game, "unten rechts", "Du bist in der rechten unteren Ecke.");
            await Turn(item, [], "Lass uns TIC TAC TOE spielen!", "Du bist X.");
            List<ChatMessage> plan = [];
            await Turn(item, plan, "kannst du mir helfen meine lernstrategie zu verbessern?", "Wie viel Zeit hast du?");
            await Turn(item, plan, "ich habe 20 Minuten", "Welche Aufgabe möchtest du zuerst üben?");
            await Turn(item, plan, "Welche Lernstrategie würdest du mir empfehlen?", "Probier zwei kurze Runden.");

            if (item != course || !share) continue;
            VerifyTutorBoundaries(game, plan);
            foreach (var prompt in new[] { "Warum bin ich beim Lernen so unmotiviert?", "Can we play chess?",
                "How can I improve my study plan?", "Was ist deine Empfehlung für meine Lernstrategie?" })
                Require(TutorDialogue.IsConversation(prompt, null), $"A conversation required a PDF for '{prompt}'.");
            foreach (var prompt in new[] { "dns und dhcp", "kannst du mir bei dns helfen?", "How does DHCP work?",
                "Lass uns spielen. Erkläre vorher DNS.", "Kannst du mir sagen, ob die Erde rund ist?",
                "Ich bin überfordert. Kannst du mir bei dns helfen?", "Welche Rolle spielen Router?",
                "I need study tips and a definition of subnetting.", "Welche Lernstrategie steht im PDF?",
                "Wann findet die Prüfung statt?", "Wie viele Sekunden hat eine Stunde?" })
                Require(!TutorDialogue.IsConversation(prompt, game) && !TutorDialogue.IsConversation(prompt, plan),
                    $"A subject inherited free conversation for '{prompt}'.");
            foreach (bool priorPermission in new[] { false, true })
            {
                List<ChatMessage> history = [.. game];
                if (priorPermission)
                    history.InsertRange(0, new ChatMessage[] { new("Du", "/wissen Wetter", []),
                        new("Tutor", "Outside knowledge", []) { UsedGeneralKnowledge = true } });
                handler.OverrideReply = Dialogue("Unsupported DNS claim");
                int before = handler.Calls;
                var blocked = await api.Send(item, "Was macht DNS?", cancel, history: history);
                Require(handler.Calls == before && blocked.Text == TutorSources.NoEvidence(false) &&
                    !blocked.UsedGeneralKnowledge && blocked.Sources.Count == 0,
                    "A factual question inherited game mode or earlier knowledge permission.");
            }
        }

        const string question = "Was macht DNS?";
        var miss = await api.Send(course, question, cancel);
        Require(miss.Text == TutorSources.NoEvidence(false), "Expected an initial PDF miss.");
        handler.OverrideReply = Dialogue("Meinst du DNS oder einen anderen Begriff? Auf welcher Seite soll ich suchen?");
        var retry = await api.Send(course, "oh.. gibt es wiklich kein eintrag?", cancel,
            history: [new("Du", question, []), new("Tutor", miss.Text, [])]);
        Require(!retry.UsedGeneralKnowledge && retry.Sources.Count == 0 &&
            !string.IsNullOrWhiteSpace(retry.Text) && retry.Text.Trim() != miss.Text.Trim() &&
            (retry.Text.Contains('?') || retry.Text.Contains("DNS", StringComparison.OrdinalIgnoreCase)),
            "Retry after missing PDF evidence neither clarified nor revisited the topic.");

        // The returned text is plausible but absent from this handout. A model
        // can mark it as general=false even when it provides no evidence.
        course.Materials[0].Pages[0] = marker + " Übung zur Kreisfläche. Unterschiede zwischen DNS und DHCP.";
        handler.OverrideReply = Dialogue("Die Kreisfläche ist A = π · r².");
        foreach (var prompt in new[] { "Gib mir die Formel für die Kreisfläche.", "Nenne mir die Formel für die Kreisfläche.",
            "zeig mir den unterschied zwischen dns und dhcp", "Zeig mir den Unterschied zwischen DNS und DHCP" })
        {
            int before = handler.Calls;
            var unsupported = await api.Send(course, prompt, cancel);
            Require(handler.Calls == before + 1 && handler.Inputs.Last().GetRawText().Contains(marker) &&
                unsupported.Text == TutorSources.NoEvidence(false) && !unsupported.UsedGeneralKnowledge,
                $"PDF lookup or evidence validation was skipped for '{prompt}'.");
        }
        settings.ShareSources = false;
        int local = handler.Calls;
        try
        {
            await api.Send(course, "Gib mir die Formel für die Kreisfläche.", cancel);
            throw new InvalidDataException("Disabled source search allowed an unverified formula.");
        }
        catch (InvalidOperationException) { }
        Require(handler.Calls == local, "A subject reached the model while sharing was disabled.");
    }

    private static void VerifyTutorBoundaries(List<ChatMessage> game, List<ChatMessage> plan)
    {
        // Neither the order nor spacing between requests should relax the
        // evidence rule. Include questions with no explicit instruction verb.
        const string social = "Lass uns Tic-Tac-Toe spielen";
        foreach (var separator in new[] { "...", "…", "!", "? ", " – ", "—", " - ", ": ", ", ", "&", "+", "\n", "\r\n", "\u2028" })
            foreach (var subject in new[] { "dns vs dhcp", "Aus welchen Teilen besteht eine Zelle", "Wolkenbrüche" })
                foreach (var message in new[] { social + separator + subject, subject + separator + social })
                    Require(!TutorDialogue.IsConversation(message, game),
                        $"A mixed request bypassed PDF checks in '{message}'.");

        foreach (var message in new[] { "Hoi zäme!", "Hallo, wie geht's dir so?", "Ich komme nicht klar. Kannst du mich motivieren?",
            "Lass uns z. B. Tic-Tac-Toe spielen!", "Lass uns Stadt, Land, Fluss spielen!",
            "Kannst du mir einen Lernplan für 18:30–19:00 machen?" })
            Require(TutorDialogue.IsConversation(message, null), $"A conversation required a PDF for '{message}'.");
        foreach (var message in new[] { "OK, dann oben rechts", "Feld Nr. 3 bitte!", "Bitte die obere linke Ecke", "5, please" })
            Require(TutorDialogue.IsConversation(message, game) && !TutorDialogue.IsConversation(message, null),
                $"A short move was not restricted to its conversational context in '{message}'.");
        foreach (var message in new[] { "ca. 20 Min.", "1,5 Stunden", "von 17:30 bis 18:15", "18.00-19.00 Uhr", "15–30 Minuten" })
            Require(TutorDialogue.IsConversation(message, plan), $"A time was misread as a new request in '{message}'.");
    }
}

public partial class MainWindow
{
    internal async Task VerifyStrategyConversation(Workspace learner, Action<string> respond, Func<int> calls)
    {
        Navigate("Lernchat");
        const string start = "kannst du mir helfen meine lernstrategie zu verbessern?";
        const string ask = "Wie viel Zeit hast du zum Lernen?";
        const string detail = "20 Minuten täglich, vor allem abends";
        const string plan = "Plane abends zehn Minuten zum Üben und zehn zum Wiederholen.";
        respond(ask);
        PutInComposer(start);
        await Send(composer!);
        var active = chat;
        if (workspace != learner || active == null || !learner.Chats.Contains(active) || calls() != 1 ||
            active.Messages is not [{ Role: "Du", Text: start }, { Role: "Tutor", Text: ask }])
            throw new InvalidOperationException("The strategy conversation did not start in the active empty course.");

        respond(plan);
        PutInComposer(detail);
        await Send(composer!);
        if (chat != active || calls() != 2 || active.Messages is not [
            { Role: "Du", Text: start }, { Role: "Tutor", Text: ask },
            { Role: "Du", Text: detail }, { Role: "Tutor", Text: plan }] ||
            active.Messages.Any(m => m.UsedGeneralKnowledge || m.Sources.Count != 0))
            throw new InvalidOperationException("The evening schedule did not continue the active strategy conversation.");

        const string factual = "Was macht DNS?";
        var prior = active.Messages.ToArray();
        PutInComposer(factual);
        await Send(composer!);
        if (calls() != 2 || composer?.Text != factual || chat != active || !active.Messages.SequenceEqual(prior))
            throw new InvalidOperationException("The unsupported DNS question was sent, changed history or lost its draft.");
    }
}
