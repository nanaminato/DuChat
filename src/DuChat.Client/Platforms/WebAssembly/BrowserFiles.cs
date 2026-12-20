using System.Runtime.InteropServices.JavaScript;

namespace DuChat.Client;

internal static partial class BrowserFiles
{
    [JSImport("listenFiles", "duchat")]
    internal static partial void Listen(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.String>>] Action<double, string> receive);

    [JSImport("readIncomingFile", "duchat")]
    internal static partial Task<string> Read();
}
