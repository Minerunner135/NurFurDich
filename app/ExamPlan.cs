namespace NurFurDich;

internal sealed record ExamDate(Guid Id, string Title, DateOnly Date, string Block, int Minutes, int Weight, string Aids)
{
    internal int Days(DateOnly today) => Date.DayNumber - today.DayNumber;
    internal string Countdown(DateOnly today, bool german = false) => german ? Days(today) switch
    {
        < 0 => "Vorbei", 0 => "Heute", 1 => "Morgen", var d => $"Noch {d} Tage"
    } : Days(today) switch
    {
        < 0 => "Past", 0 => "Today", 1 => "Tomorrow", var d => $"{d} days left"
    };

    internal List<LearningGoal> Topics(Workspace workspace) =>
        (workspace.LearningPlan?.Objectives ?? []).Where(g => Block == "" || g.Lb == Block).ToList();

    internal List<LearningGoal> Priorities(Workspace workspace, DateTimeOffset now)
    {
        var grades = workspace.Study.Attempts.ToLookup(a => a.Goal);
        return Topics(workspace).Select(g => (g, score: SkillProgress.From(grades[g.Id])))
            .OrderBy(row => row.score.Secure).ThenByDescending(row => row.score.NeedsReview(now))
            .ThenBy(row => row.score.RecentScore ?? -1).ThenBy(row => row.score.Due).Select(row => row.g).ToList();
    }

    internal string Readiness(Workspace workspace, bool german = false)
    {
        var grades = workspace.Study.Attempts.ToLookup(a => a.Goal);
        var goals = Topics(workspace).Select(g => SkillProgress.From(grades[g.Id])).ToArray();
        if (goals.Length == 0) return german ? "Füge passende Lernziele hinzu." : "Add matching learning objectives to start.";
        int secure = goals.Count(g => g.Secure);
        int missing = goals.Count(g => g.RecentScore == null);
        if (missing == goals.Length) return german ? "Übe zuerst die Lernziele. Noch keine Tutorbewertungen." :
            "No tutor checks yet. Practise the objectives to estimate readiness.";
        if (german)
        {
            var state = missing > 0 ? "Einschätzung offen" : secure == goals.Length ? "Bereit für eine Probeprüfung" :
                goals.Any(g => g.RecentScore < 60) ? "Schwächen wiederholen" : "Weiterüben";
            return $"{state}  ·  {secure}/{goals.Length} gefestigt  ·  {missing} ungeprüft";
        }
        var stage = missing > 0 ? "Incomplete evidence" : secure == goals.Length ? "Ready for a mock exam" :
            goals.Any(g => g.RecentScore < 60) ? "Review weak spots" : "Keep practising";
        return $"{stage}  ·  {secure}/{goals.Length} secure  ·  {missing} unchecked";
    }

    internal IEnumerable<(DateOnly Date, List<LearningGoal> Topics)> Schedule(Workspace workspace, DateOnly today, DateTimeOffset now)
    {
        var ordered = Priorities(workspace, now);
        // Leave the last day for a mock exam when there is time for a first pass.
        int days = Math.Clamp(Days(today) - 1, 1, Math.Max(1, Math.Min(ordered.Count, 14)));
        for (int i = 0; i < days && ordered.Count > 0; i++)
        {
            int offset = days == 1 ? 0 : (int)Math.Round((Days(today) - 2) * i / (double)(days - 1));
            yield return (today.AddDays(offset), ordered.Where((_, index) => index % days == i).ToList());
        }
    }
}

internal sealed record MockQuestion(Guid Goal, string Topic, string Question, string Rubric)
{
    public string Answer { get; set; } = "";
    public int? Score { get; set; }
}

internal sealed class MockExam
{
    public Guid ExamId { get; set; }
    public DateTimeOffset Deadline { get; set; }
    public List<MockQuestion> Questions { get; set; } = [];
    public int Index { get; set; }
    public bool Submitted { get; set; }

