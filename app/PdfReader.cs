using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NurFurDich;

public partial class MainWindow
{
    private string sourceQuery = "";

    private UIElement Source(Workspace item, SourceRef reference)
    {
        var content = Stack(14);
        var material = item.Materials.FirstOrDefault(m => m.Id == reference.MaterialId);
        if (material is null || reference.Page < 1 || reference.Page > material.Pages.Count)
        {
            content.Children.Add(Text(T("This source page is no longer available."), 14, "Warning"));
            return content;
        }
        var fileTitle = Text(material.Name, 14, strong: true);
        fileTitle.TextWrapping = TextWrapping.NoWrap;
        fileTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        fileTitle.ToolTip = material.Name;
        content.Children.Add(fileTitle);
        var pager = PagePicker(reference.Page, material.Pages.Count, number => OpenSource(reference with { Page = number }, sourceQuery), material.IsPdf ? "PDF page" : material.Unit);
        pager.Margin = Space(11, 14);
        content.Children.Add(pager);
        var preview = new Grid { MinHeight = 105, Background = Colour("Surface") };
        var status = Text(T("Loading page…"), 13, "Muted");
        status.VerticalAlignment = VerticalAlignment.Center;
        status.TextAlignment = TextAlignment.Center;
        status.Margin = new Thickness(12);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        preview.Children.Add(status);
        var image = new Image { Stretch = Stretch.Uniform, MaxHeight = 435, Name = "OriginalPageImage", Cursor = Cursors.Hand };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(image, GermanUi ? $"Originalseite {reference.Page}" : $"Original page {reference.Page}");
        preview.Children.Add(image);
        if (material.IsPdf) content.Children.Add(preview);
        else StudyText(content, $"{material.Format} · {T(material.Unit)} {reference.Page} · {T("Text view")}", size: 12);
        var expand = LabelAction(SymbolKind.Expand, T("Open reader"), OpenReader);
        expand.Margin = Space(9, 19);
        content.Children.Add(expand);
        var extracted = material.Pages[reference.Page - 1];
        TextBox? selection = null;
        var heading = Text(material.IsPdf ? T("Page text") : T("Document text"), 13, strong: true);
        heading.Margin = Space(0, 7);
        content.Children.Add(heading);
        if (string.IsNullOrWhiteSpace(extracted))
            content.Children.Add(Text(T("This page has no searchable text."), 13, "Muted"));
        else
        {
            var box = selection = Field(T("Extracted text from the source page"), extracted, 0);
            box.TextWrapping = TextWrapping.Wrap;
            box.AcceptsReturn = true;
            box.IsReadOnly = true;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.MaxHeight = 320;
            box.FontSize = 13;
            box.Padding = new Thickness(11);
            string target = sourceQuery.ReplaceLineEndings("\r\n");
            string? term = target.Length > 0 && box.Text.Contains(target, StringComparison.OrdinalIgnoreCase)
                ? target : sourceQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (term != null &&
                box.Text.IndexOf(term, StringComparison.OrdinalIgnoreCase) is int index && index >= 0)
            {
                box.IsInactiveSelectionHighlightEnabled = true;
                box.Select(index, term.Length);
                box.Loaded += (_, _) =>
                {
                    int line = box.GetLineIndexFromCharacterIndex(index);
                    if (line >= 0) box.ScrollToLine(line);
                };
            }
            content.Children.Add(box);
        }

        var add = LabelAction(SymbolKind.Note, T("Highlight"), () =>
        {
            var quote = selection?.SelectedText ?? "";
            if (EditMark(material, reference.Page, selection))
            {
                sourceQuery = quote;
                RenderInspector();
            }
        }, "PanelAction");
        add.ToolTip = T("Select text or mark this page");
        var marks = Button(GermanUi ? $"Notizen ({material.Marks.Count})" : $"Notes ({material.Marks.Count})", () => ManageMarks(item, material), "NavButton");
        StudyActions(content, add, marks);
        foreach (var mark in material.Marks.Where(m => m.Page == reference.Page))
        {
            var quote = mark.Quote.Length == 0 ? T("Page marked") : "“" + Limit(mark.Quote, 110) + "”";
            var itemLink = Button(T("Highlight"), () => OpenSource(reference, mark.Quote), "NavButton");
            itemLink.Content = Text(quote + (mark.Comment.Length > 0 ? "\n" + Limit(mark.Comment, 180) : ""), 13, "Secondary");
            itemLink.HorizontalContentAlignment = HorizontalAlignment.Left;
            content.Children.Add(itemLink);
        }
        if (!material.IsPdf) return Scroll(content);

        CancellationTokenSource? loading = null;
        image.Unloaded += (_, _) => loading?.Cancel();
        image.Loaded += async (_, _) =>
        {
            if (image.Source is not null) { status.Visibility = Visibility.Collapsed; return; }
            using var job = new CancellationTokenSource();
            loading = job;
            try
            {
                var bitmap = await RenderPdfPage(store.PdfPath(material.Id), reference.Page, cancel: job.Token);
                if (job.IsCancellationRequested) return;
                status.Visibility = Visibility.Collapsed;
                image.Source = bitmap;
                if (MotionEnabled) image.BeginAnimation(OpacityProperty, Ease(.3, 1, 160));
            }
            catch (OperationCanceledException) when (job.IsCancellationRequested) { }
            catch (Exception)
            {
                if (job.IsCancellationRequested) return;
                status.Text = string.IsNullOrWhiteSpace(extracted)
                    ? T("The original PDF is missing or cannot be opened.")
                    : T("Preview unavailable. The saved page text is still available below.");
                status.Foreground = Colour("Warning");
                image.Cursor = Cursors.Arrow;
                image.IsHitTestVisible = false;
                expand.IsEnabled = false;
            }
            finally { if (loading == job) loading = null; }
        };
        image.MouseLeftButtonUp += (_, _) => OpenReader();
        return Scroll(content);

        void OpenReader()
        {
            if (Busy) return;
            var dialog = CreateReader(material, reference.Page, sourceQuery);
            dialog.ShowDialog();
            if (dialog.Tag is int last && last != reference.Page) OpenSource(reference with { Page = last });
        }
    }

