using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UglyToad.PdfPig;

namespace NurFurDich;

public partial class MainWindow
{
    private sealed class PageHighlights : FrameworkElement
    {
        private static readonly Brush Marker = new SolidColorBrush(Color.FromArgb(126, 255, 186, 40));
        private IReadOnlyList<Rect> marks = [];
        public int Count => marks.Count;

        public void Show(IReadOnlyList<Rect> rectangles)
        {
            marks = rectangles;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext context)
        {
            foreach (var box in marks)
            {
                var rect = new Rect(box.X * ActualWidth, box.Y * ActualHeight, box.Width * ActualWidth, box.Height * ActualHeight);
                rect.Inflate(1.5, 2);
                context.DrawRoundedRectangle(Marker, null, rect, 2, 2);
            }
        }
    }

    private sealed record ReaderFind(Action MarkPage, Action StopMarking, Func<bool> Dismiss);

    private ReaderFind InstallReaderFind(Material material, Window window, DockPanel layout, StackPanel toolbar,
        ScrollViewer viewport, PageHighlights overlay, Func<int> currentPage, Action<int> goToPage, string initialQuery)
    {
        var bar = new DockPanel { Margin = new Thickness(14, 0, 14, 10), Visibility = Visibility.Collapsed };
        DockPanel.SetDock(bar, Dock.Top);
        layout.Children.Insert(layout.Children.Count - 1, bar);
        var open = IconAction(SymbolKind.Search, T("Find in PDF"));
        open.Margin = new Thickness(0, 0, 12, 0);
        open.ToolTip = T("Find in PDF · Ctrl+F");
        toolbar.Children.Insert(0, open);

        var field = Field(T("Find on PDF pages"), maxLength: 180);
        field.MinHeight = 34;
        var previous = IconAction(SymbolKind.Left, T("Previous matching page"));
        var next = IconAction(SymbolKind.Right, T("Next matching page"));
        var close = IconAction(SymbolKind.Close, T("Close PDF search"));
        var counter = Text("", 12, "Secondary");
        counter.VerticalAlignment = VerticalAlignment.Center;
        counter.Margin = new Thickness(13, 0, 9, 0);
        AutomationProperties.SetLiveSetting(counter, AutomationLiveSetting.Polite);
        foreach (var child in new FrameworkElement[] { close, next, previous, counter })
        {
            DockPanel.SetDock(child, Dock.Right);
            bar.Children.Add(child);
        }
        bar.Children.Add(field);
        previous.IsEnabled = next.IsEnabled = false;
        var noText = material.Pages.All(string.IsNullOrWhiteSpace);
        counter.Text = noText ? T("No searchable text") : T("Search this PDF");
        var path = store.PdfPath(material.Id);
        int[] matches = [];
        string[] words = [];
        CancellationTokenSource? searching = null, marking = null;
        bool ready = false;
        int deferredStep = 0;

        void Show()
        {
            bar.Visibility = Visibility.Visible;
            open.Background = Colour("Selected");
            field.Focus();
            field.SelectAll();
        }

        bool Dismiss()
        {
            if (bar.Visibility != Visibility.Visible) return false;
            bar.Visibility = Visibility.Collapsed;
            open.ClearValue(Control.BackgroundProperty);
            field.Clear();
            searching?.Cancel();
            marking?.Cancel();
            overlay.Show([]);
            open.Focus();
            return true;
        }

        void UpdateCount()
        {
            int index = Array.BinarySearch(matches, currentPage());
            string pages = matches.Length == 1 ? T("page") : T("pages");
            counter.Text = matches.Length == 0 ? T("No matches") :
                GermanUi ? (index < 0 ? $"{matches.Length} {pages} mit Treffern" : $"{index + 1} von {matches.Length} {pages}") :
                index < 0 ? $"{matches.Length} matching {pages}" : $"{index + 1} of {matches.Length} {pages}";
            previous.IsEnabled = next.IsEnabled = matches.Length > 0;
        }

        void Step(int direction)
        {
            if (searching is not null) { deferredStep = direction; return; }
            if (matches.Length == 0) return;
            int index = Array.BinarySearch(matches, currentPage());
            index = index >= 0 ? index + direction : ~index + (direction < 0 ? -1 : 0);
            int page = matches[(index + matches.Length) % matches.Length];
            if (currentPage() != page) goToPage(page);
            else MarkPage();
        }

        async void Search()
        {
            searching?.Cancel();
            marking?.Cancel();
            overlay.Show([]);
            words = field.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            deferredStep = 0;
            matches = [];
            previous.IsEnabled = next.IsEnabled = false;
            if (words.Length == 0 || noText)
            {
                counter.Text = noText ? T("No searchable text") : T("Search this PDF");
                return;
            }
            using var job = new CancellationTokenSource();
            searching = job;
            counter.Text = T("Searching…");
            var terms = words;
            try
            {
                await Task.Delay(135, job.Token);
                var pages = await Task.Run(() =>
                {
                    var hits = new List<int>();
                    for (int i = 0; i < material.Pages.Count; ++i)
                    {
                        job.Token.ThrowIfCancellationRequested();
                        if (terms.All(term => material.Pages[i].Contains(term, StringComparison.OrdinalIgnoreCase)))
                            hits.Add(i + 1);
                    }
                    return hits.ToArray();
                }, job.Token);
                if (job.IsCancellationRequested) return;
                matches = pages;
                UpdateCount();
                int chosen = matches.FirstOrDefault(p => p >= currentPage(), matches.FirstOrDefault());
                if (deferredStep < 0) chosen = matches.LastOrDefault(p => p <= currentPage(), matches.LastOrDefault());
                if (chosen != 0 && chosen != currentPage()) goToPage(chosen);
                else MarkPage();
            }
            catch (OperationCanceledException) when (job.IsCancellationRequested) { }
            finally { if (searching == job) searching = null; }
        }

        async void MarkPage()
        {
            marking?.Cancel();
            overlay.Show([]);
            if (bar.Visibility != Visibility.Visible || words.Length == 0 || noText) return;
            if (matches.Length == 0 && searching is not null) return;
            UpdateCount();
            int page = currentPage();
            if (!ready || !matches.Contains(page)) return;
            using var job = new CancellationTokenSource();
            marking = job;
            var terms = words;
            try
            {
                var marks = await Task.Run(() => LocateWords(path, page, terms, job.Token), job.Token);
                if (job.IsCancellationRequested || page != currentPage()) return;
                overlay.Show(marks);
                if (marks.Count == 0) return;
                await Dispatcher.Yield(DispatcherPriority.Loaded);
                if (job.IsCancellationRequested || page != currentPage()) return;
                var first = marks[0];
                viewport.ScrollToVerticalOffset(Math.Max(0, first.Y * overlay.ActualHeight - viewport.ViewportHeight * .25));
                viewport.ScrollToHorizontalOffset(Math.Max(0, first.X * overlay.ActualWidth - viewport.ViewportWidth * .33));
            }
            catch (OperationCanceledException) when (job.IsCancellationRequested) { }
            catch (Exception) { /* The indexed page remains usable if its text geometry is unavailable. */ }
            finally { if (marking == job) marking = null; }
        }

        void StopMarking()
        {
            ready = false;
            marking?.Cancel();
            overlay.Show([]);
        }

        previous.Click += (_, _) => Step(-1);
        next.Click += (_, _) => Step(1);
        close.Click += (_, _) => Dismiss();
        field.TextChanged += (_, _) => Search();
        open.Click += (_, _) => { if (!Dismiss()) Show(); };
        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled) return;
            if (args.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) Show();
            else if (bar.Visibility == Visibility.Visible && (args.Key == Key.F3 || args.Key == Key.Enter && field.IsFocused))
                Step(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
            else return;
            args.Handled = true;
        };
        window.Closed += (_, _) => { searching?.Cancel(); marking?.Cancel(); };
        if (!string.IsNullOrWhiteSpace(initialQuery))
            window.Loaded += (_, _) => { field.Text = initialQuery; Show(); };
        return new ReaderFind(() => { ready = true; MarkPage(); }, StopMarking, Dismiss);
    }

    private static List<Rect> LocateWords(string path, int number, string[] terms, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        using var document = PdfDocument.Open(path);
        var page = document.GetPage(number);
        var results = new List<Rect>();
        if (page.Width <= 0 || page.Height <= 0) return results;
        // Coordinates are normalised to the same page rectangle, so the overlay tracks zoom and resize.
        foreach (var word in page.GetWords())
        {
            cancel.ThrowIfCancellationRequested();
            if (!terms.Any(term => word.Text.Contains(term, StringComparison.OrdinalIgnoreCase))) continue;
            var box = word.BoundingBox;
            var x = box.Left / page.Width;
            var y = 1 - box.Top / page.Height;
            var width = (box.Right - box.Left) / page.Width;
            var height = (box.Top - box.Bottom) / page.Height;
            if (x is >= 0 and < 1 && y is >= 0 and < 1 && width is > 0 and <= 1 && height is > 0 and <= 1)
                results.Add(new Rect(x, y, width, height));
        }
        return results;
    }
}
