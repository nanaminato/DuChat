using Windows.System;
using Microsoft.UI.Xaml.Input;

namespace DuChat.Client;

public sealed partial class MainPage
{
    private FrameworkElement Bubble(JsonObject room, JsonObject msg, bool joined, bool more)
    {
        bool own = msg.Str("sender") == user;
        bool visual = IsVisual(msg);
        var box = Stack(3);
        if (!joined && !own && room.Str("type") != "direct") box.Children.Add(Label(msg.Str("sender"), 13, SenderColor(msg.Str("sender")), true));
        if (msg.Str("forwardedFrom") != "")
        {
            var source = Chats.FirstOrDefault(r => r.Id() == msg.Str("savedFrom"));
            if (source != null && msg.Num("savedSequence") > 0)
                box.Children.Add(Tap(Label(T("From") + Title(source) + "  ↗", 13, Link, true),
                    () => Open(source.Id(), msg.Num("savedSequence")), 1, 2));
            else box.Children.Add(Label(T("From") + msg.Str("forwardedFrom"), 13, Link));
        }
        if (msg.Num("replyTo") is > 0 and var quote)
        {
            var original = messages.Find(m => m.Seq() == quote);
            box.Children.Add(Tap(original == null ? Label(T("ReplyNumber") + quote, 13, Link) : QuotePreview(Author(original), Summary(original)),
                () => Open(msg.Str("roomId"), quote), 7, 4, (Dark ? "40" : "16") + Accent, 6));
        }
        if (msg["attachment"] is JsonObject voice && voice.Str("mime") == "audio/wav" && !msg.Flag("deleted"))
        {
            var origin = api;
            box.Children.Add(VoicePlayer(voice.Num("size"), () => origin.Bytes(MessagePath(msg) + "/attachment")));
        }
        else if (msg["attachment"] is JsonObject file && !msg.Flag("deleted"))
        {
            var preview = Stack(4);
            if (visual && file.Str("mime").StartsWith("image/"))
            {
                var picture = Box(new ProgressRing { Width = 24, Height = 24, IsActive = true }, Field, 10);
                picture.Width = Math.Clamp(ChatWidth * (Wide ? .46 : .60), 116, 318);
                picture.Height = picture.Width * .65;
                if (file.Str("name").StartsWith("duchat-emoji-")) picture.Width = picture.Height = 58;
                else if (file.Str("name").StartsWith("duchat-sticker-")) picture.Width = picture.Height = 136;
                preview.Children.Add(picture);
                if (file.Str("mime") == "image/gif") preview.Children.Add(Label(AnimateStickers ? "▶ GIF" : "GIF", 12, Link, true));
                if (AutoPhoto(room)) picture.Loaded += (_, _) => _ = Picture(picture, MessagePath(msg) + "/thumbnail");
                else picture.Child = Glyph("\uE896", Link, 28);
            }
            else if (visual && extended && file.Str("mime").StartsWith("video/"))
            {
                var poster = VideoPoster(msg, AutoPhoto(room));
                poster.Width = Math.Clamp(ChatWidth * (Wide ? .46 : .60), 116, 318);
                poster.Height = poster.Width * 9 / 16;
                preview.Children.Add(poster);
                preview.Children.Add(Label(file.Str("name"), 13, Link, wrap: true));
            }
            else preview.Children.Add(FileCard(file.Str("name"), file.Num("size")));
            if (visual) box.Children.Add(preview);
            else box.Children.Add(Tap(preview, () => Download(msg), 0, 1));
        }
        TextBlock? body = null;
        if (msg["attachment"] == null && !msg.Flag("deleted") && !prefs.Flag("smallEmoji") &&
            msg.Str("text") is { Length: <= 3 and > 0 } single && SingleEmoji.Contains(single))
            box.Children.Add(EmojiMark(single, MessageSize * 2.5));
        else if (msg.Str("text") != "" || msg.Flag("deleted"))
        {
            body = LinkText(msg.Flag("deleted") ? Summary(msg) : msg.Str("text"), MessageSize,
                msg.Flag("deleted") ? Soft : Ink);
            box.Children.Add(body);
        }
        if (!msg.Flag("deleted") && (msg.Flag("discussionRoot") || (thread == null && counts.ContainsKey(msg.Seq()))))
        {
            var info = counts.GetValueOrDefault(msg.Seq());
            var caption = info == null ? T("Discussion") : CommentCount(info.Num("count")) +
                (info.Num("unread") > 0 ? " · " + info.Num("unread") + T("UnreadSuffix") : "") + (info.Flag("closed") ? T("Closed") : "");
            box.Children.Add(Tap(Label(caption, 13, Link, true), () => Comments(room, msg.Seq()), 2, 4));
        }
        string time = (msg.Flag("edited") ? T("Edited") : "") + msg.Stamp().Split(' ').Last();
        var meta = Across(5, Label(time, 11, own ? Palette.Colors.Receipt : Soft));
        if (own)
        {
            meta.Children.Add(Glyph("\uE73E", Palette.Colors.Receipt, 12));
            if (room.Str("type") == "direct" && room.Num("peerRead") >= msg.Seq())
            {
                var second = Glyph("\uE73E", Palette.Colors.Receipt, 12);
                second.Margin = new(-12, 0, 0, 0);
                meta.Children.Add(second);
            }
        }

        meta.HorizontalAlignment = HorizontalAlignment.Right;
        if (body != null && box.Children.Last() == body && msg.Str("text").Length <= 32 && !msg.Str("text").Contains('\n'))
        {
            box.Children.Remove(body);
            var line = Row(0, body, meta);
            line.ColumnSpacing = 12;
            meta.VerticalAlignment = VerticalAlignment.Bottom;
            box.Children.Add(line);
        }
        else box.Children.Add(meta);
        if (msg["reactions"] is JsonArray reactions && reactions.Count > 0 && thread == null)
        {
            var badges = Across(4);
            foreach (var item in reactions.Rows())
            {
                string symbol = item.Str("symbol");
                bool mine = item.Flag("mine");
                badges.Children.Add(Tap(Across(3, EmojiMark(symbol, 13, mine ? "FFFFFF" : Link), Label(item.Num("count").ToString(), 12, mine ? "FFFFFF" : Link)),
                    () => React(msg, symbol), 7, 3, mine ? Accent : "20" + Accent, 12));
            }
            box.Children.Add(HorizontalScroll(badges));
        }
        bool right = own && !(Wide && prefs.Flag("leftAlign"));
        string color = own ? Palette.Colors.Outgoing : Paper;
        bool quickReact = prefs.Flag("doubleReact") && messageLibrary && thread == null && !msg.Flag("deleted");
        bool quickReply = (prefs.Flag("doubleReply") || messageLibrary && !quickReact) && CanSend && !msg.Flag("deleted");
        var b = Tap(box, () => visual ? ViewMedia(messages, msg) :
            Wide || quickReact || quickReply ? Task.CompletedTask : Actions(msg), 11, 6,
            msg.Seq() == jump && unreadAfter < 0 ? Dark ? "55492B" : "FFF0B7" : color, 14);
        if (!visual && (quickReply || quickReact || Wide))
        {
            b.DoubleTapped += (_, e) =>
            {
                e.Handled = true;
                if (quickReact) _ = Run(() => React(msg, QuickReaction));
                else if (CanSend && !msg.Flag("deleted")) _ = Run(() => Quote(msg, false));
            };
            b.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter) { e.Handled = true; _ = Actions(msg); }
            };
        }
        b.CornerRadius = right ? new(14, joined ? 5 : 14, more ? 5 : 3, 14) : new(joined ? 5 : 14, 14, 14, more ? 5 : 3);
        b.MaxWidth = Math.Clamp(ChatWidth * (Wide ? .68 : .79), 156, 540);
        b.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        if (!Wide && CanSend && !msg.Flag("deleted")) Swipe(b, () => Quote(msg, false));
        b.RightTapped += (_, e) => { e.Handled = true; _ = Actions(msg, e.GetPosition(Safe)); };
        b.Holding += (_, e) => { if (e.HoldingState == Microsoft.UI.Input.HoldingState.Started) { e.Handled = true; _ = Actions(msg); } };
        var content = HoverTools(b, msg, right);
        if (right || !Wide && room.Str("type") is not ("group" or "topic")) return content;
        var avatar = own ? AccountAvatar(33) : room.Str("type") == "direct" ? Avatar(room, 33) : Initial(msg.Str("sender"), 33);
        if (more) avatar.Opacity = 0;
        avatar.VerticalAlignment = VerticalAlignment.Bottom;
        FrameworkElement badge = avatar;
        if (!more && !Selecting && thread == null && msg.Str("sender") is { Length: > 0 } sender)
        {
            badge = Tap(avatar, () => SenderProfile(room, sender), 0, 0, radius: 17);
            badge.VerticalAlignment = VerticalAlignment.Bottom;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(badge, sender);
        }
        var row = Row(1, badge, content);
        row.ColumnSpacing = 8;
        return row;
    }

    private static string SenderColor(string name)
    {
        string[] colors = Dark ? ["FF978A", "8BC7FF", "7FDDAB", "D4AEFF", "F9C378", "70DDDA"] :
            ["CC4D40", "2675AC", "288862", "8560BD", "AD651E", "108386"];
        int id = 0;
        foreach (char c in name) id = (id * 31 + c) % colors.Length;
        return colors[id];
    }
}
