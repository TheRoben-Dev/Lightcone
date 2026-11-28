using Godot;
using Lightcone.App.Ui;
using Lightcone.Host.Library;

namespace Lightcone.App.Screens;

/// <summary>
/// One section of the library (Movies, Shows, Music). Controller mode: a poster grid, Y changes
/// the sort. Desktop mode: a toolbar with sort and a grid / list switch; the list is a table
/// whose column headers sort it. Both read the same <see cref="MediaLibrary.Section"/>.
/// </summary>
public partial class LibraryScreen : Screen
{
    private readonly MediaKind _kind;
    private readonly string _title;
    private SortKey _sort = SortKey.Title;
    private bool _descending;
    private bool _collections;
    private Control? _first;
    private VirtualGrid? _grid;
    private Label? _count;

    // The filter sticks per section while the app runs (switching tabs rebuilds the page).
    private static readonly Dictionary<MediaKind, WatchFilter> FilterOf = new();

    private WatchFilter Filter => HasCollections ? FilterOf.GetValueOrDefault(_kind) : WatchFilter.All;

    private void SetFilter(WatchFilter f)
    {
        FilterOf[_kind] = f;
        Rebuild();
        App.UpdateChrome();
    }

    private void SetSort(SortKey key)
    {
        _descending = key == _sort ? !_descending : key is SortKey.Added or SortKey.Year;
        _sort = key;
        Rebuild();
        App.UpdateChrome();
    }

    private void OpenViewOptions() => App.Push(new ViewOptionsPage(Sorts, () => (_sort, _descending, Filter), SetSort, HasCollections ? SetFilter : null));

    /// <summary>Movies and Shows can list their collections instead of every title.</summary>
    private bool HasCollections => _kind is MediaKind.Movie or MediaKind.Show;

    private static readonly (SortKey Key, string Label)[] Sorts =
    [
        (SortKey.Title, "Title"), (SortKey.Year, "Year"), (SortKey.Added, "Date added"), (SortKey.Duration, "Length"),
    ];

    public LibraryScreen(MediaKind kind, string title)
    {
        _kind = kind;
        _title = title;
        if (kind != MediaKind.Album)
        {
            (_sort, _descending) = (SortKey.Added, true);
        }
    }

    public override IEnumerable<(string Action, string Label)> Hints =>
        _collections
            ? [(Pad.Tertiary, "All " + _title.ToLowerInvariant()), (Pad.Switch, "Search")]
            : HasCollections
                ? [(Pad.Secondary, "Sort & filter"), (Pad.Tertiary, "Collections"), (Pad.Switch, "Search")]
                : [(Pad.Secondary, "Sort"), (Pad.Switch, "Search")];

    private bool ListView => Desktop && Host.Settings.DesktopView == "list";

    private IReadOnlyList<MediaItem> Query() =>
        _collections ? Host.Library.Collections(_kind) : Host.Library.Section(_kind, _sort, _descending, Filter);

    private static string CountText(int n, bool collections) =>
        $"{n} {(collections ? (n == 1 ? "collection" : "collections") : n == 1 ? "item" : "items")}";

