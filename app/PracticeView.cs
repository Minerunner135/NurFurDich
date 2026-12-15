using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NurFurDich;

public partial class MainWindow
{
    private void PracticeGoal(Workspace item, LearningGoal goal) =>
        BeginPractice(item, [goal.Id], "Single objective");

    private void BeginPractice(Workspace item, List<Guid> goals, string name)
    {
        if (Busy || workspace != item || goals.Count == 0) return;
        var state = Session(item);
        if (state.Practice is { Complete: false } existing && !existing.Goals.SequenceEqual(goals) &&
            !Confirm(T("Start new practice?"), T("This ends the current session. Saved results are kept. The current draft will be discarded."), T("Start new")))
            return;
        if (state.Practice is not { Complete: false } current || !current.Goals.SequenceEqual(goals))
            state.Practice = new PracticeRun(goals, name);
        state.StudySection = "Practice";
        Navigate("Study");
    }

    private WrapPanel StudyActions(Panel body, params Button[] actions)
    {
        var bar = new WrapPanel { Margin = Space(8, 4) };
        foreach (var action in actions)
        {
            action.Margin = new Thickness(0, 3, 7, 4);
            action.MinHeight = 34;
            bar.Children.Add(action);
        }
        body.Children.Add(bar);
        return bar;
    }

    private TextBlock StudyText(Panel panel, string value, bool strong = false, double size = 14)
    {
        var text = Text(value, size, strong ? "Text" : "Secondary", strong);
        text.LineHeight = size * 1.45;
        text.Margin = Space(5, 3);
        panel.Children.Add(text);
        return text;
    }

    private TextBox StudyField(string name, string value = "", int max = 4000, double height = 120)
    {
        var editor = Field(name, value, max);
        editor.TextWrapping = TextWrapping.Wrap;
        editor.AcceptsReturn = true;
        editor.VerticalContentAlignment = VerticalAlignment.Top;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        editor.Height = height;
        editor.Margin = Space(8, 4);
        return editor;
    }

    private void PracticePage(Workspace item, StackPanel body)
    {
        var state = Session(item);
        var goals = item.LearningPlan?.Objectives ?? [];
        if (state.Practice is { } run)
        {
            if (!run.Complete && goals.FirstOrDefault(g => g.Id == run.Current) is { } goal)
            {
                PracticeStep(item, run, goal, body);
                return;
            }
            StudyHeading(body, run.Complete ? T("Session complete") : T("Objective unavailable"),
                Button(T("Done"), () => { state.Practice = null; Render(); }, "PrimaryButton"));
            StudyText(body, run.Complete ?
                T("Your results are saved. Practice and self-ratings stay separate in your progress history.") :
                T("The list changed while you were practising. Choose a new objective to continue."));
            foreach (var result in run.Results) AttemptRow(body, result);
            return;
        }
        if (goals.Count == 0)
        {
            var empty = SettingsGroup(body, T("Choose a starting point"));
            StudyText(empty, T("Add a learning objective or generate a list from your materials. You can also create flashcards without a course plan."));
            StudyActions(empty, Button(T("Open Lernziele"), () => Navigate("Lernziele"), "PrimaryButton"),
                Button(T("Add objective"), () => EditObjective(item, null)));
        }
        else
        {
            var now = DateTimeOffset.Now;
            var attempts = item.Study.Attempts.ToLookup(a => a.Goal);
            var skills = goals.Select(g => (Goal: g, Progress: SkillProgress.From(attempts[g.Id]))).ToList();
            var due = skills.Where(s => s.Progress.NeedsReview(now)).Select(s => s.Goal.Id).ToList();
            var panel = SettingsGroup(body, T("Next session"));
            int count = Math.Min(5, goals.Count);
            StudyText(panel, count == 1 ? T("One objective. Try an exercise and check your answer.") :
                GermanUi ? $"{count} Lernziele. Starte mit einer Standortbestimmung oder wiederhole zuerst schwierige und fällige Themen." :
                $"{count} objectives. Start with a skills check or practise weak spots and overdue topics first.");
            var review = Button(GermanUi ? $"Wiederholen ({due.Count})" : $"Review due ({due.Count})", () => BeginPractice(item, due.Take(10).ToList(), "Review"));
            review.Visibility = due.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            StudyActions(panel, Button(T("Start practice"), () => BeginPractice(item,
                PracticeRun.Select(item, false, now), "Guided practice"), "PrimaryButton"),
                Button(T("Skills check"), () => BeginPractice(item, PracticeRun.Select(item, true, now), "Skills check")), review);
            StudyHeading(body, T("Learning objectives"), Button(T("Manage"), () => Navigate("Lernziele"), "NavButton"));
            foreach (var (goal, progress) in skills)
            {
                var info = Stack();
                info.Children.Add(Text(goal.Label, 14, strong: true));
                string subtitle = (goal.Lb == "" ? "" : goal.Lb + "  ·  ") + T(progress.Status);
                if (progress.Due is { } next) subtitle += progress.NeedsReview(now) ? T("  ·  Review due") :
                    T("  ·  Next review ") + next.ToLocalTime().ToString("dd.MM.yyyy");
                StudyText(info, subtitle, size: 12);
                var details = IconAction(SymbolKind.Restore, T("Review attempts for ") + goal.Label, () => AttemptHistory(item, goal.Id));
                details.Visibility = progress.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                var start = Button(T("Practise"), () => PracticeGoal(item, goal), "PanelAction");
                AutomationProperties.SetName(start, T("Practise ") + goal.Label);
                StudyRow(body, info, details, start);
            }
            StudyText(body, T("Tutor scores use the last three checks. Secure means three checks of at least 80% across two days and no later setback. Self-ratings only guide reviews."), size: 12);
        }
        if (item.Study.Attempts.Count > 0)
            StudyActions(body, Button(T("All attempts"), () => AttemptHistory(item, null), "NavButton"));
    }

