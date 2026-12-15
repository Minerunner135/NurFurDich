using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NurFurDich;

internal sealed record Flashcard(Guid Id, string Front, string Back, DateTimeOffset Due, int Streak = 0, int Reviews = 0)
{
    internal Flashcard Rate(int score, DateTimeOffset now)
    {
        int streak = score >= 80 ? Math.Min(Streak + 1, 5) : 0;
        return this with { Due = score is >= 60 and < 80 ? now.ToUniversalTime().AddHours(6) : ReviewSchedule.Next(now, score, streak), Streak = streak, Reviews = Reviews + 1 };
    }
}

internal sealed partial class StudyRecord
{
    public List<Flashcard> Cards { get; set; } = [];

    private bool ValidCards() => Cards != null && Cards.All(c => c is
        { Front.Length: > 0 and <= 1200, Back.Length: > 0 and <= 4000, Streak: >= 0 and <= 5, Reviews: >= 0 and < int.MaxValue }
        && c.Id != Guid.Empty && !string.IsNullOrWhiteSpace(c.Front) && !string.IsNullOrWhiteSpace(c.Back)) &&
        Cards.Select(c => c.Id).Distinct().Count() == Cards.Count;
}

public partial class MainWindow
{
    private void EditCard(Workspace item, Flashcard? card = null, string front = "", string back = "")
    {
        if (Busy || workspace != item) return;
        var body = Stack(20);
        var question = StudyField(T("Front"), card?.Front ?? front, 1200, 82);
        var answer = StudyField(T("Back"), card?.Back ?? back, 4000, 148);
        AddSetting(body, T("Front"), question);
        AddSetting(body, T("Back"), answer);
        if (card != null) StudyText(body, T("Changing either side restarts the review schedule."), size: 12);
        var warning = StudyText(body, "", size: 12);
        var dialog = Dialog(card is null ? T("New flashcard") : T("Edit flashcard"), Scroll(body), 510);
        var confirm = Button(T("Save card"), () => dialog.DialogResult = true, "PrimaryButton");
        void Validate()
        {
            bool tooLong = question.Text.Length > 1200 || answer.Text.Length > 4000;
            warning.Text = tooLong ? T("Shorten the front to 1,200 and the back to 4,000 characters.") : "";
            confirm.IsEnabled = !tooLong && question.Text.Trim().Length > 0 && answer.Text.Trim().Length > 0;
        }
        question.TextChanged += (_, _) => Validate();
        answer.TextChanged += (_, _) => Validate();
        Validate();
        AddDialogActions(dialog, body, T("Cancel"), confirm);
        dialog.Loaded += (_, _) => question.Focus();
        if (dialog.ShowDialog() != true) return;
        var next = new Flashcard(card?.Id ?? Guid.NewGuid(), question.Text.Trim(), answer.Text.Trim(), DateTimeOffset.UtcNow);
        if (card?.Front == next.Front && card.Back == next.Back) return;
        var cards = item.Study.Cards;
        int index = card is null ? cards.Count : cards.IndexOf(card);
        if (card == null) cards.Add(next);
        else cards[index] = next;
        if (!Save())
        {
            if (card == null) cards.Remove(next);
            else cards[index] = card;
            return;
        }
        Say(page == "Lernchat" ? GermanUi ? "Lernkarte unter Lernen → Karten gespeichert." : T("Lernkarte in Study → Cards gespeichert.") : T("Flashcard saved."));
        if (page == "Study") Render();
    }

