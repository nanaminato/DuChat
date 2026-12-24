using Windows.System;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private readonly Dictionary<string, string> drafts = [];
    private TextBox? input;
    private bool writable;
    private string renderedTarget = "";
    private sealed record DraftFile(string Name, long Size, Func<Task<Stream>>? Open, string BrowserId = "")
    {
        public static DraftFile FromBytes(string name, byte[] data) => new(name, data.Length,
            () => Task.FromResult<Stream>(new MemoryStream(data, writable: false)));
    }
    private DraftFile? pendingAttachment;
    private DraftFile? attachment
    {
        get => pendingAttachment;
        set
        {
#if __WASM__
            if (pendingAttachment is { BrowserId.Length: > 0 } old && old != value) BrowserFiles.Release(old.BrowserId);
#endif
            pendingAttachment = value;
        }
    }
    private string DraftKey => threadPath == "" ? selected : threadPath;

    private async Task Quote(JsonObject msg, bool edit)
    {
        await Close();
        editing = edit ? msg.Seq() : 0;
        reply = edit ? 0 : msg.Seq();
        if (edit) attachment = null;
        Composer();
        input?.Focus(FocusState.Programmatic);
    }

    private void Composer()
    {
        footer.Children.Clear();
        emojiHost.Children.Clear();
        emojiPanel = null;
        renderedTarget = Destination;
        writable = CanSend;
        if (!writable)
        {
            input = null;
            var bar = Stack(4, Label(thread.Flag("closed") ? T("CommentsClosed") : T("ReadOnly"), 14, Soft));

            footer.Children.Add(Box(bar, Paper, 0, 16, 12));
            return;
        }
        var key = DraftKey;
        var quote = messages.Find(m => m.Seq() == (editing > 0 ? editing : reply));
        var field = input = Input(T("Message"), editing > 0 ? quote.Str("text") : drafts.GetValueOrDefault(key, ""), 4000);
        field.Background = Paint(Paper);
        field.AcceptsReturn = true;
        field.MinHeight = 38;
        field.FontSize = Wide ? 14 : 16;
        field.Padding = new(5, 8, 5, 7);
        field.TextWrapping = TextWrapping.Wrap;
        field.MaxHeight = 132;
        field.TextChanged += (_, _) =>
        {
            if (editing != 0 || input != field) return;
            drafts[key] = field.Text;
            if (field.Text.Length == 0) StopTyping();
            else if (field.FocusState != FocusState.Unfocused) StartTyping();
        };
        field.LostFocus += (_, _) => { if (field == input) StopTyping(); };
        field.PreviewKeyDown += async (_, e) =>
        {
            static bool Down(VirtualKey key) => Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
#if !__WASM__ && !__ANDROID__
            if (e.Key == VirtualKey.V && Down(VirtualKey.Control) && AcceptAttachment)
            {
                var clip = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
                if (clip.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
                {
                    e.Handled = true;
                    await Run(() => PrepareFile(clip));
                    return;
                }
            }
#endif
            if (e.Key == VirtualKey.Up && field.Text.Length == 0 && editing == 0 && reply == 0 && attachment == null &&
                (thread != null || Room.Str("type") != "channel" || Room is { } room && Right(room, 2)) &&
                messages.LastOrDefault(m => m.Str("sender") == user && !m.Flag("deleted") && m.Str("text") != "") is { } recent)
            {
                e.Handled = true;
                await Run(() => Quote(recent, true));
                input?.Select(input.Text.Length, 0);
                return;
            }
            if (e.Key == VirtualKey.Enter && !OperatingSystem.IsAndroid() && !Down(VirtualKey.Shift)
                && Down(VirtualKey.Control) == prefs.Flag("ctrlSend"))
            {
                e.Handled = true;
                await Run(Send);
            }
        };
        var attach = Icon("\uE723", T("Attach"), async () =>
        {
            var owner = api;
            var file = await ChooseAttachment();
            if (file == null) return;
            if (owner == api && DraftKey == key && !sending) { attachment = file; Composer(); }
#if __WASM__
            else BrowserFiles.Release(file.BrowserId);
#endif
        });
        if (editing > 0) attach.Visibility = Visibility.Collapsed;
        var emoji = emojiPanel = new Grid { Visibility = Visibility.Collapsed };
        var picker = Icon("\uE899", T("Emoji"), () =>
        {
            if (emoji.Visibility == Visibility.Visible) emoji.Visibility = Visibility.Collapsed;
            else OpenEmoji(emoji, field);
            return Task.CompletedTask;
        });
        var send = Icon(editing > 0 ? "\uE73E" : "\uE724", T("Send"), Send, Link);
        if (chatActions && editing == 0)
        {
            send.RightTapped += (_, e) => { e.Handled = true; SendOptions(e.GetPosition(Safe)); };
            send.Holding += (_, e) =>
            {
                if (e.HoldingState == Microsoft.UI.Input.HoldingState.Started)
                {
                    e.Handled = true;
                    SendOptions(e.GetPosition(Safe));
                }
            };
        }
        var mic = Icon("\uE720", T("VoiceNote"), VoiceDialog);
        void ShowSendButton()
        {
            bool record = chatActions && editing == 0 && attachment == null && field.Text.Length == 0;
            mic.Visibility = record ? Visibility.Visible : Visibility.Collapsed;
            send.Visibility = record ? Visibility.Collapsed : Visibility.Visible;
        }
        ShowSendButton();
        field.TextChanged += (_, _) => ShowSendButton();
        var row = Row(1, attach, field, picker, mic, send);
        var stack = Stack(0);
        if (Wide)
        {
            emoji.Background = Paint(Paper);
            emoji.CornerRadius = new(10);
            emoji.Padding = new(6);
            emoji.BorderBrush = Paint(Line);
            emoji.BorderThickness = new(1);
            emoji.Margin = new(0, 0, 12, 8);
            emojiHost.Children.Add(emoji);
        }
        else stack.Children.Add(emoji);
        field.GotFocus += (_, _) => emoji.Visibility = Visibility.Collapsed;
        if (reply > 0 || editing > 0)
        {
            string title = editing > 0 ? T("Edit") : T("ReplyPrefix") + (quote == null ? "" : Author(quote));
            var line = Row(1, Glyph(editing > 0 ? "\uE70F" : "\uE97A", Link),
                QuotePreview(title, quote == null ? "" : Summary(quote)), Icon("\uE711", T("Cancel"), () =>
                { editing = reply = 0; Composer(); input?.Focus(FocusState.Programmatic); return Task.CompletedTask; }));
            line.ColumnSpacing = 12;
            line.Margin = new(11, 3, 0, 4);
            stack.Children.Add(line);
        }
        if (attachment is { } pendingFile)
        {
            var line = Row(0, FileCard(pendingFile.Name, pendingFile.Size), Icon("\uE711", T("Remove"), () =>
            { attachment = null; Composer(); input?.Focus(FocusState.Programmatic); return Task.CompletedTask; }));
            line.Margin = new(8, 4, 0, 4);
            stack.Children.Add(line);
        }
        stack.Children.Add(row);
        var area = Box(stack, Paper, 0, 4, Wide ? 3 : 6);
        area.BorderThickness = new(0, 1, 0, 0);
        area.BorderBrush = Paint(Line);
        footer.Children.Add(area);
    }

    private void SendOptions(Windows.Foundation.Point point)
    {
        var box = ContextActions(T("Send"), point);
        box.Children.Add(MenuItem("\uE724", T("Send"), async () => { await Close(); await SendMessage(false); }));
        box.Children.Add(MenuItem("\uE7ED", T("SendSilent"), async () => { await Close(); await SendMessage(true); }));
    }
}