    private void PracticeStep(Workspace item, PracticeRun run, LearningGoal goal, StackPanel body)
    {
        var progress = SkillProgress.For(item, goal.Id);
        var level = run.Name == "Skills check" ? 1 : progress.Level;
        var exercise = run.Exercise ??= PracticeRun.Prompt(goal, level, EnglishTutor, progress.Count);
        var quit = Button(T("End session"), () =>
        {
            if (run.Last == null && run.Draft.Length > 0 && !Confirm(T("End session?"),
                T("The current answer has not been saved. Previous results are kept."), T("End session"))) return;
            Session(item).Practice = null;
            Render();
        }, "NavButton");
        StudyHeading(body, $"{T(run.Name)}  ·  {run.Index + 1} {(GermanUi ? "von" : "of")} {run.Goals.Count}", quit);
        var panel = SettingsGroup(body, (goal.Lb.Length == 0 ? "" : goal.Lb + "  ·  ") + goal.Label);
        string stage = level == 1 ? T("Recall") : level == 2 ? T("Application") : T("Transfer");
        StudyText(panel, stage, size: 12);
        StudyText(panel, exercise.Question, true, 16);
        if (run.Last is { } scored)
        {
            StudyText(panel, scored.Answer);
            StudyText(body, (scored.By == MarkedBy.Self ? T("Self-rating") : T("Tutor feedback")) + $"  ·  {scored.Score}%", true, 16);
            StudyText(body, scored.Feedback);
            if (scored.Score < 60 && run.Goals.Skip(run.Index + 1).Contains(goal.Id))
                StudyText(body, T("You will see this topic again before the session ends."), size: 13);
            StudyActions(body, Button(run.Index + 1 < run.Goals.Count ? T("Continue") : T("See results"),
                () => { run.Next(); Render(); }, "PrimaryButton"));
            return;
        }

        var answer = StudyField(T("Your answer"), run.Draft);
        answer.IsReadOnly = run.Reveal;
        panel.Children.Add(answer);
        var generate = Button(T("New tutor exercise"), async () =>
        {
            if (await RunTutorTask(item, false, async token =>
                run.Exercise = await api.MakeExercise(item, goal, level, token)))
                Render();
        }, "NavButton");
        var check = Button(T("Check with tutor"), async () =>
        {
            Correction? result = null;
            if (await RunTutorTask(item, true, async token =>
                result = await api.CheckExercise(item, goal, exercise, run.Draft.Trim(), token)))
                Record(result!.Score, MarkedBy.Tutor, result.Feedback);
        }, "PrimaryButton");
        var reveal = Button(T("Self-check"), () => { run.Reveal = true; Render(); });
        void Changed()
        {
            run.Draft = answer.Text;
            check.IsEnabled = reveal.IsEnabled = !string.IsNullOrWhiteSpace(run.Draft);
            generate.IsEnabled = run.Draft.Length == 0;
        }
        answer.TextChanged += (_, _) => Changed();
        Changed();
        if (!run.Reveal)
        {
            StudyActions(panel, check, reveal, generate);
            StudyText(body, T("Self-check works offline. Tutor actions use your selected model after confirmation."), size: 13);
            return;
        }
        StudyText(body, T("Compare your answer"), true, 15);
        StudyText(body, exercise.Solution);
        StudyActions(body, Button(T("Try again"), () => Record(0, MarkedBy.Self, exercise.Solution)),
            Button(T("Partly right"), () => Record(60, MarkedBy.Self, exercise.Solution)),
            Button(T("Got it"), () => Record(100, MarkedBy.Self, exercise.Solution), "PrimaryButton"));

        void Record(int score, MarkedBy by, string feedback)
        {
            if (run.Last != null || Busy || string.IsNullOrWhiteSpace(run.Draft)) return;
            var entry = new StudyAttempt(Guid.NewGuid(), goal.Id, goal.Label, exercise.Question,
                run.Draft.Trim(), feedback, score, by, DateTimeOffset.UtcNow);
            item.Study.Attempts.Add(entry);
            if (!Save()) { item.Study.Attempts.Remove(entry); return; }
            run.Record(entry);
            Render();
        }
    }

