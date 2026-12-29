using Avalonia;

namespace AtlasForge;

partial class Editor
{
    internal readonly record struct FloatingBounds(int X, int Y, double Width, double Height)
    {
        // Positions are physical pixels. Window sizes are logical.
        internal FloatingBounds Fit(PixelRect area, double scale)
        {
            var width = Math.Clamp(Width, 330, Math.Max(330, area.Width / scale));
            var height = Math.Clamp(Height, 280, Math.Max(280, area.Height / scale));
            var right = Math.Max(area.X, area.Right - (int)Math.Ceiling(width * scale));
            var bottom = Math.Max(area.Y, area.Bottom - (int)Math.Ceiling(height * scale));
            return new(Math.Clamp(X, area.X, right), Math.Clamp(Y, area.Y, bottom), width, height);
        }
    }

    internal class TabGroup
    {
        public string? Active { get; set; }
        public List<string> Panels { get; init; } = [];

        internal int Rank(string id)
        {
            var index = Panels.IndexOf(id);
            return index < 0 ? int.MaxValue : index;
        }

        internal void InsertTab(string id, IEnumerable<string> visible, string anchor, bool before)
        {
            // Preserve slots for hidden tabs and adopt the visible order on the first manual drop.
            Panels.Remove(id);
            foreach (var sibling in visible)
                if (sibling != id && !Panels.Contains(sibling))
                    Panels.Add(sibling);
            var index = Panels.IndexOf(anchor);
            Panels.Insert(
                index < 0 ? Panels.Count
                    : before ? index
                    : index + 1,
                id
            );
        }
    }

    internal sealed class DockRow : TabGroup
    {
        // The home row receives panels without a saved group, including new plugins.
        public bool Home { get; init; }
        public double Weight { get; set; } = 1;
    }

    internal sealed record DockLayout(
        Dictionary<string, DockSide> Positions,
        Dictionary<DockSide, double> Sizes
    )
    {
        public Dictionary<string, FloatingBounds> Floating { get; init; } = [];
        public List<TabGroup> FloatingGroups { get; init; } = [];
        public Dictionary<string, bool> Visibility { get; init; } = [];
        public Dictionary<DockSide, List<DockRow>> Rows { get; init; } = [];

        internal TabGroup? FloatingGroup(string id) =>
            FloatingGroups.FirstOrDefault(row => row.Panels.Contains(id));

        internal void LeaveFloatingGroup(string id)
        {
            if (FloatingGroup(id) is not { } group)
                return;
            group.Panels.Remove(id);
            if (group.Panels.Count < 2)
                FloatingGroups.Remove(group);
        }

        internal static DockLayout Read(PluginPreferences preferences)
        {
            var saved = preferences.Get<DockLayout?>(LayoutKey, null);
            if (
                saved
                is not {
                    Positions: not null,
                    Sizes: not null,
                    Floating: not null,
                    FloatingGroups: not null,
                    Rows: not null,
                    Visibility: not null
                }
            )
                return new([], []);
            saved.ValidateGroups();
            return saved;
        }

        internal DockSide Position(string id, DockSide fallback) =>
            Positions.TryGetValue(id, out var side) && Enum.IsDefined(side) ? side : fallback;

        internal bool IsFloating(string id, DockDefaults defaults) =>
            Floating.ContainsKey(id)
            || defaults.Floating && (!Positions.TryGetValue(id, out var side) || !Enum.IsDefined(side));

        internal double Size(DockSide side)
        {
            var fallback = side switch
            {
                DockSide.Bottom => 240,
                DockSide.Right => UiMetrics.InspectorWidth,
                _ => 320,
            };
            return Sizes.TryGetValue(side, out var size) && double.IsFinite(size) && size > 0
                ? size
                : fallback;
        }

        internal List<DockRow> Stack(DockSide side)
        {
            if (!Rows.TryGetValue(side, out var rows) || rows == null)
                Rows[side] = rows = [new() { Home = true }];
            return rows;
        }

        internal DockRow RowFor(string id, DockSide side)
        {
            var rows = Stack(side);
            return rows.FirstOrDefault(row => row.Panels.Contains(id)) ?? rows.First(row => row.Home);
        }

        void ValidateGroups()
        {
            // A panel can remember a dock position while floating, but can only
            // belong to one floating window and one row on its dock edge.
            var seen = new HashSet<string>();
            FloatingGroups.RemoveAll(group => group?.Panels == null);
            foreach (var group in FloatingGroups)
                group.Panels.RemoveAll(id =>
                    string.IsNullOrEmpty(id) || !Floating.ContainsKey(id) || !seen.Add(id)
                );
            FloatingGroups.RemoveAll(group => group.Panels.Count < 2);
            foreach (var (side, rows) in Rows.ToArray())
            {
                if (
                    rows == null
                    || rows.Any(row =>
                        row?.Panels == null || !(row.Weight > 0) || !double.IsFinite(row.Weight)
                    )
                    || rows.Count(row => row.Home) != 1
                    || side == DockSide.Bottom && rows.Count > 1
                )
                {
                    Rows.Remove(side);
                    continue;
                }
                seen.Clear();
                foreach (var row in rows)
                    row.Panels.RemoveAll(id => string.IsNullOrEmpty(id) || !seen.Add(id));
                rows.RemoveAll(row => !row.Home && row.Panels.Count == 0);
            }
        }
    }
}
