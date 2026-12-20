namespace DuChat.Client;

// Owned by one MainPage. All cache operations run on the UI dispatcher.
// Originals are compressed network bytes, never extra files or decoded bitmaps.
internal sealed class PreviewCache
{
    private const int ByteLimit = 12 * 1024 * 1024;
    private const int ItemLimit = 48;
    private readonly LinkedList<(string Path, byte[] Bytes)> recent = new();
    private readonly Dictionary<string, Transfer> pending = [];
    private int size;

    private sealed class Transfer
    {
        public readonly CancellationTokenSource Stop = new();
        public Task<byte[]> Result = null!;
        public int Readers;
    }

    public async Task<byte[]> Read(string path, Func<CancellationToken, Task<byte[]>> fetch, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        for (var node = recent.First; node != null; node = node.Next)
        {
            if (node.Value.Path != path) continue;
            recent.Remove(node);
            recent.AddFirst(node);
            return node.Value.Bytes;
        }

        if (!pending.TryGetValue(path, out var transfer))
        {
            transfer = new Transfer();
            transfer.Result = fetch(transfer.Stop.Token);
            pending[path] = transfer;
        }
        transfer.Readers++;
        try
        {
            var data = await transfer.Result.WaitAsync(cancel);
            if (pending.GetValueOrDefault(path) == transfer)
            {
                pending.Remove(path);
                if (data.Length is > 0 and <= ByteLimit)
                {
                    size += data.Length;
                    recent.AddFirst((path, data));
                    while (size > ByteLimit || recent.Count > ItemLimit)
                    {
                        size -= recent.Last!.Value.Bytes.Length;
                        recent.RemoveLast();
                    }
                }
            }
            return data;
        }
        finally
        {
            if (--transfer.Readers == 0)
            {
                if (pending.GetValueOrDefault(path) == transfer) pending.Remove(path);
                if (!transfer.Result.IsCompleted) transfer.Stop.Cancel();
                transfer.Stop.Dispose();
            }
        }
    }

    public void Remove(string path)
    {
        if (pending.Remove(path, out var transfer)) transfer.Stop.Cancel();
        for (var node = recent.First; node != null; node = node.Next)
        {
            if (node.Value.Path != path) continue;
            size -= node.Value.Bytes.Length;
            recent.Remove(node);
            break;
        }
    }

    public void Clear()
    {
        var active = pending.Values.ToArray();
        pending.Clear();
        recent.Clear();
        size = 0;
        foreach (var transfer in active) transfer.Stop.Cancel();
    }
}