    protected override void Build()
    {
        _first = null;
        _grid = null;
        _count = null;
        var items = Query();
        var filterLabel = Filter == WatchFilter.All ? null : ViewOptionsPage.Filters.First(f => f.Key == Filter).Label;
        var col = Column(Desktop ? 12 : 16);
        AddChild(col);
        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 14);
        col.AddChild(head);
        var heading = _collections ? $"{_title} · Collections" : filterLabel != null ? $"{_title} · {filterLabel}" : _title;
        head.AddChild(UiTheme.Label(UiTheme.Mono ? Loc.Upper(heading) : heading, Desktop ? UiTheme.TitleSize - 8 : UiTheme.TitleSize - 4, UiTheme.Text));
        var count = UiTheme.Label(CountText(items.Count, _collections), UiTheme.SmallSize + 1, UiTheme.Dim);
        count.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(count);
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        if (Desktop)
        {
            BuildToolbar(head);
        }
        else if (!_collections)
        {
            var sortLabel = UiTheme.Label($"Sorted by {Sorts.First(s => s.Key == _sort).Label.ToLowerInvariant()}{(_descending ? ", newest first" : "")}", UiTheme.SmallSize + 1, UiTheme.Dim);
            sortLabel.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            head.AddChild(sortLabel);
        }
        if (items.Count == 0 && _collections)
        {
            col.AddChild(UiTheme.Label("No collections yet. Open a movie or show and pick Collections… to start one, or turn on automatic collections in Settings → Library.",
                UiTheme.FontSize - 1, UiTheme.Dim, wrap: true));
            var back = new ActionButton("All " + _title.ToLowerInvariant(), ToggleCollections, "Show every title");
            col.AddChild(back);
            _first = back;
            return;
        }
        if (items.Count == 0 && filterLabel != null)
        {
            col.AddChild(UiTheme.Label($"No {_title.ToLowerInvariant()} here: none are {filterLabel.ToLowerInvariant()}.", UiTheme.FontSize - 1, UiTheme.Dim, wrap: true));
            var all = new ActionButton("Show everything", () => SetFilter(WatchFilter.All), "Show every title");
            col.AddChild(all);
            _first = all;
            return;
        }
        if (items.Count == 0)
        {
            col.AddChild(UiTheme.Label($"No {_title.ToLowerInvariant()} yet. Add a source in Sources, or turn on the sample library there.", UiTheme.FontSize - 1, UiTheme.Dim, wrap: true));
            var go = new ActionButton("Go to Sources", () => App.SwitchTab("Sources"), "Go to Sources");
            col.AddChild(go);
            _first = go;
            return;
        }
        if (ListView && !_collections)
        {
            col.AddChild(BuildTable(items));
            return;
        }
        if (_collections)
        {
            BuildShelves(col);
            return;
        }
        _count = count;
        var shape = items.Count > 0 ? PosterTile.ShapeFor(items[0]) : TileShape.Poster;
        var tileW = PosterTile.SizeFor(shape, Desktop).X;
        var gap = Desktop ? 18 : 24;
        var columns = ColumnsFor(tileW, gap);
        var fill = FillScale();
        // Only the rows on screen have tiles, recycled as the grid scrolls (large libraries).
        var lib = Host.Library;
        var desktop = Desktop;
        _grid = new VirtualGrid(items, columns, (PosterTile.SizeFor(shape, desktop) * fill).Round().X, gap,
            item => new PosterTile(item, shape, PosterTile.ProgressOf(lib, item), desktop, MediaActions.Open, fill),
            item => PosterTile.ProgressOf(lib, item));
        col.AddChild(Faded(Scroller(_grid)));
    }

    /// <summary>
    /// Back from a title or the player, or the library refreshed: the grid's tiles are re-filled
    /// in place (watched badges, progress, a title gone from a filter) instead of rebuilding the page.
    /// </summary>
    public override void Refresh()
    {
        if (_grid == null || !IsInstanceValid(_grid) || !_grid.IsInsideTree())
        {
            Rebuild();
            return;
        }
        var items = Query();
        if (items.Count == 0 || PosterTile.ShapeFor(items[0]) != PosterTile.ShapeFor(_grid.Items[0]))
        {
            Rebuild();
            return;
        }
        _grid.SetItems(items);
        if (_count != null && IsInstanceValid(_count))
        {
            _count.Text = CountText(items.Count, _collections);
        }
    }

    protected override string? FocusKey() =>
        _grid != null && IsInstanceValid(_grid) && GetViewport()?.GuiGetFocusOwner() is PosterTile t && t.GetParent() == _grid ? t.Item.Id : null;

    protected override bool RestoreFocusKey(string key)
    {
        if (_grid == null)
        {
            return false;
        }
        var items = _grid.Items;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Id == key)
            {
                _grid.FocusItem(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Collections as shelves, one row per kind (yours, the server's, franchises, directors,
    /// genres, decades): up / down between shelves, left / right along one. Same in both modes.
    /// </summary>
    private void BuildShelves(VBoxContainer col)
    {
        var lib = Host.Library;
        var body = Column(Desktop ? 18 : 26);
        col.AddChild(Faded(Scroller(body)));
        var rows = new List<MediaRow>();
        foreach (var shelf in lib.CollectionShelves(_kind))
        {
            var row = new MediaRow(shelf, lib, Desktop, MediaActions.Open, scale: Desktop ? 1 : 0.92f);
            body.AddChild(row);
            rows.Add(row);
        }
        _first = rows.FirstOrDefault()?.Tiles.FirstOrDefault();
        Callable.From(() =>
        {
            if (IsInstanceValid(this))
            {
                MediaRow.LinkRows(rows);
            }
        }).CallDeferred();
    }

    private void BuildToolbar(HBoxContainer head)
    {
        if (HasCollections)
        {
            var coll = new Button { Text = "Collections", TooltipText = "Show collections (X)", ToggleMode = true, ButtonPressed = _collections };
            coll.Pressed += ToggleCollections;
            head.AddChild(coll);
            if (_collections)
            {
                return;
            }
        }
        if (HasCollections)
        {
            var filter = new OptionButton { TooltipText = "Filter: which titles to show" };
            foreach (var (key, label, _) in ViewOptionsPage.Filters)
            {
                filter.AddItem(label, (int)key);
            }
            filter.Select(Array.FindIndex(ViewOptionsPage.Filters, f => f.Key == Filter));
            filter.ItemSelected += i => SetFilter(ViewOptionsPage.Filters[i].Key);
            head.AddChild(filter);
        }
        var sort = new OptionButton { TooltipText = "Sort by" };
        foreach (var (key, label) in Sorts)
        {
            sort.AddItem(label, (int)key);
        }
        sort.Select(Array.FindIndex(Sorts, s => s.Key == _sort));
        sort.ItemSelected += i =>
        {
            _sort = Sorts[i].Key;
            _descending = _sort is SortKey.Added or SortKey.Year;
            Rebuild();
        };
        head.AddChild(sort);
        var dir = new Button { Text = _descending ? "↓" : "↑", TooltipText = _descending ? "Descending" : "Ascending", CustomMinimumSize = new Vector2(40, 0) };
        dir.Pressed += () =>
        {
            _descending = !_descending;
            Rebuild();
        };
        head.AddChild(dir);
        foreach (var (id, glyph, tip) in new[] { ("grid", "▦", "Grid view"), ("list", "☰", "List view") })
        {
            var b = new Button { Text = glyph, TooltipText = tip, ToggleMode = true, ButtonPressed = Host.Settings.DesktopView == id, CustomMinimumSize = new Vector2(40, 0) };
            b.Pressed += () =>
            {
                Host.SaveSettings(Host.Settings with { DesktopView = id });
                Rebuild();
            };
            head.AddChild(b);
        }
    }

    private Control BuildTable(IReadOnlyList<MediaItem> items)
    {
        var tree = new Tree
        {
            Columns = 5,
            ColumnTitlesVisible = true,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = $"{_title} table",
        };
        var cols = new[] { ("Title", SortKey.Title), ("Year", SortKey.Year), ("Length", SortKey.Duration), ("Added", SortKey.Added), ("Source", (SortKey)(-1)) };
        for (var i = 0; i < cols.Length; i++)
        {
            var arrow = cols[i].Item2 == _sort ? (_descending ? "  ↓" : "  ↑") : "";
            tree.SetColumnTitle(i, cols[i].Item1 + arrow);
            tree.SetColumnTitleAlignment(i, HorizontalAlignment.Left);
            tree.SetColumnExpand(i, i == 0);
            if (i > 0)
            {
                tree.SetColumnCustomMinimumWidth(i, i == 4 ? 180 : 110);
            }
        }
        tree.ColumnTitleClicked += (column, button) =>
        {
            var key = cols[column].Item2;
            if ((int)key < 0)
            {
                return;
            }
            _descending = key == _sort ? !_descending : key is SortKey.Added or SortKey.Year;
            _sort = key;
            Rebuild();
        };
        var root = tree.CreateItem();
        // The first screenfuls now, the rest a chunk per frame: a 10 000-row table opens at once.
        const int First = 200;
        for (var i = 0; i < Math.Min(First, items.Count); i++)
        {
            AddRow(tree, root, items[i]);
        }
        if (items.Count > First)
        {
            FillTable(tree, root, items, First);
        }
        tree.ItemActivated += () =>
        {
            if (tree.GetSelected()?.GetMetadata(0).AsString() is { } id && Host.Library.Find(id) is { } item)
            {
                MediaActions.Open(item);
            }
        };
        root.GetFirstChild()?.Select(0);
        _first = tree;
        return tree;
    }

    private void AddRow(Tree tree, TreeItem root, MediaItem item)
    {
        var row = tree.CreateItem(root);
        row.SetText(0, item.Title);
        row.SetText(1, item.Year?.ToString() ?? "");
        row.SetText(2, item.DurationText ?? (item.Kind is MediaKind.Show or MediaKind.Album ? $"{Host.Library.Children(item.Id).Count} {(item.Kind == MediaKind.Show ? "episodes" : "tracks")}" : ""));
        row.SetText(3, item.Added.ToLocalTime().ToString("yyyy-MM-dd"));
        row.SetText(4, item.SourceName);
        row.SetMetadata(0, item.Id);
    }

    private async void FillTable(Tree tree, TreeItem root, IReadOnlyList<MediaItem> items, int from)
    {
        const int Chunk = 400;
        for (var i = from; i < items.Count; i += Chunk)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || !IsInstanceValid(tree) || tree.IsQueuedForDeletion() || !tree.IsInsideTree())
            {
                return;
            }
            for (var j = i; j < Math.Min(items.Count, i + Chunk); j++)
            {
                AddRow(tree, root, items[j]);
            }
        }
    }

    public override void FocusDefault()
    {
        if (_grid != null && IsInstanceValid(_grid))
        {
            _grid.FocusItem(_grid.FocusedIndex);
        }
        else
        {
            _first?.GrabFocus();
        }
    }

    private void ToggleCollections()
    {
        _collections = !_collections;
        Rebuild();
        App.UpdateChrome();
    }

    public override void OnAction(string action)
    {
        if (action == Pad.Tertiary && HasCollections)
        {
            ToggleCollections();
            return;
        }
        if (action != Pad.Secondary || _collections)
        {
            return;
        }
        // Y: sort and filter, on a card over the page.
        OpenViewOptions();
    }
}
