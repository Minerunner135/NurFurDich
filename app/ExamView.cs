using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NurFurDich;

public partial class MainWindow
{
    private void ExamsPage(Workspace item, StackPanel body)
    {
        var study = item.Study;
        if (study.Mock is { } mock)
        {
            MockPage(item, study.Exams.Single(e => e.Id == mock.ExamId), mock, body);
            return;
        }
        StudyHeading(body, T("Exam calendar"), LabelAction(SymbolKind.Add, T("New exam"), () => EditExam(item), "PanelAction"));
        if (study.Exams.Count == 0)
        {
            StudyText(body, T("Set a date, duration, weight and permitted aids. Choose an LB or include every objective in the workspace."));
            return;
        }
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var exam in study.Exams.OrderBy(e => e.Date < today).ThenBy(e => e.Date))
        {
            var details = SettingsGroup(body, exam.Title + "  ·  " + exam.Countdown(today, GermanUi));
            string scope = exam.Block == "" ? T("All objectives") : exam.Block;
            var heading = Stack();
            heading.Children.Add(Text($"{exam.Date:dd.MM.yyyy}  ·  {scope}  ·  {exam.Minutes} min  ·  {exam.Weight}% {(GermanUi ? "Gewichtung" : "weight")}", 14, strong: true));
            if (exam.Aids.Length > 0) StudyText(heading, T("Permitted aids · ") + exam.Aids, size: 13);
            var tools = new DockPanel { Margin = Space(8, 5) };
            var edit = IconAction(SymbolKind.Edit, T("Edit exam"), () => EditExam(item, exam));
            var remove = IconAction(SymbolKind.Trash, T("Delete exam"), () => RemoveExam(item, exam));
            foreach (var button in new[] { remove, edit })
            {
                DockPanel.SetDock(button, Dock.Right);
                tools.Children.Add(button);
            }
            tools.Children.Add(heading);
            details.Children.Add(tools);
            StudyText(details, exam.Readiness(item, GermanUi), size: 13);
            var plan = Button(T("Study plan"), () => ShowPlan(item, exam), "PanelAction");
            var test = Button(T("Mock exam"), () => StartMock(item, exam));
            test.IsEnabled = plan.IsEnabled = exam.Topics(item).Count != 0;
            var history = study.Results.Where(r => r.ExamId == exam.Id).OrderByDescending(r => r.Completed).ToList();
            var past = Button(history.Count > 0 ? GermanUi ? $"Letzte Note · {history[0].Grade:0.0}" : $"Last grade · {history[0].Grade:0.0}" : "", () => ExamHistory(item, exam), "NavButton");
            past.Visibility = history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            StudyActions(details, plan, test, past);
        }
        if (study.WeightedGrade() is { } average)
        {
            StudyText(body, GermanUi ? $"Gewichtete Übungsnote · {average:0.0} / 6" : $"Weighted practice grade · {average:0.0} / 6", true);
            StudyText(body, T("The latest self-marked result for each exam is weighted proportionally. The practice scale is 1 + 5 × points earned ÷ possible points."), size: 12);
        }
    }

    private void EditExam(Workspace item, ExamDate? previous = null)
    {
        var panel = Stack(18);
        var title = Field(T("Name"), previous?.Title ?? "", 100);
        var date = Field(T("Date"), (previous?.Date ?? DateOnly.FromDateTime(DateTime.Today.AddDays(7))).ToString("dd.MM.yyyy"), 10);
        var length = Field(T("Minutes"), (previous?.Minutes ?? 30).ToString(), 3);
        var weight = Field(T("Weight"), (previous?.Weight ?? 100).ToString(), 3);
        var aids = Field(T("Permitted aids"), previous?.Aids ?? "", 400);
        var codes = new[] { "" }.Concat(item.LearningPlan?.Objectives.Select(g => g.Lb) ?? [])
            .Append(previous?.Block ?? "").Distinct().ToArray();
        var blocks = new ComboBox { ItemsSource = codes.Select(b => b == "" ? T("All objectives") : b).ToList(),
            SelectedIndex = Array.IndexOf(codes, previous?.Block ?? ""), MinHeight = 34 };
        AutomationProperties.SetName(blocks, T("Objectives"));
        AddSetting(panel, T("Name"), title);
        AddSetting(panel, T("Date (dd.mm.yyyy)"), date);
        AddSetting(panel, T("Objectives"), blocks);
        AddSetting(panel, T("Minutes (1–360)"), length);
        AddSetting(panel, T("Weight (1–100%)"), weight);
        AddSetting(panel, T("Permitted aids"), aids);
        var dialog = Dialog(previous == null ? T("New exam") : T("Edit exam"), Scroll(panel), 458);
        var confirm = Button(T("Save exam"), () => dialog.DialogResult = true, "PrimaryButton");
        ExamDate? parsed = null;
        void Validate()
        {
            parsed = !string.IsNullOrWhiteSpace(title.Text) &&
                DateOnly.TryParseExact(date.Text, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) &&
                int.TryParse(length.Text, out var minutes) && minutes is >= 1 and <= 360 &&
                int.TryParse(weight.Text, out var share) && share is >= 1 and <= 100 && blocks.SelectedIndex >= 0
                ? new(previous?.Id ?? Guid.NewGuid(), title.Text.Trim(), day, codes[blocks.SelectedIndex], minutes, share, aids.Text.Trim())
                : null;
            confirm.IsEnabled = parsed != null;
        }
        foreach (var input in new[] { title, date, length, weight, aids }) input.TextChanged += (_, _) => Validate();
        blocks.SelectionChanged += (_, _) => Validate();
        Validate();
        AddDialogActions(dialog, panel, T("Cancel"), confirm);
        dialog.Loaded += (_, _) => title.Focus();
        if (dialog.ShowDialog() != true || parsed == null) return;
        var exams = item.Study.Exams;
        int index = previous == null ? exams.Count : exams.IndexOf(previous);
        if (previous is null) exams.Add(parsed); else exams[index] = parsed;
        var legacy = item.Exam;
        item.Exam = exams.Min(e => e.Date);
        if (!Save())
        {
            if (previous is null) exams.Remove(parsed); else exams[index] = previous;
            item.Exam = legacy;
            return;
        }
        Render();
    }

    private void RemoveExam(Workspace item, ExamDate exam)
    {
        if (!Confirm(T("Delete exam"), GermanUi ?
            $"«{exam.Title}» mit den zugehörigen Übungsergebnissen löschen? Lernziele bleiben erhalten." :
            $"Remove “{exam.Title}” and its mock exam results? Your learning objectives are kept.", T("Delete"))) return;
        var study = item.Study;
        var previous = study.Results;
        var old = item.Exam;
        study.Exams.Remove(exam);
        item.Exam = study.Exams.Min(e => (DateOnly?)e.Date);
        study.Results = previous.Where(r => r.ExamId != exam.Id).ToList();
        if (!Save()) { study.Exams.Add(exam); study.Results = previous; item.Exam = old; return; }
        Render();
    }

    private void ShowPlan(Workspace item, ExamDate exam)
    {
        var panel = Stack(21);
        var dialog = Dialog(T("Study plan"), Scroll(panel), 570);
        var today = DateOnly.FromDateTime(DateTime.Today);
        StudyText(panel, exam.Title + "  ·  " + exam.Date.ToString("dd.MM.yyyy"), true, 17);
        StudyText(panel, T("The plan updates from your recent attempts. Review due topics and practise unchecked skills first."), size: 13);
        foreach (var (date, topics) in exam.Schedule(item, today, DateTimeOffset.Now))
        {
            var info = Stack();
            StudyText(info, date.ToString("dd.MM.yyyy"), true);
            StudyText(info, string.Join("\n", topics.Select(g => g.Label)));
            StudyRow(panel, info, Button(T("Practise"), () =>
            {
                dialog.Close();
                BeginPractice(item, topics.Select(t => t.Id).ToList(), "Exam preparation");
            }));
        }
        if (exam.Days(today) >= 2)
            StudyText(panel, exam.Date.AddDays(-1).ToString("dd.MM.yyyy") + T("  ·  Mock exam and corrections"), true);
        dialog.ShowDialog();
    }

    private void StartMock(Workspace item, ExamDate exam)
    {
        var body = Stack(20);
        StudyText(body, exam.Title, true, 16);
        StudyText(body, GermanUi ?
            $"Du hast {exam.Minutes} Minuten. Die Zeit läuft auch bei einem Tabwechsel oder geschlossener App weiter. Danach werden die Antworten gesperrt. Bewerte sie anhand der Checkliste." :
            $"You have {exam.Minutes} min. The clock keeps running if you switch tabs or close the app. Answers lock when time runs out. Mark them afterwards against the checklist.");
        if (exam.Aids.Length > 0) StudyText(body, T("Permitted aids · ") + exam.Aids);
        var dialog = Dialog(T("Mock exam"), body);
        AddDialogActions(dialog, body, T("Cancel"), Button(T("Start timer"), () => dialog.DialogResult = true, "PrimaryButton"));
        if (dialog.ShowDialog() != true) return;
        item.Study.Mock = MockExam.Begin(item, exam, DateTimeOffset.UtcNow, EnglishTutor);
        if (!Save()) { item.Study.Mock = null; return; }
        Render();
    }

    private void MockPage(Workspace item, ExamDate exam, MockExam mock, StackPanel body)
    {
        void Finish()
        {
            var entry = new ExamResult(exam.Id, DateTimeOffset.UtcNow, mock.Questions);
            item.Study.Results.Add(entry);
            item.Study.Mock = null;
            if (!Save()) { item.Study.Results.Remove(entry); item.Study.Mock = mock; return; }
            Render();
            Say(GermanUi ? $"Übungsnote · {entry.Grade:0.0} / 6" : $"Practice grade · {entry.Grade:0.0} / 6");
        }
        if (mock.LockIfExpired(DateTimeOffset.UtcNow)) Save();
        StudyHeading(body, exam.Title, Button(T("Discard"), () =>
        {
            if (!Confirm(T("Discard mock exam?"), T("Your answers for this attempt will be removed."), T("Discard"))) return;
            item.Study.Mock = null;
            if (!Save()) { item.Study.Mock = mock; return; }
            Render();
        }, "NavButton"));
        if (mock.Submitted)
        {
            StudyText(body, T("Answers locked. Compare each answer to the checklist and award points. Blank answers receive zero."));
            var finish = Button(T("Save result"), Finish, "PrimaryButton");
            foreach (var question in mock.Questions)
            {
                var panel = SettingsGroup(body, question.Topic);
                StudyText(panel, question.Question, true);
                StudyText(panel, string.IsNullOrWhiteSpace(question.Answer) ? T("No answer") : question.Answer);
                StudyText(panel, question.Rubric, size: 13);
                var points = new ComboBox { MinHeight = 34, ItemsSource = new[] { T("No credit"), T("Half credit"), T("Full credit") },
                    SelectedIndex = question.Score / 50 ?? -1, IsEnabled = !string.IsNullOrWhiteSpace(question.Answer) };
                AutomationProperties.SetName(points, T("Credit for ") + question.Topic);
                points.SelectionChanged += (_, _) =>
                {
                    if (points.SelectedIndex < 0) return;
                    question.Score = points.SelectedIndex * 50;
                    finish.IsEnabled = mock.Questions.All(q => q.Score != null);
                    unsavedHistory = true;
                    Save();
                };
                SettingRow(panel, T("Self-assessment"), points);
            }
            finish.IsEnabled = mock.Questions.All(q => q.Score != null);
            StudyActions(body, finish);
            return;
        }

        var clock = Text("", 18, "Primary", true);
        body.Children.Add(clock);
        if (exam.Aids.Length != 0) StudyText(body, T("Permitted aids · ") + exam.Aids, size: 13);
        var current = mock.Questions[mock.Index];
        StudyText(body, GermanUi ? $"Frage {mock.Index + 1} von {mock.Questions.Count}  ·  {current.Topic}" :
            $"Question {mock.Index + 1} of {mock.Questions.Count}  ·  {current.Topic}", true, 16);
        StudyText(body, current.Question);
        var answer = StudyField(T("Exam answer"), current.Answer, height: 175);
        body.Children.Add(answer);
        bool dirty = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        var changed = DateTimeOffset.UtcNow;
        void Persist()
        {
            if (dirty && item.Study.Mock == mock && Save()) dirty = false;
        }
        void Tick()
        {
            var now = DateTimeOffset.UtcNow;
            if (mock.LockIfExpired(now))
            {
                timer.Stop();
                unsavedHistory = true;
                Save();
                if (body.IsLoaded && page == "Study" && workspace == item && item.Study.Mock == mock) Render();
                return;
            }
            var seconds = (int)Math.Ceiling(mock.Remaining(now).TotalSeconds);
            clock.Text = $"{seconds / 60:00}:{seconds % 60:00} {(GermanUi ? "verbleibend" : "remaining")}";
            if (dirty && now - changed > TimeSpan.FromMilliseconds(650)) Persist();
        }
        timer.Tick += (_, _) => Tick();
        body.Loaded += (_, _) => { timer.Start(); Tick(); };
        body.Unloaded += (_, _) => { timer.Stop(); Persist(); };
        answer.TextChanged += (_, _) =>
        {
            if (mock.Remaining(DateTimeOffset.UtcNow) <= TimeSpan.Zero) { Tick(); return; }
            current.Answer = answer.Text;
            changed = DateTimeOffset.UtcNow;
            unsavedHistory = dirty = true;
        };
        void Move(int delta)
        {
            if (mock.LockIfExpired(DateTimeOffset.UtcNow)) { Save(); Render(); return; }
            mock.Index += delta;
            unsavedHistory = true;
            Save();
            Render();
        }
        var previous = Button(T("Previous"), () => Move(-1));
        previous.IsEnabled = mock.Index != 0;
        var next = Button(T("Next"), () => Move(1), "PrimaryButton");
        next.Visibility = mock.Index == mock.Questions.Count - 1 ? Visibility.Collapsed : Visibility.Visible;
        StudyActions(body, previous, next, Button(T("Submit exam"), () =>
        {
            if (!Confirm(T("Submit exam?"), T("Lock your answers and start marking them?"), T("Submit"))) return;
            mock.Submit();
            unsavedHistory = true;
            Save();
            Render();
        }));
    }

    private void ExamHistory(Workspace item, ExamDate exam)
    {
        var panel = Stack(18);
        var dialog = Dialog(T("Mock exam results"), Scroll(panel), 560);
        foreach (var result in item.Study.Results.Where(r => r.ExamId == exam.Id).OrderByDescending(r => r.Completed))
        {
            var group = SettingsGroup(panel, $"{result.Completed.ToLocalTime():dd.MM.yyyy · HH:mm}  ·  {result.Grade:0.0} / 6");
            foreach (var question in result.Questions)
            {
                StudyText(group, question.Topic + "  ·  " + question.Score + "%", true);
                StudyText(group, question.Question, size: 13);
                StudyText(group, question.Answer.Length > 0 ? question.Answer : T("No answer"));
            }
        }
        dialog.ShowDialog();
    }
}
