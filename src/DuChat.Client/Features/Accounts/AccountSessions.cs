namespace DuChat.Client;

public sealed partial class MainPage
{
    private bool extended;
    private string accountId = "";
    private JsonObject accounts = Obj();
    private readonly Dictionary<string, Dictionary<string, string>> parkedDrafts = [];

    private Task AccountList()
    {
        var box = Show(T("SwitchAccount"), dense: true);
        if (signedIn)
        {
            box.Children.Add(MenuItem("\uE73E", AccountName, Close, "@" + user));
            box.Children.Add(Divider());
        }
        foreach (var slot in accounts.Where(e => e.Key != scope).ToArray())
        {
            var entry = slot.Value!;
            var identity = ChatApi.ParseServer(entry.Str("server"));
            if (OperatingSystem.IsBrowser() && new Uri(Device.Origin) != identity) continue;
            var body = Stack(2, Label("@" + entry.Str("name"), 15, Ink, true), Label(identity.Authority, 13, Soft));
            var row = Row(1, Initial(entry.Str("name"), 40), body);
            row.ColumnSpacing = 14;
            var choose = Tap(row, async () =>
            {
                if (signedIn) await Park();
                var next = await ChatApi.Open(identity, entry.Str("cookie"));
                try
                {
                    if (OperatingSystem.IsBrowser()) await next.Call("accounts/" + entry.Id() + "/switch", Obj());
                    if ((await next.Call("me")).Id() != entry.Id()) throw new InvalidDataException(T("SessionExpired"));
                }
                catch (RequestError ex) when (ex.Status is 401 or 404)
                {
                    await next.DisposeAsync();
                    accounts.Remove(slot.Key);
                    await Device.Save("accounts", accounts.ToJsonString());
                    await AccountList();
                    Toast(T("SessionExpired"));
                    return;
                }
                await Reset(true);
                await api.DisposeAsync();
                api = next;
                prefs["server"] = identity.ToString().TrimEnd('/');
                await Device.Save("preferences", prefs.ToJsonString());
                await Enter();
            }, 20, 10, radius: 0);
            box.Children.Add(Row(0, choose, Icon("\uE711", T("ForgetAccount"), () => Ask(T("ForgetAccount") + " @" + entry.Str("name") + "?", async () =>
            {
                if (OperatingSystem.IsBrowser()) await api.Call("accounts/" + entry.Id() + "/forget", Obj());
                accounts.Remove(slot.Key);
                parkedDrafts.Remove(slot.Key);
                await Device.Save("accounts", accounts.ToJsonString());
                if (signedIn || accounts.Count > 0) await AccountList();
                else Login();
            }))));
        }
        if (signedIn)
            box.Children.Add(MenuItem("\uE710", T("AddAccount"), async () =>
            {
                await Park();
                await Reset(true);
            }));
        HelpText(box, T("AccountHint"));
        return Task.CompletedTask;
    }

    private async Task Park()
    {
        if (OperatingSystem.IsBrowser()) await api.Call("accounts/keep", Obj());
        accounts[scope] = Obj(("id", accountId), ("name", user), ("server", api.Origin.ToString()),
            ("cookie", OperatingSystem.IsBrowser() ? "" : api.Session));
        await Device.Save("accounts", accounts.ToJsonString());
    }
}
