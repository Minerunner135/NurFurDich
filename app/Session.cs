using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NurFurDich;

public partial class MainWindow
{
    // Unsent questions stay in memory only. Two chats with the same title must never share a draft.
    private sealed class ChatState
    {
        public string Draft = "";
        public ChatImage? Picture;
        public int SelectionStart;
        public int SelectionLength;
        public double? ScrollOffset;
        public int? FirstMessage;
        public int? EndMessage;

        public void Remember(bool atEnd, double offset, int first, int? end)
        {
            ScrollOffset = atEnd ? null : offset;
            FirstMessage = atEnd ? null : first;
            EndMessage = end;
        }

        public void Bind(TextBox editor)
        {
            editor.Text = Draft;
            editor.Select(Math.Min(SelectionStart, Draft.Length), SelectionLength);
            editor.TextChanged += (_, _) => Draft = editor.Text;
            editor.SelectionChanged += (_, _) =>
            {
                SelectionStart = editor.SelectionStart;
                SelectionLength = editor.SelectionLength;
            };
        }
    }

    private sealed class WorkspaceState
    {
        public Conversation? Selected;
        public ChatState NewChat = new();
        public ChatState NotesChat = new();
        public Dictionary<Conversation, ChatState> Chats { get; } = [];
        public string MaterialFilter = "";
        public string? MaterialFolder;
        public double MaterialOffset;
        public double GoalOffset;
        public HashSet<string> CollapsedBlocks { get; } = [];
        public string? GoalProblem;
        public string StudySection = "Practice";
        public PracticeRun? Practice;
        public Queue<Guid>? CardQueue;
        public bool CardRevealed;

        public ChatState For(Conversation? conversation)
        {
            if (conversation is null) return NewChat;
            if (!Chats.TryGetValue(conversation, out var state)) Chats.Add(conversation, state = new());
            return state;
        }
    }

    private readonly Dictionary<Workspace, WorkspaceState> sessions = [];
    private Action? rememberPosition;
    private string draft => workspace is { } item ? Session(item).For(chat).Draft : "";

    private WorkspaceState Session(Workspace item)
    {
        if (!sessions.TryGetValue(item, out var session))
            sessions.Add(item, session = new WorkspaceState { Selected = item.Chats.LastOrDefault() });
        return session;
    }

    private const int NoteLimit = 6_000;
    private TextBox? notesEditor;
    private TextBox? noteComposer;

    private void AppendNote(Workspace item, string value)
    {
        if (Busy || workspace != item) return;
        var previous = item.Notes.TrimEnd();
        var note = value.ReplaceLineEndings().Trim();
        if (previous == note || previous.EndsWith(Environment.NewLine + Environment.NewLine + note, StringComparison.Ordinal))
        {
            Say(T("Diese Antwort steht bereits am Ende deiner Notizen."));
            return;
        }
        var updated = previous.Length == 0 ? note : previous + Environment.NewLine + Environment.NewLine + note;
        if (updated.Length > NoteLimit)
        {
            Say(T("Deine Notizen sind zu lang für die ganze Antwort. Kopiere einen kürzeren Abschnitt."), true);
            return;
        }
        ScheduleNotesSave(item, updated);
        if (notesEditor is not null)
        {
            notesEditor.Text = updated;
            notesEditor.ScrollToEnd();
        }
        if (FlushNotes()) Say(T("Antwort zu deinen Notizen hinzugefügt."));
    }

    private void UpdateSubmitButtons()
    {
        if (sendButton is not null && composer is not null)
            sendButton.IsEnabled = composer.IsReadOnly || (!Busy && !string.IsNullOrWhiteSpace(composer.Text));
        if (noteSendButton is not null && noteComposer is not null)
            noteSendButton.IsEnabled = noteComposer.IsReadOnly || (!Busy && !string.IsNullOrWhiteSpace(noteComposer.Text));
    }

    private readonly DispatcherTimer noteTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private bool notesChanged;
    private TextBlock? notesStatus;

    private void ScheduleNotesSave(Workspace item, string value)
    {
        if (item.Notes == value) return;
        item.Notes = value;
        notesChanged = true;
        if (notesStatus is not null) notesStatus.Text = T("Saving…");
        noteTimer.Stop();
        noteTimer.Start();
    }

    private bool FlushNotes()
    {
        noteTimer.Stop();
        if (!notesChanged) return true;
        if (Save()) return true;
        if (notesStatus is not null) notesStatus.Text = T("Not saved");
        return false;
    }

    private void NotesSaved()
    {
        if (!notesChanged) return;
        notesChanged = false;
        noteTimer.Stop();
        if (notesStatus is not null) notesStatus.Text = T("Saved locally");
    }
}
