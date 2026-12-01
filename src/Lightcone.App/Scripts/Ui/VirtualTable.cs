using Godot;
using Lightcone.Host.Library;

namespace Lightcone.App.Ui;

/// <summary>
/// The Desktop list view's table body for a whole library section. Like <see cref="VirtualGrid"/>,
/// only the rows on screen exist and are re-filled as it scrolls, so 10 000 titles open at once
/// and scroll as lightly as 50. Click selects, double-click / Enter / A opens; up and down move
/// row to row, Page Up / Page Down and Home / End jump. Column widths come from the header so
/// the two line up.
/// </summary>
public partial class VirtualTable : Control
{
    private readonly float[] _widths;
    private readonly Func<MediaItem, string[]> _cells;
    private readonly Action<MediaItem> _open;
    private readonly Dictionary<int, Row> _live = new();
    private readonly Stack<Row> _free = new();
    private IReadOnlyList<MediaItem> _items;
    private ScrollContainer? _scroll;
    private float _rowH;
    private (int, int) _window = (-1, -1);
    private int _focus;

    /// <param name="widths">Fixed column widths; a negative one takes the space left (the title).</param>
    public VirtualTable(IReadOnlyList<MediaItem> items, float[] widths, Func<MediaItem, string[]> cells, Action<MediaItem> open)
    {
        _items = items;
        _widths = widths;
        _cells = cells;
        _open = open;
        MouseFilter = MouseFilterEnum.Pass;
        Resized += () =>
        {
            foreach (var (i, r) in _live)
            {
                Place(r, i);
            }
        };
    }

    public IReadOnlyList<MediaItem> Items => _items;

    public int FocusedIndex => Math.Clamp(_focus, 0, Math.Max(0, _items.Count - 1));

    public override void _Ready()
    {
        for (var n = GetParent(); n != null; n = n.GetParent())
        {
            if (n is ScrollContainer s)
            {
                _scroll = s;
                break;
            }
        }
        var probe = Take(_items.Count > 0 ? _items[0] : null);
        _rowH = Math.Max(30, probe.GetCombinedMinimumSize().Y);
        Release(probe);
        Resize();
        Update(true);
    }

    private void Resize() => CustomMinimumSize = new Vector2(0, _items.Count * _rowH);

    public override void _EnterTree() => GetViewport().GuiFocusChanged += OnFocus;

    public override void _ExitTree()
    {
        if (GetViewport() is { } vp)
        {
            vp.GuiFocusChanged -= OnFocus;
        }
    }

    private void OnFocus(Control c)
    {
        if (c is Row r && r.GetParent() == this && r.Index >= 0)
        {
            _focus = r.Index;
            Update(false);
        }
    }

    public override void _Process(double delta)
    {
        if (IsVisibleInTree())
        {
            Update(false);
        }
    }

    public void FocusItem(int index)
    {
        if (_items.Count == 0)
        {
            return;
        }
        _focus = Math.Clamp(index, 0, _items.Count - 1);
        Update(true);
        _live.GetValueOrDefault(_focus)?.GrabFocus();
    }

    /// <summary>A new list for the same table (back from a title, a library refresh): rows re-filled in place.</summary>
    public void SetItems(IReadOnlyList<MediaItem> items)
    {
        var id = _items.Count > 0 ? _items[FocusedIndex].Id : null;
        var hadFocus = _live.Values.Any(r => r.HasFocus());
        _items = items;
        var found = id == null ? -1 : FindIndex(id);
        _focus = found >= 0 ? found : FocusedIndex;
        Resize();
        foreach (var (i, r) in _live)
        {
            if (i < items.Count)
            {
                r.Bind(items[i], i, _cells(items[i]));
            }
        }
        _window = (-1, -1);
        Update(true);
        if (hadFocus)
        {
            _live.GetValueOrDefault(_focus)?.GrabFocus();
        }
    }

