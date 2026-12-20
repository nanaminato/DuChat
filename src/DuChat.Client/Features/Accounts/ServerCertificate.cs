#if !__WASM__
namespace DuChat.Client;

public sealed partial class MainPage
{
    private static async Task<LanProfile.Certificate> InspectServer(LanProfile profile)
    {
#if __ANDROID__
        if (Droid.MainActivity.Foreground == null || !await Droid.MainActivity.Foreground.LocalAccess())
            throw new InvalidDataException(T("AllowLan"));
#endif
        try { return await profile.Inspect(); }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException or
            System.Security.Authentication.AuthenticationException or OperationCanceledException)
        {
            throw new InvalidDataException(T("CheckYourConnectionAndServer"), ex);
        }
    }

    private async Task<bool> CheckLoginCertificate(Uri origin)
    {
        var current = refreshLogin;
        if (await LanProfile.Load(origin) is not { } profile) return true;
        var info = await InspectServer(profile);
        if (current != refreshLogin || signedIn) return false;
        if (info.Accepted) return true;
        CertificatePanel(profile, info);
        return false;
    }

    private async Task ReviewCertificate(Uri origin)
    {
        if (await LanProfile.Load(origin) is not { } profile)
        {
            Toast(T("LanCertificateOnly"));
            return;
        }
        // Saved pins and address changes must remain accessible while the old IP is offline.
        if (profile.Pin.Length != 0 || signedIn) CertificatePanel(profile, null);
        else CertificatePanel(profile, await InspectServer(profile));
    }

    private void CertificatePanel(LanProfile profile, LanProfile.Certificate? info)
    {
        var box = Show(T("ServerCertificate"), back: signedIn ? Privacy : null);
        var page = sheetScroll;
        var source = api;
        bool Current() => Overlay.Visibility == Visibility.Visible && sheetScroll == page && source == api;
        box.Children.Add(Label(profile.Origin.GetLeftPart(UriPartial.Authority), 16, Ink, true, true));
        void Fingerprint(string hash)
        {
            box.Children.Add(Label("SHA-256", 13, Soft));
            var groups = Enumerable.Range(0, 8).Select(i => hash.Substring(i * 8, 8));
            var text = Label(string.Join("  ", groups), 14, Ink, true, true);
            text.IsTextSelectionEnabled = true;
            box.Children.Add(text);
        }

        if (info == null)
        {
            if (profile.Pin.Length > 0)
            {
                box.Children.Add(Label(T("TrustedHere"), 14, Link, wrap: true));
                Fingerprint(profile.Pin);
            }
            box.Children.Add(Option("\uE72C", T("CheckCertificate"), async () =>
            {
                var result = await InspectServer(profile);
                if (Current()) CertificatePanel(profile, result);
            }));
        }
        else
        {
            bool changed = profile.Pin.Length > 0 && profile.Pin != info.Fingerprint;
            if (changed) box.Children.Add(Label(T("CertificateChanged"), 15, Danger, true, true));
            if (!info.NameMatches) box.Children.Add(Label(T("CertificateAddressMismatch"), 14, Danger, wrap: true));
            box.Children.Add(Label($"{info.From.ToLocalTime():yyyy-MM-dd HH:mm} – {info.Until.ToLocalTime():yyyy-MM-dd HH:mm}", 13, Soft, wrap: true));
            Fingerprint(info.Fingerprint);
            if (info.Accepted) box.Children.Add(Label(T("TrustedHere"), 14, Link, wrap: true));
            else if (!info.CanTrust) box.Children.Add(Label(T("InvalidCertificate"), 14, Danger, wrap: true));
            else
            {
                box.Children.Add(Label(T("CheckFingerprint"), 14, Soft, wrap: true));
                var verified = Check(T("FingerprintMatches"), false);
                var trust = Primary(T("TrustCertificate"), async () =>
                {
                    if (verified.IsChecked != true || !Current()) return;
                    await profile.Trust(info);
                    if (signedIn) await Reset(true);
                    else await Close();
                    Toast(T("CertificateSaved"));
                });
                trust.IsEnabled = false;
                verified.Checked += (_, _) => trust.IsEnabled = true;
                verified.Unchecked += (_, _) => trust.IsEnabled = false;
                box.Children.Add(verified);
                box.Children.Add(trust);
            }
        }
        if (signedIn)
            box.Children.Add(Option("\uE70F", T("ChangeServer"), () => Ask(T("ChangeServerHint"), () => Reset(true))));
        if (profile.Pin.Length > 0)
            box.Children.Add(Option("\uE74D", T("ForgetCertificate"), () => Ask(T("ForgetCertificateHint"), async () =>
            {
                await profile.Forget();
                if (signedIn) await Reset(true);
                else await Close();
            }), danger: true));
        box.Children.Add(Option("\uE711", T("Cancel"), Close));
    }
}
#endif