    private void Flashcards(Workspace item, StackPanel body)
    {
        var state = Session(item);
        var cards = item.Study.Cards;
        if (state.CardQueue is { } queue)
        {
            var active = cards.FirstOrDefault(c => c.Id == queue.FirstOrDefault());
            if (active != null)
            {
                StudyHeading(body, queue.Count == 1 ? T("Last card") : GermanUi ? $"Noch {queue.Count} Karten" : $"{queue.Count} cards left",
                    Button(T("End review"), () => { state.CardQueue = null; Render(); }, "NavButton"));
                var sheet = Stack(23);
                sheet.MinHeight = 170;
                var front = StudyText(sheet, active.Front, true, 19);
                front.TextAlignment = TextAlignment.Center;
                front.Margin = Space(18, 13);
                if (state.CardRevealed)
                {
                    sheet.Children.Add(new Border { Height = 1, Background = Colour("Line"), Margin = Space(6, 12) });
                    var answer = StudyText(sheet, active.Back, size: 16);
                    answer.TextAlignment = TextAlignment.Center;
                }
                body.Children.Add(new Border { Background = Colour("Subtle"), CornerRadius = new(15),
                    BorderBrush = Colour("Line"), BorderThickness = new(1), Child = sheet });
                if (state.CardRevealed)
                {
                    void Grade(int score)
                    {
                        int index = cards.IndexOf(active);
                        if (index < 0) return;
                        cards[index] = active.Rate(score, DateTimeOffset.UtcNow);
                        if (!Save()) { cards[index] = active; return; }
                        queue.Dequeue();
                        state.CardRevealed = false;
                        Render();
                    }
                    var bar = StudyActions(body, Button(T("Again · 10 min"), () => Grade(0)),
                        Button(T("Hard · 6 hours"), () => Grade(60)), Button(T("Good · ") + Interval(active), () => Grade(100), "PrimaryButton"));
                    bar.HorizontalAlignment = HorizontalAlignment.Center;
                }
                else
                {
                    var show = Button(T("Show answer"), () => { state.CardRevealed = true; Render(); }, "PrimaryButton");
                    show.HorizontalAlignment = HorizontalAlignment.Center;
                    show.Margin = Space(16);
                    body.Children.Add(show);
                }
                if (state.CardRevealed) Reveal(sheet.Children[^1], 5);
                return;
            }
            state.CardQueue = null;
            if (queue.Count == 0) Say(T("Review complete."));
        }

        var now = DateTimeOffset.UtcNow;
        var sorted = cards.OrderBy(c => c.Due).ToList();
        var due = sorted.Where(c => c.Due <= now).ToList();
        void Review(IEnumerable<Flashcard> selected)
        {
            state.CardQueue = new Queue<Guid>(selected.Select(c => c.Id));
            state.CardRevealed = false;
            Render();
        }
        var start = Button(GermanUi ? $"Wiederholen ({due.Count})" : $"Review due ({due.Count})", () => Review(due), "PrimaryButton");
        start.Visibility = due.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StudyHeading(body, T("Flashcards"), LabelAction(SymbolKind.Add, T("New card"), () => EditCard(item), "PanelAction"), start);
        if (sorted.Count == 0)
        {
            StudyText(body, T("Create a question and answer here, or turn a tutor reply into a card from Lernchat. Reviews run offline."));
            return;
        }
        StudyText(body, due.Count == 0 ? T("Next review on ") + sorted[0].Due.ToLocalTime().ToString("dd.MM.yyyy · HH:mm") :
            T("Think of the answer first. Your rating sets the next review date."), size: 13);
        foreach (var card in sorted)
        {
            var info = Stack();
            var heading = Text(card.Front.ReplaceLineEndings(" "), 14, strong: true);
            heading.TextWrapping = TextWrapping.NoWrap;
            heading.TextTrimming = TextTrimming.CharacterEllipsis;
            heading.ToolTip = card.Front;
            info.Children.Add(heading);
            StudyText(info, card.Reviews == 0 ? T("New") : card.Due <= now ? T("Due now") :
                T("Next review ") + card.Due.ToLocalTime().ToString("dd.MM.yyyy · HH:mm"), size: 12);
            StudyRow(body, info, IconAction(SymbolKind.Edit, T("Edit card"), () => EditCard(item, card)),
                IconAction(SymbolKind.Trash, T("Delete card"), () =>
                {
                    if (!Confirm(T("Delete card"), Limit(card.Front, 160), T("Delete"))) return;
                    int index = cards.IndexOf(card);
                    cards.RemoveAt(index);
                    if (!Save()) { cards.Insert(index, card); return; }
                    Render();
                }), Button(T("Review"), () => Review([card]), "PanelAction"));
        }
    }

    private string Interval(Flashcard card)
    {
        var now = DateTimeOffset.UtcNow;
        var days = (card.Rate(100, now).Due - now).Days;
        return days == 1 ? T("1 day") : GermanUi ? $"{days} Tage" : $"{days} days";
    }
}
