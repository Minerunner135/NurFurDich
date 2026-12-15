using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NurFurDich;

internal sealed class ChatAnswer
{
    private enum BlockKind { Body, Heading, ListItem, Code, Quote }

    private static readonly Regex InlineMarker = new(@"\*\*|\x60|(?<![\p{L}\p{N}_*])(?:\*(?=[^\s*])|_(?=[^\s_]))");
    private static readonly Regex FormulaStart = new(@"(?<!\\)(\\\(|\\\[|\$\$|\$(?=[^\s$]))");
    private static readonly Regex Words = new(@"\S+\s*|\s+");
    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");
    private readonly FlowDocument document;
    private readonly Brush codeBackground;
    private readonly Brush listMarker;
    private readonly bool compact;
    private readonly bool markdown;
    private string previous = "";
    private int offset;
    private Paragraph? paragraph;
    private Table? table;
    private BlockKind blockKind;
    private bool lineStarted;
    private bool inCode;

    public RichTextBox View { get; }
    public bool HasText { get; private set; }

    public ChatAnswer(string role, bool compact, FontFamily font, Brush foreground, Brush codeBackground, Brush listMarker)
    {
        markdown = role is "Tutor" or "Assistant" or "assistant";
        this.compact = compact;
        this.codeBackground = codeBackground;
        this.listMarker = listMarker;
        document = new FlowDocument
        {
            PagePadding = new Thickness(0), Foreground = foreground, FontFamily = font,
            FontSize = compact ? 13 : 16, LineHeight = compact ? 20 : 26
        };
        View = new RichTextBox(document)
        {
            IsReadOnly = true, IsDocumentEnabled = false, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        AutomationProperties.SetName(View, "Nachricht von " + (role == "You" ? "Du" : role));
    }

    public void Update(string text, bool complete = false, bool reveal = true)
    {
        if (!text.StartsWith(previous, StringComparison.Ordinal))
        {
            if (!complete) return;
            document.Blocks.Clear();
            paragraph = null;
            table = null;
            offset = 0;
            lineStarted = inCode = HasText = false;
        }
        previous = text;
        var fade = reveal && InterfaceMotion.Enabled;
        var animatedRuns = 0;

        View.BeginChange();
        try
        {
            while (offset < text.Length)
            {
                int newline = text.IndexOf('\n', offset);
                int end = newline < 0 ? text.Length : newline;
                if (end > offset && text[end - 1] == '\r') end--;
                bool lineComplete = newline >= 0 || complete;
                if (!lineStarted)
                {
                    var line = text.AsSpan(offset, end - offset);
                    var trimmed = line.TrimStart();
                    if (!lineComplete && (line.IsWhiteSpace() || markdown && IsPartialPrefix(trimmed))) break;
                    if (markdown && !inCode && trimmed.StartsWith("|"))
                    {
                        if (!lineComplete) break;
                        var cells = TableCells(trimmed);
                        if (table is null && cells.Length >= 2 && newline >= 0)
                        {
                            // Wait for the separator before showing the first row. Never flash raw Markdown.
                            var dividerEnd = text.IndexOf('\n', newline + 1);
                            if (dividerEnd < 0 && !complete) break;
                            if (dividerEnd < 0) dividerEnd = text.Length;
                            var dividers = TableCells(text.AsSpan(newline + 1, dividerEnd - newline - 1).Trim());
                            if (dividers.Length == cells.Length && dividers.All(IsTableDivider))
                            {
                                AddTableRow(cells, header: true);
                                offset = Math.Min(dividerEnd + 1, text.Length);
                                continue;
                            }
                        }
                        else if (table is not null && cells.Length == table.Columns.Count)
                        {
                            AddTableRow(cells, header: false);
                            offset = newline >= 0 ? newline + 1 : text.Length;
                            continue;
                        }
                    }
                    table = null;
                    if (markdown && !inCode && trimmed.TrimEnd() is "---" or "***" or "___")
                    {
                        if (!lineComplete) break;
                        document.Blocks.Add(new Paragraph { LineHeight = 1, FontSize = 1, BorderBrush = codeBackground,
                            BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 12, 0, 0) });
                        paragraph = null;
                        offset = newline >= 0 ? newline + 1 : text.Length;
                        continue;
                    }
                    var fence = markdown && line.StartsWith("\x60\x60\x60", StringComparison.Ordinal);
                    if (fence || !inCode && line.IsWhiteSpace())
                    {
                        if (!lineComplete) break;
                        if (fence) inCode = !inCode;
                        paragraph = null;
                        offset = newline >= 0 ? newline + 1 : text.Length;
                        continue;
                    }

                    int space = line.IndexOf(' ');
                    var level = markdown && !inCode && space is >= 1 and <= 6 &&
                        line[..space].IndexOfAnyExcept('#') < 0 ? space : 0;
                    var markerLength = markdown && !inCode ? ListMarkerLength(trimmed) : 0;
                    var indent = markerLength > 0 ? line.Length - trimmed.Length : 0;
                    var quote = markdown && !inCode && line.StartsWith("> ");
                    var kind = inCode ? BlockKind.Code : level > 0 ? BlockKind.Heading :
                        markerLength > 0 ? BlockKind.ListItem : quote ? BlockKind.Quote : BlockKind.Body;
                    var prefixLength = level > 0 ? level + 1 : quote ? 2 : markerLength + indent;
                    if (prefixLength > 0 && !lineComplete && line[prefixLength..].IsWhiteSpace()) break;
                    if (paragraph is null || kind != blockKind || kind is BlockKind.Heading or BlockKind.ListItem)
                    {
                        paragraph = CreateParagraph(kind, level, markerLength, indent);
                        document.Blocks.Add(paragraph);
                        blockKind = kind;
                    }
                    else paragraph.Inlines.Add(new LineBreak());
                    if (markerLength > 0)
                    {
                        var label = markerLength == 2 ? (indent == 0 ? "•" : "◦") : trimmed[..(markerLength - 1)].ToString();
                        paragraph.Inlines.Add(new Run(label + "  ") { Foreground = listMarker });
                        HasText = true;
                    }
                    offset += prefixLength;
                    lineStarted = true;
                }

                while (offset < end)
                {
                    Match? marker = markdown && !inCode ? InlineMarker.Match(text, offset, end - offset) : null;
                    Match? math = markdown && !inCode ? FormulaStart.Match(text, offset, end - offset) : null;
                    if (math is { Success: true } && (marker is not { Success: true } || math.Index < marker.Index))
                    {
                        var stop = math.Value switch { @"\(" => @"\)", @"\[" => @"\]", _ => math.Value };
                        bool display = stop is @"\]" or "$$";
                        int from = math.Index + math.Length;
                        int limit = Math.Min(display ? text.Length : end, from + 1202);
                        int to = text.IndexOf(stop, from, limit - from, StringComparison.Ordinal);
                        Add(text[offset..math.Index]);
                        offset = math.Index;
                        if (to < 0)
                        {
                            if (!complete && (display || !lineComplete) && limit - from < 1202) return;
                            Add(math.Value);
                            offset = from;
                            continue;
                        }
                        var expression = text[from..to].Trim();
                        var formula = MathLayout.TryRender(expression, display, compact ? 14 : 17, document.Foreground, View);
                        offset = to + stop.Length;
                        if (formula != null)
                        {
                            HasText = true;
                            paragraph!.Inlines.Add(formula);
                        }
                        else Add(text[math.Index..offset]);
                        if (offset > end)
                        {
                            newline = text.IndexOf('\n', offset);
                            end = newline < 0 ? text.Length : newline;
                            if (end > offset && text[end - 1] == '\r') end--;
                            lineComplete = newline >= 0 || complete;
                        }
                        continue;
                    }
                    if (marker is not { Success: true })
                    {
                        int safeEnd = end;
                        while (!lineComplete && safeEnd > offset && !char.IsWhiteSpace(text[safeEnd - 1])) safeEnd--;
                        Add(text[offset..safeEnd]);
                        offset = safeEnd;
                        break;
                    }
                    Add(text[offset..marker.Index]);
                    offset = marker.Index;
                    int start = offset + marker.Length;
                    int close = text.IndexOf(marker.Value, start, end - start, StringComparison.Ordinal);
                    if (close < 0 && !lineComplete) break;
                    if (close <= start)
                    {
                        Add(marker.Value);
                        offset = start;
                    }
                    else
                    {
                        Add(text[start..close], bold: marker.Length == 2, code: marker.Value == "\x60",
                            italic: marker.Value is "*" or "_");
                        offset = close + marker.Length;
                    }
                }

                if (!lineComplete) break;
                if (blockKind == BlockKind.Heading) paragraph = null;
                lineStarted = false;
                offset = newline >= 0 ? newline + 1 : text.Length;
            }
        }
        finally { View.EndChange(); }

        void AddTableRow(string[] cells, bool header)
        {
            if (header)
            {
                table = new Table { CellSpacing = 0, Margin = new Thickness(0, document.Blocks.Count == 0 ? 0 : 12, 0, 2) };
                for (int index = 0; index < cells.Length; index++)
                    table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
                table.RowGroups.Add(new TableRowGroup());
                document.Blocks.Add(table);
            }
            var row = new TableRow();
            table!.RowGroups[0].Rows.Add(row);
            foreach (var value in cells)
            {
                paragraph = new Paragraph
                {
                    Margin = new Thickness(0), LineHeight = compact ? 18 : 22, FontSize = compact ? 12 : 15,
                    FontWeight = header ? FontWeights.Bold : FontWeights.Normal
                };
                var cell = new TableCell(paragraph)
                {
                    Padding = new Thickness(compact ? 5 : 10, 7, compact ? 5 : 10, 7),
                    BorderBrush = codeBackground, BorderThickness = new Thickness(0, 0, 0, 1)
                };
                if (header) cell.Background = codeBackground;
                row.Cells.Add(cell);
                int start = 0;
                while (start < value.Length)
                {
                    var marker = InlineMarker.Match(value, start);
                    if (!marker.Success) { Add(value[start..]); break; }
                    var content = marker.Index + marker.Length;
                    int close = value.IndexOf(marker.Value, content, StringComparison.Ordinal);
                    if (close <= content) { Add(value[start..]); break; }
                    Add(value[start..marker.Index]);
                    Add(value[content..close], bold: marker.Length == 2, code: marker.Value == "\x60", italic: marker.Value is "*" or "_");
                    start = close + marker.Length;
                }
            }
            paragraph = null;
        }

        void Add(string value, bool bold = false, bool code = false, bool italic = false)
        {
            if (value.Length == 0 || paragraph is null) return;
            HasText = true;
            if (!fade)
            {
                AddRun(value, bold, code, italic);
                return;
            }
            foreach (Match word in Words.Matches(value))
            {
                if (animatedRuns >= 12)
                {
                    AddRun(value[word.Index..], bold, code, italic, animate: true);
                    break;
                }
                AddRun(word.Value, bold, code, italic, animate: !string.IsNullOrWhiteSpace(word.Value));
            }
        }

        void AddRun(string value, bool bold, bool code, bool italic, bool animate = false)
        {
            var run = new Run(value);
            if (bold) run.FontWeight = FontWeights.Bold;
            if (italic) run.FontStyle = FontStyles.Italic;
            if (code)
            {
                run.FontFamily = CodeFont;
                run.Background = codeBackground;
            }
            if (animate)
            {
                var ink = document.Foreground.CloneCurrentValue();
                run.Foreground = ink;
                var delay = TimeSpan.FromMilliseconds(Math.Min(animatedRuns++ * 18, 90));
                var appear = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
                appear.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.04, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                appear.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.04, KeyTime.FromTimeSpan(delay)));
                appear.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(delay + TimeSpan.FromMilliseconds(250)),
                    new QuadraticEase { EasingMode = EasingMode.EaseOut }));
                ink.BeginAnimation(Brush.OpacityProperty, appear);
            }
            paragraph!.Inlines.Add(run);
        }
    }

    private Paragraph CreateParagraph(BlockKind kind, int level, int markerLength, int indentation)
    {
        var gap = kind switch
        {
            BlockKind.Heading => compact ? 14 : 21,
            _ when blockKind == BlockKind.Heading => compact ? 4 : 5,
            BlockKind.ListItem when blockKind == BlockKind.ListItem && paragraph is not null => compact ? 2 : 4,
            _ => compact ? 8 : 13
        };
        var result = new Paragraph
        {
            Margin = new Thickness(0, document.Blocks.FirstBlock is null ? 0 : gap, 0, 0)
        };
        switch (kind)
        {
            case BlockKind.Heading:
                result.FontSize = compact ? (level <= 2 ? 16 : 14) :
                    level switch { 1 => 24, 2 => 21, _ => 18 };
                result.LineHeight = result.FontSize + (compact ? 5 : 7);
                result.FontWeight = FontWeights.SemiBold;
                break;
            case BlockKind.ListItem:
                var indent = Math.Max(compact ? 18 : 22, markerLength * (compact ? 7 : 8));
                result.Margin = new Thickness(indent + Math.Min(indentation, 8) * (compact ? 6 : 9), result.Margin.Top, 0, 0);
                result.TextIndent = -indent;
                break;
            case BlockKind.Quote:
                result.BorderBrush = listMarker;
                result.BorderThickness = new Thickness(2, 0, 0, 0);
                result.Padding = new Thickness(12, 2, 0, 2);
                break;
            case BlockKind.Code:
                result.FontFamily = CodeFont;
                result.FontSize = compact ? 12 : 14;
                result.LineHeight = compact ? 18 : 22;
                result.Background = codeBackground;
                result.Padding = new Thickness(10, 7, 10, 7);
                break;
        }
        return result;
    }

    private static string[] TableCells(ReadOnlySpan<char> line)
    {
        if (line.Length < 3 || line[0] != '|') return [];
        var inner = line.TrimEnd()[1..];
        if (inner.EndsWith("|")) inner = inner[..^1];
        if (inner.Count('|') is < 1 or > 5) return [];
        return inner.ToString().Split('|', StringSplitOptions.TrimEntries);
    }

    private static bool IsTableDivider(string value)
    {
        var cell = value.AsSpan().Trim(':');
        return cell.Length >= 3 && cell.IndexOfAnyExcept('-') == -1;
    }

    private static int ListMarkerLength(ReadOnlySpan<char> line)
    {
        if (line is ['-' or '*' or '+', ' ', ..]) return 2;
        var digits = LeadingDigits(line);
        return digits > 0 && line[digits..] is ['.' or ')', ' ', ..] ? digits + 2 : 0;
    }

    private static bool IsPartialPrefix(ReadOnlySpan<char> line)
    {
        if (line is ">" or "--" or "**" or "_" or "__" || line is ['-' or '*' or '+' or '\x60'] || line.SequenceEqual("\x60\x60") ||
            line.Length <= 6 && line.IndexOfAnyExcept('#') < 0) return true;
        var digits = LeadingDigits(line);
        return digits > 0 && line[digits..] is [] or ['.' or ')'];
    }

    private static int LeadingDigits(ReadOnlySpan<char> line)
    {
        var count = 0;
        while (count < line.Length && count < 9 && char.IsAsciiDigit(line[count])) count++;
        return count;
    }
}

