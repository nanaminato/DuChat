namespace DuChat.Personal;

public static class LocalDestination
{
    // The temporary file and its final name share a directory, so publication
    // needs no additional copy. Never truncate a pre-existing download.
    public static Destination Create(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        string safe = PersonalNode.SafeName(name);
        var partial = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part");
        var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        return new Destination(stream, () =>
        {
            for (int index = 0; ; index++)
            {
                var file = index == 0 ? safe : $"{Path.GetFileNameWithoutExtension(safe)} ({index}){Path.GetExtension(safe)}";
                var path = Path.Combine(folder, file);
                try { File.Move(partial, path, false); break; }
                catch (IOException) when (File.Exists(path) && index < 9999) { }
            }
            return Task.CompletedTask;
        }, () => { File.Delete(partial); return Task.CompletedTask; });
    }
}
