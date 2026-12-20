using System.Text.Json;
namespace DuChat.Personal;

public sealed record Entry(string Id, string Peer, bool Sent, string Text, DateTime Time,
    bool Pending = false, long Size = -1, bool Saved = false);
internal sealed record Contact(string Name, string Address);
public sealed record PeerView(string Id, string Name, string Address, bool Trusted, bool Online, string? Code, bool Waiting);

internal sealed class Ledger
{
    public string Name { get; set; } = "";
    public Dictionary<string, Contact> Contacts { get; set; } = [];
    public List<Entry> Items { get; set; } = [];
    public static Ledger Parse(string value) => value == "" ? new() :
        JsonSerializer.Deserialize(value, WireJson.Default.Ledger) ?? throw new InvalidDataException();
    public string Encode() => JsonSerializer.Serialize(this, WireJson.Default.Ledger);
    public void Trim()
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);
        Items.RemoveAll(m => !m.Saved && m.Time < cutoff);
        var keep = Items.Where(m => !m.Saved && !m.Pending).TakeLast(200).ToHashSet();
        Items.RemoveAll(m => !m.Saved && !m.Pending && !keep.Contains(m));
    }
}
