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
    private enum BlockKind { Body, Heading, ListItem, Code }

    private static readonly Regex InlineMarker = new(@"\*\*|\x60");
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
            offset = 0;
            lineStarted = inCode = HasText = false;
        }
        previous = text;
        var fade = reveal && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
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
                    if (!lineComplete && (line.IsWhiteSpace() || markdown && IsPartialPrefix(line))) break;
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
                    var markerLength = markdown && !inCode ? ListMarkerLength(line) : 0;
                    var kind = inCode ? BlockKind.Code : level > 0 ? BlockKind.Heading :
                        markerLength > 0 ? BlockKind.ListItem : BlockKind.Body;
                    var prefixLength = level > 0 ? level + 1 : markerLength;
                    if (prefixLength > 0 && !lineComplete && line[prefixLength..].IsWhiteSpace()) break;
                    if (paragraph is null || kind != blockKind || kind is BlockKind.Heading or BlockKind.ListItem)
                    {
                        paragraph = CreateParagraph(kind, level, markerLength);
                        document.Blocks.Add(paragraph);
                        blockKind = kind;
                    }
                    else paragraph.Inlines.Add(new LineBreak());
                    if (markerLength > 0)
                    {
                        var label = markerLength == 2 ? "•" : line[..(markerLength - 1)].ToString();
                        paragraph.Inlines.Add(new Run(label + "  ") { Foreground = listMarker });
                        HasText = true;
                    }
                    offset += prefixLength;
                    lineStarted = true;
                }

                while (offset < end)
                {
                    Match? marker = markdown && !inCode ? InlineMarker.Match(text, offset, end - offset) : null;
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
                        Add(text[start..close], bold: marker.Length == 2, code: marker.Length == 1);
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

        void Add(string value, bool bold = false, bool code = false)
        {
            if (value.Length == 0 || paragraph is null) return;
            HasText = true;
            if (!fade)
            {
                AddRun(value, bold, code);
                return;
            }
            foreach (Match word in Words.Matches(value))
            {
                if (animatedRuns >= 12)
                {
                    AddRun(value[word.Index..], bold, code, animate: true);
                    break;
                }
                AddRun(word.Value, bold, code, animate: !string.IsNullOrWhiteSpace(word.Value));
            }
        }

        void AddRun(string value, bool bold, bool code, bool animate = false)
        {
            var run = new Run(value);
            if (bold) run.FontWeight = FontWeights.Bold;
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

    private Paragraph CreateParagraph(BlockKind kind, int level, int markerLength)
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
                result.Margin = new Thickness(indent, result.Margin.Top, 0, 0);
                result.TextIndent = -indent;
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

    private static int ListMarkerLength(ReadOnlySpan<char> line)
    {
        if (line is ['-' or '*' or '+', ' ', ..]) return 2;
        var digits = LeadingDigits(line);
        return digits > 0 && line[digits..] is ['.' or ')', ' ', ..] ? digits + 2 : 0;
    }

    private static bool IsPartialPrefix(ReadOnlySpan<char> line)
    {
        if (line is ['-' or '*' or '+' or '\x60'] || line.SequenceEqual("\x60\x60") ||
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