    private DockPanel PagePicker(int page, int total, Action<int> change, string unit = "PDF page")
    {
        var bar = new DockPanel();
        var previous = IconAction(SymbolKind.Left, GermanUi ? "Zurück · " + T(unit) : "Previous " + unit, () => change(page - 1));
        previous.IsEnabled = page > 1;
        bar.Children.Add(previous);
        var next = IconAction(SymbolKind.Right, GermanUi ? "Weiter · " + T(unit) : "Next " + unit, () => change(page + 1));
        next.IsEnabled = page < total;
        DockPanel.SetDock(next, Dock.Right);
        bar.Children.Add(next);
        var center = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var number = Field(GermanUi ? "Nummer · " + T(unit) : unit + " number", page.ToString(CultureInfo.InvariantCulture), 5);
        number.Width = 52;
        number.MinHeight = 30;
        number.Padding = new Thickness(4, 3, 4, 3);
        number.TextAlignment = TextAlignment.Center;
        number.ToolTip = T("Type a page number and press Enter");
        number.GotKeyboardFocus += (_, _) => number.SelectAll();
        number.LostKeyboardFocus += (_, _) => number.Text = page.ToString(CultureInfo.InvariantCulture);
        number.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Enter) return;
            args.Handled = true;
            if (int.TryParse(number.Text, out var desired) && desired > 0 && desired <= total)
            {
                if (desired != page) change(desired);
                else number.SelectAll();
            }
            else
            {
                number.Text = page.ToString(CultureInfo.InvariantCulture);
                number.SelectAll();
            }
        };
        center.Children.Add(number);
        var count = Text(GermanUi ? $"von {total}" : $"of {total}", 13, "Muted");
        count.VerticalAlignment = VerticalAlignment.Center;
        count.Margin = new Thickness(8, 0, 0, 0);
        center.Children.Add(count);
        bar.Children.Add(center);
        return bar;
    }

    private Window CreateReader(Material material, int initialPage, string initialQuery = "")
    {
        if (!material.IsPdf) return TextReader(material, initialPage, initialQuery);
        var layout = new DockPanel();
        var toolbar = new DockPanel { Margin = new Thickness(14, 9, 14, 9) };
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(toolbar);
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(controls, Dock.Right);
        toolbar.Children.Add(controls);
        var pager = new ContentControl { HorizontalAlignment = HorizontalAlignment.Left, Width = 206 };
        toolbar.Children.Add(pager);
        var canvas = new Grid { Background = Colour("Sidebar") };
        var status = Text("", 15, "Secondary");
        status.TextAlignment = TextAlignment.Center;
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Margin = new Thickness(30);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        canvas.Children.Add(status);
        var image = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top, Name = "ReaderPage" };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var paper = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(15), ClipToBounds = true };
        var overlay = new PageHighlights { IsHitTestVisible = false };
        paper.Children.Add(image);
        paper.Children.Add(overlay);
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = paper };
        scroll.Resources[SystemColors.ControlBrushKey] = Colour("Sidebar");
        canvas.Children.Add(scroll);
        layout.Children.Add(canvas);
        ReaderFind? search = null;
        var window = Dialog(material.Name, layout, 890, resizable: true, dismissOverlay: () => search?.Dismiss() == true);
        window.SizeToContent = SizeToContent.Manual;
        window.Height = Math.Min(900, SystemParameters.WorkArea.Height - 60);
        window.MinHeight = 400;
        window.MinWidth = 540;
        int page = initialPage;
        double zoom = 1;
        CancellationTokenSource? request = null;
        var lifetime = new CancellationTokenSource();
        Task<Windows.Data.Pdf.PdfDocument>? opened = null;
        var zoomOut = IconAction(SymbolKind.Minus, T("Zoom out"));
        var zoomIn = IconAction(SymbolKind.Add, T("Zoom in"));
        var value = Text("100%", 13, "Secondary");
        value.TextAlignment = TextAlignment.Center;
        value.VerticalAlignment = VerticalAlignment.Center;
        value.Width = 55;
        zoomOut.Click += (_, _) => SetZoom(zoom - .25);
        zoomIn.Click += (_, _) => SetZoom(zoom + .25);
        var scaleControls = new StackPanel { Orientation = Orientation.Horizontal };
        scaleControls.Children.Add(zoomOut);
        scaleControls.Children.Add(value);
        scaleControls.Children.Add(zoomIn);
        controls.Children.Add(new Border
        {
            Child = scaleControls, Background = Colour("Surface"), BorderBrush = Colour("Line"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10)
        });
        var fit = IconAction(SymbolKind.Fit, T("Fit to width"), () => SetZoom(1));
        fit.Margin = new Thickness(10, 0, 0, 0);
        controls.Children.Add(fit);
        controls.Children.Add(IconAction(SymbolKind.Note, T("Mark page"), () => EditMark(material, page, owner: window)));
        search = InstallReaderFind(material, window, layout, controls, scroll, overlay, () => page, ShowPage, initialQuery);

        void SetZoom(double scale)
        {
            zoom = Math.Clamp(scale, .5, 3);
            zoomOut.IsEnabled = zoom > .5;
            zoomIn.IsEnabled = zoom < 3;
            value.Text = $"{Math.Round(zoom * 100)}%";
            var viewport = Math.Max(1, scroll.ViewportWidth - 32);
            image.Width = Math.Floor(viewport * zoom);
        }

        async void ShowPage(int wanted)
        {
            if (wanted < 1 || wanted > material.Pages.Count) return;
            request?.Cancel();
            search!.StopMarking();
            using var job = new CancellationTokenSource();
            request = job;
            window.Tag = page = wanted;
            pager.Content = PagePicker(page, material.Pages.Count, ShowPage);
            AutomationProperties.SetName(image, GermanUi ? $"PDF-Originalseite {page}" : $"Original PDF page {page}");
            image.Source = null;
            status.Text = GermanUi ? $"Seite {page} wird geladen…" : $"Loading page {page}…";
            try
            {
                opened ??= OpenPdf(store.PdfPath(material.Id), lifetime.Token);
                var pdf = await opened.WaitAsync(job.Token);
                var bitmap = await RenderPdfPage(pdf, wanted, 2000, job.Token);
                if (job.IsCancellationRequested) return;
                image.Source = bitmap;
                status.Text = "";
                SetZoom(zoom);
                scroll.ScrollToTop();
                scroll.ScrollToLeftEnd();
                if (MotionEnabled) image.BeginAnimation(OpacityProperty, Ease(.48, 1, 140));
                search.MarkPage();
            }
            catch (OperationCanceledException) when (job.IsCancellationRequested) { }
            catch (Exception)
            {
                if (!job.IsCancellationRequested)
                {
                    if (opened?.IsFaulted == true) opened = null;
                    status.Text = T("This page could not be opened. Check the original PDF or choose another page.");
                }
            }
            finally { if (request == job) request = null; }
        }

        scroll.ScrollChanged += (_, args) =>
        {
            if (args.ViewportWidthChange != 0) SetZoom(zoom);
        };
        window.PreviewMouseWheel += (_, args) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            args.Handled = true;
            SetZoom(zoom + Math.Sign(args.Delta) * .25);
        };
        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || args.OriginalSource is TextBox) return;
            switch (args.Key)
            {
                case Key.PageDown or Key.Right: ShowPage(page + 1); break;
                case Key.PageUp or Key.Left: ShowPage(page - 1); break;
                case Key.OemPlus or Key.Add: SetZoom(zoom + .25); break;
                case Key.OemMinus or Key.Subtract: SetZoom(zoom - .25); break;
                case Key.D0 or Key.NumPad0: SetZoom(1); break;
                default: return;
            }
            args.Handled = true;
        };
        window.Loaded += (_, _) => ShowPage(page);
        window.Closed += (_, _) =>
        {
            request?.Cancel();
            lifetime.Cancel();
            lifetime.Dispose();
            opened = null;
        };
        return window;
    }

    private static async Task<Windows.Data.Pdf.PdfDocument> OpenPdf(string path, CancellationToken cancel)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancel);
        return await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file).AsTask(cancel);
    }

    internal static async Task<BitmapImage> RenderPdfPage(string path, int number, uint preferredWidth = 960,
        CancellationToken cancel = default) => await RenderPdfPage(await OpenPdf(path, cancel), number, preferredWidth, cancel);

    private static async Task<BitmapImage> RenderPdfPage(Windows.Data.Pdf.PdfDocument pdf, int number, uint preferredWidth,
        CancellationToken cancel)
    {
        if (number <= 0 || number > pdf.PageCount) throw new InvalidDataException("The PDF page does not exist.");
        using var page = pdf.GetPage((uint)(number - 1));
        using var stream = new InMemoryRandomAccessStream();
        // Bound both axes on custom-sized pages before asking the native renderer to allocate a bitmap.
        double ratio = page.Size.Height / page.Size.Width;
        if (!double.IsFinite(ratio) || ratio <= 0) throw new InvalidDataException("Invalid page dimensions.");
        uint width = (uint)Math.Clamp(Math.Min(preferredWidth, 4096 / ratio), 1, 4096);
        uint height = (uint)Math.Clamp(Math.Round(width * ratio), 1, 4096);
        await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions
            { DestinationWidth = width, DestinationHeight = height }).AsTask(cancel);
        cancel.ThrowIfCancellationRequested();
        stream.Seek(0);
        using var source = stream.AsStreamForRead();
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = source;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
