namespace DuChat.Client;

public sealed partial class MainPage
{
    private bool draining, sending;
    private JsonObject outbox = Obj();
    private Task Send() => Overlay.Visibility == Visibility.Visible ? Task.CompletedTask :
        SendMessage(chatActions && prefs.Flag("silentSend"));

    private async Task SendMessage(bool silent)
    {
        if (sending || input == null || !CanSend) return;
        string text = input.Text.Trim();
        if (text == "" && attachment == null && editing == 0) return;
        var origin = api;
        var key = DraftKey;
        var owner = scope;
        StopTyping();
        sending = true;
        try
        {
            if (editing > 0)
            {
                await api.Call($"rooms/{Destination}/messages/{editing}/edit", Obj(("text", text)));
                if (key != DraftKey || origin != api) return;
                editing = 0;
                Composer();
                await Fetch();
                return;
            }
            var id = Guid.NewGuid().ToString();
            long root = reply > 0 ? reply : thread.Num("rootSequence");
            var item = Obj(("id", id), ("room", Destination), ("thread", threadPath), ("text", text), ("replyTo", root > 0 ? root : null));
            if (silent) item["silent"] = true;
            if (attachment is { } file)
            {
                item["name"] = file.Name;
                item["size"] = file.Size;
                var parts = new TransferParts(owner, id);
                try { await Stage(file, parts, () => origin == api && signedIn && key == DraftKey && attachment == file); }
                catch { await parts.Remove(); throw; }
                if (api != origin || !signedIn || key != DraftKey || attachment != file) { await parts.Remove(); return; }
            }
            outbox[id] = item;
            try { await Persist(); }
            catch
            {
                if (origin == api) outbox.Remove(id);
                if (item.Num("size") > 0) await new TransferParts(owner, id).Remove();
                throw;
            }
            if (key == DraftKey && api == origin)
            {
                unreadAfter = -1;
                locateUnread = false;
                drafts.Remove(key);
                reply = 0;
                attachment = null;
                if (item.Str("name") != "" || root > 0 || jump > 0) { jump = 0; Composer(); }
                else if (input != null) input.Text = "";
                input?.Focus(FocusState.Programmatic);
                history.ChangeView(null, history.ScrollableHeight, null, true);
                DrawMessages();
            }
        }
        finally { sending = false; }
        await Drain();
    }

    private Task Persist() => Device.Save(scope, outbox.ToJsonString());

    private async Task Drain()
    {
        if (offlineStart || draining || !signedIn || outbox.Count == 0) return;
        draining = true;
        var source = api;
        var owner = scope;
        try
        {
            while (signedIn && source == api && outbox.Select(p => p.Value).OfType<JsonObject>().FirstOrDefault(x => !x.Flag("failed") && !x.Flag("paused")) is { } item)
            {
                try
                {
                    var id = item.Id();
                    var body = Obj(("clientId", id), ("text", item.Str("text")), ("replyTo", item["replyTo"]?.DeepClone()));
                    if (item.Flag("silent")) body["silent"] = true;
                    var parts = new TransferParts(owner, id);
                    if (item.Num("size") > 0)
                    {
                        bool Active() => signedIn && api == source && !item.Flag("paused") && outbox.ContainsKey(id);
                        if (!await source.SendParts(item, parts, Active, percent =>
                        {
                            if (!Active() || percent == item.Num("progress")) return;
                            item["progress"] = percent;
                            if (Destination == item.Str("room")) DrawMessages();
                        })) continue;
                        body["attachmentId"] = id;
                    }
                    await source.Call($"rooms/{item.Str("room")}/messages", body);
                    if (source != api) return;
                    outbox.Remove(id);
                    await Persist();
                    if (item.Num("size") > 0) await parts.Remove();
                    if (api == source && item.Str("room") == Destination && jump == 0) await Fetch();
                    Signal("roomChanged");
                }
                catch (InvalidDataException ex)
                {
                    if (source != api) return;
                    item["failed"] = true;
                    await Persist();
                    Toast(ex.Message);
                    DrawMessages();
                }
                catch (RequestError ex) when (ex.Status is >= 400 and < 500 and not 401 and not 429)
                {
                    if (source != api) return;
                    item["failed"] = true;
                    await Persist();
                    Toast(ex.Status == 403 ? T("MessageRejected") : ErrorMessage(ex));
                    DrawMessages();
                }
                catch (Exception ex) when (ex is TaskCanceledException or HttpRequestException or RequestError { Status: >= 500 })
                {
                    Toast(T("OfflineWillRetry"));
                    return;
                }
            }
        }
        finally { draining = false; }
    }

    private Task Pending(JsonObject item)
    {
        var panel = Show(T("Outbox"));
        panel.Children.Add(Label(item.Str("text") + " " + item.Str("name"), 15, wrap: true));
        if (item.Num("size") > 0 && !item.Flag("paused") && !item.Flag("failed"))
            panel.Children.Add(Option("\uE769", T("MediaPause"), async () =>
            { item["paused"] = true; await Persist(); await Close(); DrawMessages(); }));
        else panel.Children.Add(Option("\uE72C", item.Flag("paused") ? T("ResumeTransfer") : T("Retry"), async () =>
        {
            item["paused"] = false;
            item["failed"] = false;
            await Persist();
            await Close();
            DrawMessages();
            await Drain();
        }));
        if (!draining) panel.Children.Add(Option("\uE74D", T("Remove"), async () =>
        {
            var parts = new TransferParts(scope, item.Id());
            outbox.Remove(item.Id());
            await Persist();
            if (item.Num("size") > 0) await parts.Remove();
            await Close();
            DrawMessages();
        }, danger: true));
        return Task.CompletedTask;
    }
}
