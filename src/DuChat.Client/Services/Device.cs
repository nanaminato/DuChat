using System.Text;
using System.Security.Cryptography;
#if __WASM__
using System.Runtime.InteropServices.JavaScript;
#endif

namespace DuChat.Client;

internal static partial class Device
{
#if __WASM__
    [JSImport("notify","duchat")] internal static partial void Notify();
#elif __ANDROID__
    internal static void Notify()
    {
        var context=Android.App.Application.Context;
        var uri=Android.Media.RingtoneManager.GetDefaultUri(Android.Media.RingtoneType.Notification);
        Android.Media.RingtoneManager.GetRingtone(context,uri)?.Play();
    }
#else
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool MessageBeep(uint type);
    internal static void Notify() { if (OperatingSystem.IsWindows()) MessageBeep(0x40); }
#endif
    public static string LanguageTag => OperatingSystem.IsBrowser() && browserLanguage.Length > 0
        ? browserLanguage : System.Globalization.CultureInfo.CurrentUICulture.Name;
    private static string browserLanguage = "";
    public static string Origin = "http://127.0.0.1:5190";
    public static string Target = "";
    public static string Scope(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static async Task Initialize()
    {
#if __WASM__
        await JSHost.ImportAsync("duchat", "/duchat.js");
        Origin = Address();
        browserLanguage = BrowserLanguage();
        Target = Query();
#else
        if (LanProfile.DefaultOrigin is { } lan) Origin = lan.GetLeftPart(UriPartial.Authority);
        await Task.CompletedTask;
#endif
    }
#if __WASM__
    [JSImport("openLive","duchat")] internal static partial void OpenLive(string path);
    [JSImport("language","duchat")] internal static partial string BrowserLanguage();
    [JSImport("address","duchat")] internal static partial string Address();
    [JSImport("query","duchat")] internal static partial string Query();
    [JSImport("read","duchat")] internal static partial Task<string> Read(string key);
    [JSImport("save","duchat")] internal static partial Task Save(string key, string value);
    [JSImport("push","duchat")] internal static partial Task<string> Push(string key);
#else
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DuChat", "v1");
    public static FileStream LockPersonal()
    {
        Directory.CreateDirectory(Root);
        return new FileStream(Path.Combine(Root, "personal.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    private static readonly SemaphoreSlim mutex = new(1, 1);
    public static async Task<string> Read(string key, bool strict = false)
    {
        await mutex.WaitAsync();
        try
        {
            var path = Path.Combine(Root, Scope(key));
            return File.Exists(path) ? Encoding.UTF8.GetString(Crypt(await File.ReadAllBytesAsync(path), false)) : "";
        }
        catch (Exception ex) when (!strict && ex is not OutOfMemoryException) { return ""; }
        finally { mutex.Release(); }
    }
    public static async Task Save(string key, string value)
    {
        await mutex.WaitAsync();
        try
        {
            Directory.CreateDirectory(Root);
            var path = Path.Combine(Root, Scope(key));
            if (value == "") { File.Delete(path); return; }
            await File.WriteAllBytesAsync(path + ".tmp", Crypt(Encoding.UTF8.GetBytes(value), true));
            File.Move(path + ".tmp", path, true);
        }
        finally { mutex.Release(); }
    }
    internal static byte[] Crypt(byte[] bytes, bool write)
    {
#if __ANDROID__
        const string alias = "DuChat.local.v1";
        using var store = Java.Security.KeyStore.GetInstance("AndroidKeyStore")!;
        store.Load(null);
        if (!store.ContainsAlias(alias))
        {
            using var generator = Javax.Crypto.KeyGenerator.GetInstance("AES","AndroidKeyStore")!;
            using var builder = new Android.Security.Keystore.KeyGenParameterSpec.Builder(alias,
                Android.Security.Keystore.KeyStorePurpose.Encrypt | Android.Security.Keystore.KeyStorePurpose.Decrypt);
            generator.Init(builder.SetBlockModes("GCM")!.SetEncryptionPaddings("NoPadding")!.Build()!);
            generator.GenerateKey();
        }
        using var key = store.GetKey(alias,null);
        using var cipher = Javax.Crypto.Cipher.GetInstance("AES/GCM/NoPadding")!;
        if (write)
        {
            cipher.Init(Javax.Crypto.CipherMode.EncryptMode,key);
            return [..cipher.GetIV()!, ..cipher.DoFinal(bytes)!];
        }
        cipher.Init(Javax.Crypto.CipherMode.DecryptMode,key,new Javax.Crypto.Spec.GCMParameterSpec(128,bytes[..12]));
        return cipher.DoFinal(bytes[12..])!;
#else
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        return write ? ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser)
                     : ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
#endif
    }
#endif
}