internal sealed class ChatAnswerPlayback(Action<string, bool> display, bool enabled, CancellationToken cancellation)
{
    private string latest = "";
    private int shownLength;
    private bool complete;
    private Task pump = Task.CompletedTask;

    public void Push(string text)
    {
        if (complete || cancellation.IsCancellationRequested || !text.StartsWith(latest, StringComparison.Ordinal)) return;
        latest = text;
        if (enabled) StartPump();
        else display(text, false);
    }

    public Task FinishAsync(string text)
    {
        complete = true;
        if (!enabled)
        {
            display(text, true);
            return Task.CompletedTask;
        }
        if (!text.AsSpan().StartsWith(latest.AsSpan(0, shownLength), StringComparison.Ordinal))
            shownLength = text.Length;
        latest = text;
        StartPump();
        return pump;
    }

    public Task WaitAsync() => pump;

    private void StartPump()
    {
        if (pump.IsCompleted) pump = PumpAsync();
    }

    private async Task PumpAsync()
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var end = NextBoundary();
                if (end == latest.Length && complete)
                {
                    display(latest, true);
                    return;
                }
                if (end == shownLength) return;
                shownLength = end;
                display(latest[..shownLength], false);
                await Task.Delay(48, cancellation);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }

    private int NextBoundary()
    {
        int end = shownLength;
        // Drain a larger backlog faster without giving a short reply a single reveal frame.
        int words = Math.Max(2, (latest.Length - shownLength) / 110);
        for (int index = 0; index < words && end < latest.Length; index++)
        {
            while (end < latest.Length && char.IsWhiteSpace(latest[end])) end++;
            int start = end;
            while (end < latest.Length && !char.IsWhiteSpace(latest[end])) end++;
            if (end == latest.Length && !complete) return start;
            while (end < latest.Length && char.IsWhiteSpace(latest[end])) end++;
        }
        return end;
    }
}
