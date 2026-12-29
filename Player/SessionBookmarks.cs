using System.Collections.Generic;

namespace DirtRadio;

// Owned by Radio on its UI thread. Retain immutable entries even after history rolls over.
internal sealed class SessionBookmarks
{
    public const int Capacity = 20;
    private readonly List<HistoryEntry> entries = new(Capacity);
    public IReadOnlyList<HistoryEntry> Entries => entries;
    public int Count => entries.Count;
    public int Revision { get; private set; }

    // Also queried by the remote on every UI pulse. Avoid allocating a closure per frame.
    private int IndexOf(ulong id, ulong album)
    {
        for (int i = 0; i < entries.Count; ++i)
            if (entries[i].Id == id && entries[i].Album == album) return i;
        return -1;
    }
    public bool Contains(ulong id, ulong album) => IndexOf(id, album) >= 0;

    public bool Toggle(HistoryEntry entry)
    {
        if (!Track.Ids(entry.Id, entry.Album)) return false;
        int index = IndexOf(entry.Id, entry.Album);
        ++Revision;
        if (index >= 0) {
            entries.RemoveAt(index);
            return false;
        }
        if (entries.Count == Capacity) entries.RemoveAt(0);
        entries.Add(entry);
        return true;
    }
}
