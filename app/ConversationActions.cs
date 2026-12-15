using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace NurFurDich;

internal sealed record ChatImage(byte[] Jpeg, BitmapSource Preview)
{
    internal static ChatImage Read(string path)
    {
        using var source = File.OpenRead(path);
        if (source.Length is <= 0 or > 12 * 1024 * 1024)
            throw new InvalidDataException("Wähle ein Bild mit höchstens 12 MB.");
        var decoder = BitmapDecoder.Create(source, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        if (decoder is not (JpegBitmapDecoder or PngBitmapDecoder))
            throw new InvalidDataException("Nur PNG und JPEG werden unterstützt.");
        var frame = decoder.Frames[0];
        int orientation = 1;
        if (decoder is JpegBitmapDecoder && frame.Metadata is BitmapMetadata metadata &&
            metadata.GetQuery("/app1/ifd/{ushort=274}") is ushort value)
            orientation = value;
        return Prepare(frame, orientation);
    }

    internal static ChatImage Prepare(BitmapSource frame, int orientation = 1)
    {
        int w = frame.PixelWidth, h = frame.PixelHeight;
        if (w <= 0 || h <= 0 || (long)w * h > 24_000_000 || w > 16000 || h > 16000)
            throw new InvalidDataException("Das Bild ist zu gross. Wähle ein kleineres Bild.");
        double scale = Math.Min(1d, 1600d / Math.Max(w, h));
        int width = Math.Max(1, (int)Math.Round(w * scale));
        int height = Math.Max(1, (int)Math.Round(h * scale));
        bool swap = orientation is >= 5 and <= 8;
        if (swap) (width, height) = (height, width);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            drawing.PushTransform(new TranslateTransform(width / 2d, height / 2d));
            double angle = orientation switch { 3 or 4 => 180, 5 or 6 => 90, 7 or 8 => -90, _ => 0 };
            drawing.PushTransform(new ScaleTransform(orientation is 2 or 4 or 5 or 7 ? -1 : 1, 1));
            drawing.PushTransform(new RotateTransform(angle));
            var x = swap ? height : width;
            var y = swap ? width : height;
            drawing.DrawImage(frame, new Rect(-x / 2d, -y / 2d, x, y));
            drawing.Pop();
            drawing.Pop();
            drawing.Pop();
        }
        // Re-encode pixels only. The source file path, metadata and original are never sent.
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        var encoder = new JpegBitmapEncoder { QualityLevel = 87 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return new(buffer.ToArray(), bitmap);
    }
}

public partial class MainWindow
{
    private static IEnumerable<Conversation> OrderedChats(Workspace item) =>
        item.Chats.AsEnumerable().Reverse().OrderByDescending(c => c.Pinned);

    private void PinChat(Conversation conversation)
    {
        if (Busy || workspace?.Chats.Contains(conversation) != true) return;
        conversation.Pinned = !conversation.Pinned;
        if (!Save()) { conversation.Pinned = !conversation.Pinned; return; }
        RenderChatHistory();
        if (conversation.Pinned) HistoryScroll.ScrollToTop();
    }

    private void QuestionActions(Border bubble, ChatMessage message)
    {
        bubble.Tag = message;
        if (message.HadImage && bubble.Child is TextBlock text)
        {
            bubble.Child = null;
            var stack = Stack();
            var info = Text(T("Bild mitgesendet · Nur Text gespeichert"), 12, "Secondary");
            info.Margin = Space(0, 5);
            stack.Children.Add(info);
            stack.Children.Add(text);
            bubble.Child = stack;
        }
        if (bubble.ContextMenu is not { } menu) return;
        AddMenuAction(menu, T("Nachricht bearbeiten"), () => EditQuestion(message));
        bubble.ToolTip = T("Rechtsklick zum Kopieren oder Bearbeiten");
    }

    private void EditQuestion(ChatMessage message)
    {
        if (Busy) return;
        var body = Stack(20);
        var editor = StudyField(T("Nachricht"), message.Text, 10_000, 165);
        body.Children.Add(editor);
        StudyText(body, T("Die geänderte Frage öffnet sich als Entwurf in einem neuen Chat. Der bisherige Verlauf bleibt erhalten."), size: 13);
        if (message.HadImage) StudyText(body, T("Hänge das Bild bei Bedarf erneut an."), size: 13);
        var dialog = Dialog(T("Nachricht bearbeiten"), body, 530, german: true);
        var confirm = Button(T("Entwurf öffnen"), () => dialog.DialogResult = true, "PrimaryButton");
        confirm.IsEnabled = false;
        editor.TextChanged += (_, _) => confirm.IsEnabled = !string.IsNullOrWhiteSpace(editor.Text) &&
            editor.Text.Trim() != message.Text.Trim();
        AddDialogActions(dialog, body, T("Abbrechen"), confirm);
        dialog.Loaded += (_, _) => { editor.Focus(); editor.CaretIndex = editor.Text.Length; };
        if (dialog.ShowDialog() == true) Branch(message, editor.Text);
    }

