namespace DuChat.Client;

public sealed partial class MainPage
{
    private async Task Notifications()
    {
        var box = SettingsPage(T("AlertsSounds"), Settings);
        string[] keys = ["direct", "groups", "channels", "preview", "sound"];
        var labels = T("NotificationLabels").Split(',');
        void AccountSwitch(int i, string icon)
        {
            string key = keys[i];
            SwitchRow(box, labels[i], settings["notifications"].Flag(key),
                enabled => SetAccountOption("notifications", key, enabled), icon);
        }
        GroupLabel(box, T("InAppAlerts"));
        LocalSwitch(box, "hideAlerts", T("ShowAlerts"), true);
        AccountSwitch(4, "\uE767");
        AccountSwitch(3, "\uE890");
        box.Children.Add(Divider(7));
        GroupLabel(box, T("ChatTypes"));
        AccountSwitch(0, "\uE77B");
        AccountSwitch(1, "\uE716");
        AccountSwitch(2, "\uE789");
        if (extended)
        {
            SwitchRow(box, T("ReceiveCalls"), settings["privacy"]?["allowCalls"] == null || settings["privacy"].Flag("allowCalls"),
                enabled => SetAccountOption("privacy", "allowCalls", enabled), "\uE717");
            box.Children.Add(MenuItem("\uE7ED", T("MutedChats"), MutedChats));
        }
        box.Children.Add(Divider(7));
        GroupLabel(box, T("BadgeCount"));
        LocalSwitch(box, "omitMuted", T("CountMuted"), true, UpdateUnreadCount);
        LocalSwitch(box, "countChats", T("CountMessages"), true, UpdateUnreadCount);
        HelpText(box, T("BadgeHelp"));
#if __WASM__
        var info=await api.Call("settings/push");
        bool enabled=info.Flag("subscribed");
        box.Children.Add(Option("\uE7F4",enabled ? T("DisableWebPush") : T("EnableWebPush"),async () =>
        {
            var sub=await Device.Push(enabled ? "" : info.Str("publicKey"));
            if(!enabled && sub=="") { Toast(T("AllowNotificationsFirst")); return; }
            var data=Parse(sub);
            data["language"]=TextCatalog.PushLanguage;
            await Change(enabled ? "settings/push/remove":"settings/push",data);
        }));
#elif __ANDROID__
        bool enabled=await Device.Read("push")==scope;
        box.Children.Add(Option("\uE7F4",enabled ? T("DisableAndroidPush") : T("EnableAndroidPush"),async () =>
        {
            await Droid.PushService.Configure(api,scope,!enabled);
            await Close();
        }));
#else
        await Task.CompletedTask;
#endif
    }
}
