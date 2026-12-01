using Godot;
using Lightcone.Host.Library;
using Lightcone.Playback;

namespace Lightcone.App.Ui;

public enum TileShape
{
    Poster,
    Wide,
    Square,
}

/// <summary>
/// A focusable media tile: art plus title and detail lines below. A (or click / tap) opens it.
/// The tooltip carries the title so tests and the hint bar can identify it.
/// </summary>
public partial class PosterTile : Button
{
    /// <summary>
    /// Tooltips are for the desktop. In the controller layout the hidden mouse can still rest on a
    /// card (after a touch), which would pop its title up over the art.
    /// </summary>
    public override string _GetTooltip(Vector2 atPosition) => UiLayout.Desktop ? TooltipText : "";

    public MediaItem Item { get; private set; }

    /// <summary>Desktop mode's poster size setting (1 = 100%), set from Settings / Ctrl+wheel.</summary>
    public static float DesktopSize { get; set; } = 1f;

    public static Vector2 SizeFor(TileShape shape, bool desktop) => desktop ? (BaseSize(shape, true) * DesktopSize).Round() : BaseSize(shape, false);

    private static Vector2 BaseSize(TileShape shape, bool desktop) => (shape, desktop) switch
    {
        (TileShape.Wide, false) => new Vector2(320, 180),
        (TileShape.Wide, true) => new Vector2(256, 144),
        (TileShape.Square, false) => new Vector2(200, 200),
        (TileShape.Square, true) => new Vector2(160, 160),
        (_, false) => new Vector2(180, 270),
        (_, true) => new Vector2(144, 216),
    };

    public static TileShape ShapeFor(MediaItem item, bool wide = false) =>
        wide || item.Kind == MediaKind.Episode ? TileShape.Wide
        : item.Kind is MediaKind.Album or MediaKind.Track or MediaKind.Artist ? TileShape.Square
        : TileShape.Poster;

    /// <summary>Meta on controls whose tooltip only identifies them (tests): no help line for it.</summary>
    public const string NoHelp = "lc_no_help";

    private readonly PosterArt _art;
    private readonly Label _title;
    private readonly Label _sub;

    public PosterTile(MediaItem item, TileShape shape, double? progress, bool desktop, Action<MediaItem> open, float scale = 1)
    {
        Item = item;
        var size = (SizeFor(shape, desktop) * scale).Round();
        Flat = true;
        FocusMode = FocusModeEnum.All;
        SetMeta(NoHelp, true);
        // The shared ring glides from card to card, framing just the artwork (set below).
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus", "disabled" })
        {
            AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        }
        MouseDefaultCursorShape = CursorShape.PointingHand;
        var col = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        col.AddThemeConstantOverride("separation", 6);
        AddChild(col);
        // The caption below names the item, so placeholder art shows only its kind.
        _art = new PosterArt(item, size, progress, showTitle: false);
        col.AddChild(_art);
        SetMeta(FocusHighlight.FrameChild, _art);
        _title = UiTheme.Label(item.Title, desktop ? UiTheme.SmallSize + 1 : UiTheme.SmallSize + 3, UiTheme.Text);
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _title.CustomMinimumSize = new Vector2(size.X, 0);
        _title.MouseFilter = MouseFilterEnum.Ignore;
        col.AddChild(_title);
        _sub = UiTheme.Label("", UiTheme.SmallSize - (desktop ? 1 : 0), UiTheme.Dim);
        _sub.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _sub.CustomMinimumSize = new Vector2(size.X, 0);
        _sub.MouseFilter = MouseFilterEnum.Ignore;
        col.AddChild(_sub);
        Fill(item, progress);
        // The button is as tall as art plus caption, whatever the fonts measure on this screen.
        CustomMinimumSize = size;
        col.MinimumSizeChanged += () => CustomMinimumSize = new Vector2(size.X, col.GetCombinedMinimumSize().Y);
        if (desktop)
        {
            _art.AddChild(new TileHover(this, size));
        }
        Pressed += () => open(Item);
        FocusEntered += () => SetFocused(true);
        FocusExited += () => SetFocused(false);
        Anim.FocusPop(this, 1.03f, press: false);
    }

    private bool _selected;

    /// <summary>Height of art plus caption as laid out now (a grid's row height).</summary>
    public float MeasuredHeight => Math.Max(CustomMinimumSize.Y, GetChild<Control>(0).GetCombinedMinimumSize().Y);

    /// <summary>Shows another item in this tile (a recycled grid cell): art, badges, caption, tooltip.</summary>
    public void Bind(MediaItem item, double? progress)
    {
        Item = item;
        _art.Bind(item, progress);
        _title.Text = item.Title;
        Fill(item, progress);
    }

    private void Fill(MediaItem item, double? progress)
    {
        TooltipText = item.Title + (item.Subtitle != null ? "\n" + item.Subtitle : "");
        if (item.NotInLibrary)
        {
            _art.Badge = "Not on server";
            _art.OnWatchlist = true;
        }
        else if (Main.Instance?.Host?.Library is { } lib && item.Id != MediaRow.SeeAllId)
        {
            _art.Badge = BadgeFor(lib, item);
            _art.OnWatchlist = item.Kind is MediaKind.Movie or MediaKind.Show && lib.OnWatchlist(item);
        }
        var detail = item.Subtitle ?? item.DurationText ?? "";
        if (progress is { } p && item.Duration is { } d)
        {
            detail = $"{MediaItem.FormatDuration(d * (1 - p))} left";
        }
        _sub.Text = detail;
    }

    /// <summary>Corner badge, for tiles whose badge isn't derived from the library (seasons).</summary>
    public string? Badge
    {
        get => _art.Badge;
        set
        {
            _art.Badge = value;
            _art.QueueRedraw();
        }
    }

    /// <summary>The thin bar along the art's bottom (a season's share of episodes watched).</summary>
    public void SetProgress(double? p) => _art.SetProgress(p);

    /// <summary>Marks the picked tile of a set (a show's current season), focused or not.</summary>
    public bool Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            _art.Selected = value;
            SetFocused(HasFocus());
        }
    }

    private void SetFocused(bool on)
    {
        _title.AddThemeColorOverride("font_color", on || _selected ? UiTheme.AccentText : UiTheme.Text);
    }

    /// <summary>"✓" for a watched movie or episode, the unwatched count for a show being watched, else null.</summary>
    public static string? BadgeFor(MediaLibrary lib, MediaItem item)
    {
        if (item.Kind is MediaKind.Movie or MediaKind.Episode)
        {
            return lib.IsWatched(item) ? "✓" : null;
        }
        if (lib.UnwatchedCount(item) is { } n && lib.Children(item.Id).Count is var total and > 0)
        {
            return n == 0 ? "✓" : n < total ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }
        return null;
    }

    /// <summary>Progress fraction for an item from the library's resume data.</summary>
    public static double? ProgressOf(MediaLibrary lib, MediaItem item) => ResumePolicy.Progress(lib.PositionOf(item), item.Duration);
}
