namespace DuChat.Client;

internal static class Wire
{
    public static string Str(this JsonNode? n, string key) => n?[key]?.ToString() ?? "";
    public static bool Flag(this JsonNode? n, string key) => n?[key]?.GetValue<bool>() == true;
    public static long Num(this JsonNode? n, string key) => long.TryParse(n.Str(key), out var i) ? i : 0;
    public static IEnumerable<JsonObject> Rows(this JsonNode? n) => n is JsonArray a ? a.OfType<JsonObject>() : [];

    public static JsonObject Obj(params (string Key, JsonNode? Value)[] fields)
    {
        var obj = new JsonObject();
        foreach (var f in fields) obj[f.Key] = f.Value;
        return obj;
    }

    public static JsonArray Strings(IEnumerable<string> names)
    {
        var a = new JsonArray();
        foreach (var s in names) a.Add((JsonNode?)s);
        return a;
    }

    public static string Escape(string s) => Uri.EscapeDataString(s.Trim());
    public static string Id(this JsonNode n) => n.Str("id");
    public static long Seq(this JsonNode n) => n.Num("sequence");
    public static string Stamp(this JsonNode n, string key = "sentAt") =>
        DateTimeOffset.TryParse(n.Str(key), out var dt) ? dt.LocalDateTime.ToString(
            dt.LocalDateTime.Date == DateTime.Today ? "HH:mm" : Locale == "es" ? "dd/MM HH:mm" : "MM/dd HH:mm", Culture) : "";
    public static JsonObject Parse(string value) => value.Length == 0 ? Obj() : JsonNode.Parse(value)!.AsObject();
}