    internal static MockExam Begin(Workspace item, ExamDate exam, DateTimeOffset now, bool english = false)
    {
        var goals = exam.Priorities(item, now).Take(Math.Clamp(exam.Minutes / 3, 1, 15));
        var questions = new List<MockQuestion>();
        var past = item.Study.Results.Where(result => result.ExamId == exam.Id)
            .SelectMany(result => result.Questions).ToLookup(q => q.Goal);
        foreach (var goal in goals)
        {
            var exercise = PracticeRun.Prompt(goal, 1 + questions.Count % 3, english, past[goal.Id].Count() + questions.Count / 3);
            questions.Add(new(goal.Id, goal.Label, exercise.Question, exercise.Solution));
        }
        if (questions.Count == 0) throw new InvalidOperationException("Choose at least one objective.");
        return new() { ExamId = exam.Id, Deadline = now.AddMinutes(exam.Minutes), Questions = questions };
    }

    internal TimeSpan Remaining(DateTimeOffset now) => Submitted || now >= Deadline ? TimeSpan.Zero : Deadline - now;

    internal bool LockIfExpired(DateTimeOffset now)
    {
        if (Submitted || now < Deadline) return false;
        Submit();
        return true;
    }

    internal void Submit()
    {
        Submitted = true;
        Index = 0;
        foreach (var q in Questions)
            if (string.IsNullOrWhiteSpace(q.Answer)) q.Score = 0;
    }

    internal bool Valid() => Deadline != default && Questions is { Count: >= 1 and <= 15 } &&
        Index >= 0 && Index < Questions.Count && Questions.All(q => q is
            { Topic.Length: > 0 and <= 90, Question.Length: > 0 and <= 1200, Rubric.Length: > 0 and <= 1200,
              Answer.Length: <= 4000, Score: null or >= 0 and <= 100 } && (Submitted || q.Score == null));
}

internal sealed record ExamResult(Guid ExamId, DateTimeOffset Completed, List<MockQuestion> Questions)
{
    // A transparent local practice scale. Schools can use other grading rules.
    internal decimal Grade => Math.Round(1m + 5m * Questions.Average(q => (decimal)(q.Score ?? 0)) / 100m,
        1, MidpointRounding.AwayFromZero);
}

internal sealed partial class StudyRecord
{
    public List<ExamDate> Exams { get; set; } = [];
    public List<ExamResult> Results { get; set; } = [];
    public MockExam? Mock { get; set; }

    internal void UpgradeExam(DateOnly? legacy)
    {
        if (legacy is { } date && Exams.Count == 0)
            Exams.Add(new(Guid.NewGuid(), "Exam", date, "", 30, 100, ""));
    }

    internal decimal? WeightedGrade()
    {
        var grades = Exams.Select(exam => (exam.Weight, result: Results.Where(r => r.ExamId == exam.Id)
            .MaxBy(r => r.Completed))).Where(test => test.result != null).ToList();
        if (grades.Count == 0) return null;
        return Math.Round(grades.Sum(test => test.Weight * test.result!.Grade) / grades.Sum(t => (decimal)t.Weight),
            1, MidpointRounding.AwayFromZero);
    }

    private bool ValidExams()
    {
        if (Exams == null || Results == null || Exams.Any(e => e is not
            { Title.Length: > 0 and <= 100, Block.Length: <= 12, Minutes: >= 1 and <= 360, Weight: >= 1 and <= 100, Aids.Length: <= 400 }
            || e.Id == Guid.Empty || (e.Block.Length > 0 && LearningBlocks.Code(e.Block) != e.Block))) return false;
        var ids = Exams.Select(e => e.Id).ToHashSet();
        return ids.Count == Exams.Count && (Mock is null || ids.Contains(Mock.ExamId) && Mock.Valid()) &&
            Results.All(result => result is { Questions.Count: > 0 and <= 15 } && ids.Contains(result.ExamId) &&
                result.Questions.All(q => q is { Topic.Length: > 0 and <= 90, Question.Length: > 0 and <= 1200,
                    Rubric.Length: > 0 and <= 1200, Answer.Length: <= 4000, Score: >= 0 and <= 100 }));
    }
}