    private async Task<bool> RunTutorTask(Workspace item, bool check, Func<CancellationToken, Task> work)
    {
        if (Busy || item != workspace) return false;
        if (TutorSources.Requirement(item, store.Data.Api.ShareSources, !GermanUi) is { } reason)
        {
            Say(reason, true);
            return false;
        }
        var body = Stack(20);
        var dialog = Dialog(check ? T("Check answer") : T("Create exercise"), body, 445);
        StudyText(body, (check ? T("The tutor receives the objective, question and your answer.") :
            T("The tutor receives the objective and difficulty level.")) + T(" Matching PDF excerpts are included."));
        StudyText(body, store.Data.Api.UseChatGptPlan ? T("Uses your ChatGPT allowance.") :
            T("Uses your API budget at the configured token prices."), size: 13);
        AddDialogActions(dialog, body, T("Cancel"), Button(T("Send to OpenAI"), () => dialog.DialogResult = true, "PrimaryButton"));
        if (dialog.ShowDialog() != true) return false;
        using var request = new CancellationTokenSource();
        pending = request;
        PageHost.IsEnabled = false;
        Say(T("Waiting for the tutor…  Esc to cancel"), ongoing: true);
        try
        {
            await work(request.Token);
            request.Token.ThrowIfCancellationRequested();
            Say("");
            return true;
        }
        catch (OperationCanceledException) { Say(request.IsCancellationRequested ? T("Cancelled.") : T("The tutor timed out."), true); }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException) { Say(T(error.Message), true); }
        catch (Exception) { Say(T("No correction was saved. Check your connection and try again."), true); }
        finally { pending = null; PageHost.IsEnabled = true; CompleteDeferredClose(); }
        return false;
    }

    private void AttemptRow(Panel body, StudyAttempt entry, Button? remove = null)
    {
        var info = Stack();
        info.Children.Add(Text(entry.Label + "  ·  " + entry.Score + "%", 14, strong: true));
        StudyText(info, (entry.By == MarkedBy.Self ? T("Self-rating") : "Tutor") + "  ·  " +
            entry.Created.ToLocalTime().ToString("dd.MM.yyyy HH:mm"), size: 12);
        StudyText(info, entry.Question, true);
        StudyText(info, entry.Answer);
        StudyText(info, entry.Feedback);
        StudyRow(body, info, remove is null ? [] : [remove]);
    }

    private void AttemptHistory(Workspace item, Guid? id)
    {
        var body = Stack(20);
        var dialog = Dialog(T("Practice history"), Scroll(body), 610);
        void Refresh()
        {
            body.Children.Clear();
            var attempts = item.Study.Attempts.Where(a => id == null || a.Goal == id).OrderByDescending(a => a.Created);
            if (!attempts.Any()) StudyText(body, T("No attempts yet."));
            foreach (var entry in attempts)
                AttemptRow(body, entry, IconAction(SymbolKind.Trash, T("Delete attempt"), () =>
                {
                    int index = item.Study.Attempts.IndexOf(entry);
                    if (index < 0) return;
                    item.Study.Attempts.RemoveAt(index);
                    if (!Save()) { item.Study.Attempts.Insert(index, entry); return; }
                    Refresh();
                }));
        }
        Refresh();
        dialog.ShowDialog();
        Render();
    }
}