    private bool Branch(ChatMessage question, string prompt)
    {
        if (Busy || page != "Lernchat" || workspace is not { } item || chat is not { } current) return false;
        int index = current.Messages.FindIndex(m => ReferenceEquals(m, question));
        if (index < 0 || question.Role is not ("Du" or "You" or "user")) return false;
        string title = Limit(current.Title, 66) + T(" · Variante");
        int number = 1;
        while (item.Chats.Any(c => c.Title == $"{title} {number}")) number++;
        var branch = new Conversation
        {
            Title = $"{title} {number}",
            Messages = current.Messages.Take(index).TakeLast(OpenAi.HistoryLimit)
                .Select(m => m with { Sources = [.. m.Sources], MemoryKey = null }).ToList()
        };
        item.Chats.Add(branch);
        if (!Save()) { item.Chats.Remove(branch); return false; }
        HistoryFilter.Clear();
        HistorySearch.Visibility = Visibility.Collapsed;
        SelectChat(branch);
        PutInComposer(prompt);
        return true;
    }

    private async Task Regenerate(ChatMessage message)
    {
        if (Busy || chat is not { } conversation) return;
        int index = conversation.Messages.FindIndex(m => ReferenceEquals(m, message));
        if (index < 1) return;
        var question = conversation.Messages[index - 1];
        if (!Branch(question, question.Text)) return;
        if (question.HadImage)
        {
            Say(T("Das ursprüngliche Bild wurde nicht gespeichert. Hänge es vor dem Senden erneut an."));
            return;
        }
        if (composer is { } editor) await Send(editor);
    }

    private Action? updateImagePreview;

    private void ConfigureAttachment(Workspace item, ChatState state, Button attach, TextBox editor, Grid shell)
    {
        var menu = new ContextMenu { Style = StyleFor("ChatMenu"), Placement = PlacementMode.Top, PlacementTarget = attach };
        attach.ContextMenu = menu;
        attach.Click += (_, _) => { if (!Busy) menu.IsOpen = true; };
        var row = new DockPanel { Margin = new Thickness(26, 4, 26, 0), MaxWidth = 746 };
        var thumbnail = new Image { Height = 54, Width = 70, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 10, 0) };
        AddMenuAction(menu, T("Unterlagen importieren …"), () => Import(item));
        AddMenuAction(menu, T("Bild mitsenden …"), () =>
        {
            var picker = new OpenFileDialog { Filter = T("Bilder (*.jpg, *.jpeg, *.png)|*.jpg;*.jpeg;*.png") };
            if (picker.ShowDialog(this) == true) Choose(() => ChatImage.Read(picker.FileName));
        });
        var remove = IconAction(SymbolKind.Close, T("Bild entfernen"), () =>
        {
            if (Busy) return;
            state.Picture = null;
            Refresh();
            editor.Focus();
        });
        DockPanel.SetDock(remove, Dock.Right);
        row.Children.Add(remove);
        AutomationProperties.SetName(thumbnail, T("Angehängtes Bild"));
        row.Children.Add(thumbnail);
        var note = Text(T("Bild an OpenAI · Nur mit dieser Nachricht. Der Verlauf speichert den Text."), 12, "Secondary");
        note.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(note);
        Grid.SetRow(row, 1);
        shell.Children.Add(row);
        updateImagePreview = Refresh;
        Refresh();
        editor.PreviewKeyDown += (_, args) =>
        {
            if (Busy || args.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control) return;
            try
            {
                if (!Clipboard.ContainsImage() || Clipboard.ContainsText()) return;
                args.Handled = true;
                Choose(() => ChatImage.Prepare(Clipboard.GetImage() ?? throw new InvalidDataException("Kein Bild vorhanden.")));
            }
            catch (System.Runtime.InteropServices.ExternalException) { Say(T("Die Zwischenablage ist gerade nicht verfügbar."), true); }
        };

        void Refresh()
        {
            thumbnail.Source = state.Picture?.Preview;
            row.Visibility = state.Picture == null ? Visibility.Collapsed : Visibility.Visible;
        }
        void Choose(Func<ChatImage> read)
        {
            try
            {
                state.Picture = read();
                Refresh();
                editor.Focus();
            }
            catch (InvalidDataException error) { Say(T(error.Message), true); }
            catch (Exception) { Say(T("Dieses Bild konnte nicht geöffnet werden. Wähle eine PNG- oder JPEG-Datei."), true); }
        }
    }
}
