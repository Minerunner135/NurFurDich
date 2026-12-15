using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NurFurDich;

public partial class MainWindow
{
    private const int HistoryBatch = 16;
    private ChatMessage? requestedMessage;

    private Action? revealLatest;

    private void JumpToLatest(object sender, RoutedEventArgs args)
    {
        if (revealLatest is { } open) open();
        else chatScroll?.JumpToEnd();
    }

    private void AttachHistory(Workspace item, Conversation conversation, ChatState state, StackPanel reading,
        ScrollViewer viewport, ChatScrollMotion scroll)
    {
        var messages = conversation.Messages;
        var newest = Math.Max(0, messages.Count - HistoryBatch);
        var first = newest;
        int end = messages.Count;
        var target = requestedMessage;
        if (target is not null)
        {
            int match = messages.FindIndex(m => ReferenceEquals(m, target));
            if (match >= 0)
            {
                first = Math.Clamp(match - 3, 0, newest);
                end = Math.Min(messages.Count, first + HistoryBatch);
            }
        }
        else if (state.FirstMessage is int saved && state.ScrollOffset.HasValue)
        {
            first = Math.Clamp(saved, 0, newest);
            end = Math.Clamp(state.EndMessage ?? messages.Count, first + 1, messages.Count);
        }

        var earlier = LabelAction(SymbolKind.Restore, T("Ältere Nachrichten anzeigen"), null, "NavButton");
        var later = LabelAction(SymbolKind.Down, T("Neuere Nachrichten anzeigen"), null, "NavButton");
        foreach (var button in new[] { earlier, later })
        {
            button.HorizontalAlignment = HorizontalAlignment.Center;
            button.Margin = Space(0, 16);
        }
        earlier.Click += (_, _) => LoadEarlier();
        later.Click += (_, _) => LoadLater();
        Display();

        rememberPosition = () =>
        {
            if (!viewport.IsLoaded) return;
            bool hasLater = later.Parent is not null;
            state.Remember(!hasLater && scroll.IsAtEnd, viewport.VerticalOffset, first, hasLater ? end : null);
        };
        bool queued = false;
        bool restoring = true;
        viewport.Loaded += (_, _) =>
        {
            if (target is not null && reading.Children.OfType<FrameworkElement>().FirstOrDefault(view =>
                    ReferenceEquals(view.Tag, target)) is { } match)
            {
                viewport.ScrollToVerticalOffset(Math.Max(0, match.TranslatePoint(new Point(), reading).Y - 5));
                if (MotionEnabled) match.BeginAnimation(OpacityProperty, Ease(.35, 1, 450));
                target = null;
            }
            else if (state.ScrollOffset is double offset) viewport.ScrollToVerticalOffset(offset);
            else scroll.ScrollToEnd();
            _ = Dispatcher.InvokeAsync(() => restoring = false, DispatcherPriority.Loaded);
        };
        viewport.ScrollChanged += (_, args) =>
        {
            if (args.OriginalSource != viewport || queued || restoring || args.VerticalChange == 0) return;
            bool up = args.VerticalChange < 0;
            if (up ? first == 0 || viewport.VerticalOffset > 160 :
                later.Parent is null || viewport.ScrollableHeight - viewport.VerticalOffset > 160) return;
            queued = true;
            _ = Dispatcher.InvokeAsync(() =>
            {
                queued = false;
                if (up && viewport.VerticalOffset <= 160) LoadEarlier();
                else if (!up && viewport.ScrollableHeight - viewport.VerticalOffset <= 160) LoadLater();
            }, DispatcherPriority.Background);
        };

        void Display()
        {
            reading.Children.Clear();
            if (first > 0) reading.Children.Add(earlier);
            for (int i = first; i < end; i++) reading.Children.Add(MessageView(item, messages[i]));
            if (end < messages.Count) reading.Children.Add(later);
            revealLatest = end < messages.Count ? Latest : null;
        }

        void Latest()
        {
            if (chatTimeline != reading) return;
            first = Math.Max(0, messages.Count - HistoryBatch);
            end = messages.Count;
            Display();
            scroll.ScrollToEnd();
            LatestButton.Visibility = Visibility.Collapsed;
        }

        void LoadLater()
        {
            if (later.Parent is null || !viewport.IsLoaded || chatTimeline != reading) return;
            reading.Children.Remove(later);
            int stop = Math.Min(messages.Count, end + HistoryBatch);
            for (; end < stop; ++end) reading.Children.Add(MessageView(item, messages[end]));
            if (end < messages.Count) reading.Children.Add(later);
            else revealLatest = null;
        }

        void LoadEarlier()
        {
            if (first == 0 || !viewport.IsLoaded || chatTimeline != reading) return;
            var anchor = (FrameworkElement)reading.Children[1];
            var before = anchor.TranslatePoint(new Point(), reading).Y;
            var start = Math.Max(0, first - HistoryBatch);
            for (int index = first - 1; index >= start; index--)
                reading.Children.Insert(1, MessageView(item, messages[index]));
            first = start;
            if (first == 0) reading.Children.Remove(earlier);
            // Preserve the same on-screen line, including any wheel motion still in progress.
            viewport.UpdateLayout();
            scroll.OffsetBy(anchor.TranslatePoint(new Point(), reading).Y - before);
        }
    }
}