    public int FindIndex(string id)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (_items[i].Id == id)
            {
                return i;
            }
        }
        return -1;
    }

    private int PageRows => _scroll != null && _rowH > 0 ? Math.Max(1, (int)(_scroll.Size.Y / _rowH) - 1) : 10;

    private void Update(bool force)
    {
        if (_rowH <= 0)
        {
            return;
        }
        int first, last;
        if (_scroll != null && _scroll.Size.Y > 0)
        {
            var top = _scroll.GetGlobalPosition().Y - GetGlobalPosition().Y;
            first = (int)Math.Floor(top / _rowH) - 2;
            last = (int)Math.Floor((top + _scroll.Size.Y) / _rowH) + 2;
        }
        else
        {
            (first, last) = (_focus - 5, _focus + 25);
        }
        first = Math.Max(0, first);
        last = Math.Min(_items.Count - 1, last);
        if (!force && (first, last) == _window && _live.ContainsKey(_focus))
        {
            return;
        }
        _window = (first, last);
        var want = new HashSet<int>();
        for (var i = first; i <= last; i++)
        {
            want.Add(i);
        }
        // The focused row and every row a key can take it to.
        foreach (var i in new[] { _focus - 1, _focus, _focus + 1, _focus - PageRows, _focus + PageRows, 0, _items.Count - 1 })
        {
            if (i >= 0 && i < _items.Count)
            {
                want.Add(i);
            }
        }
        var changed = false;
        foreach (var i in _live.Keys.ToList())
        {
            if (!want.Contains(i) && !_live[i].HasFocus())
            {
                Release(_live[i]);
                _live.Remove(i);
                changed = true;
            }
        }
        foreach (var i in want)
        {
            if (!_live.ContainsKey(i))
            {
                var r = Take(_items[i]);
                r.Bind(_items[i], i, _cells(_items[i]));
                _live[i] = r;
                Place(r, i);
                changed = true;
            }
        }
        if (changed || force)
        {
            Wire();
        }
    }

    private Row Take(MediaItem? item)
    {
        if (_free.TryPop(out var r))
        {
            r.Visible = true;
            return r;
        }
        r = new Row(this, _widths);
        AddChild(r);
        if (item != null)
        {
            r.Bind(item, -1, _cells(item));
        }
        return r;
    }

    private void Release(Row r)
    {
        r.Visible = false;
        r.Index = -1;
        _free.Push(r);
    }

    private void Place(Row r, int i)
    {
        r.Position = new Vector2(0, i * _rowH);
        r.Size = new Vector2(Size.X, _rowH);
    }

    private void Wire()
    {
        foreach (var (i, r) in _live)
        {
            var self = r.GetPath();
            NodePath At(int j) => _live.TryGetValue(Math.Clamp(j, 0, _items.Count - 1), out var t) ? t.GetPath() : self;
            r.FocusNeighborTop = i > 0 ? At(i - 1) : self;
            r.FocusNeighborBottom = i < _items.Count - 1 ? At(i + 1) : self;
            r.FocusNeighborLeft = r.FocusNeighborRight = self;
            r.FocusPrevious = r.FocusNeighborTop;
            r.FocusNext = r.FocusNeighborBottom;
        }
    }

    private void Jump(int to)
    {
        FocusItem(to);
    }

    /// <summary>One table row: a focusable strip of labels, re-filled when recycled.</summary>
    /// <summary>A row that shows a title (for right-click and Start menus).</summary>
    public interface IItemRow
    {
        MediaItem? Item { get; }
    }

    private partial class Row : PanelContainer, IItemRow
    {
        private readonly VirtualTable _table;
        private readonly Label[] _labels;
        private bool _hover;

        public MediaItem? Item { get; private set; }
        public int Index { get; set; } = -1;

        public Row(VirtualTable table, float[] widths)
        {
            _table = table;
            FocusMode = FocusModeEnum.All;
            MouseFilter = MouseFilterEnum.Stop;
            MouseDefaultCursorShape = CursorShape.PointingHand;
            SetMeta(PosterTile.NoHelp, true);
            var h = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            h.AddThemeConstantOverride("separation", 12);
            AddChild(h);
            _labels = new Label[widths.Length];
            for (var i = 0; i < widths.Length; i++)
            {
                var l = UiTheme.Label("", UiTheme.SmallSize + 1, i == 0 ? UiTheme.Text : UiTheme.Dim);
                l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                l.ClipText = true;
                l.MouseFilter = MouseFilterEnum.Ignore;
                if (widths[i] < 0)
                {
                    l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    l.CustomMinimumSize = new Vector2(80, 0);
                }
                else
                {
                    l.CustomMinimumSize = new Vector2(widths[i], 0);
                }
                _labels[i] = l;
                h.AddChild(l);
            }
            MouseEntered += () => SetHover(true);
            MouseExited += () => SetHover(false);
            FocusEntered += Restyle;
            FocusExited += Restyle;
            Restyle();
        }

        public void Bind(MediaItem item, int index, string[] cells)
        {
            Item = item;
            Index = index;
            TooltipText = item.Title;
            for (var i = 0; i < _labels.Length; i++)
            {
                _labels[i].Text = i < cells.Length ? cells[i] : "";
            }
            Restyle();
        }

        private void SetHover(bool on)
        {
            _hover = on;
            Restyle();
        }

        private void Restyle()
        {
            var bg = HasFocus() ? UiTheme.Accent with { A = 0.22f } : _hover ? UiTheme.PanelHi with { A = 0.6f } : Index % 2 == 1 ? UiTheme.Panel with { A = 0.35f } : Colors.Transparent;
            var box = UiTheme.Box(bg, 0, 6);
            box.ContentMarginLeft = box.ContentMarginRight = 10;
            box.ContentMarginTop = box.ContentMarginBottom = 5;
            AddThemeStyleboxOverride("panel", box);
            _labels[0].AddThemeColorOverride("font_color", HasFocus() ? UiTheme.AccentText : UiTheme.Text);
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb)
            {
                GrabFocus();
                if (mb.DoubleClick && Item != null)
                {
                    _table._open(Item);
                }
                AcceptEvent();
            }
            else if (e.IsActionPressed("ui_accept") && Item != null)
            {
                _table._open(Item);
                AcceptEvent();
            }
            else if (e is InputEventKey { Pressed: true } k && Index >= 0)
            {
                var to = k.Keycode switch
                {
                    Key.Pageup => Index - _table.PageRows,
                    Key.Pagedown => Index + _table.PageRows,
                    Key.Home => 0,
                    Key.End => _table._items.Count - 1,
                    _ => -1,
                };
                if (to != -1 || k.Keycode is Key.Pageup)
                {
                    _table.Jump(Math.Clamp(to, 0, _table._items.Count - 1));
                    AcceptEvent();
                }
            }
        }
    }
}
