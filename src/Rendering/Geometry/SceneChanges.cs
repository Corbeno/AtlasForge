using Avalonia;

namespace AtlasForge.Rendering;

// Retain bounds only. A consumer that fell behind the journal must refresh its entire cache.
internal sealed class SceneChanges
{
    readonly (long Revision, Rect Bounds)[] history = new (long, Rect)[512];
    int next;
    int count;
    long floor;

    public void Reset(long revision)
    {
        count = 0;
        next = 0;
        floor = revision;
    }

    public void Add(long revision, Rect bounds)
    {
        if (count == history.Length)
            floor = history[next].Revision;
        else
            count++;
        history[next] = (revision, bounds);
        next = (next + 1) % history.Length;
    }

    public bool Intersects(long revision, Rect region)
    {
        if (revision < floor)
            return true;
        for (int i = 1; i <= count; i++)
        {
            var change = history[(next + history.Length - i) % history.Length];
            if (change.Revision <= revision)
                break;
            var box = change.Bounds;
            if (
                box.Left <= region.Right
                && box.Right >= region.Left
                && box.Top <= region.Bottom
                && box.Bottom >= region.Top
            )
                return true;
        }
        return false;
    }
}
