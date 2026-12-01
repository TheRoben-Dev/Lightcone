using Godot;
using Lightcone.App.Screens;
using Lightcone.Host.Library;

namespace Lightcone.App.Ui;

/// <summary>
/// Desktop mode: what a poster does under the mouse. The card lifts a little, the art dims, and a round play button (playable titles) and a ⋯ menu button fade in. Everything
/// eases in over ~0.15 s and out a bit faster, like the focus pop, so a sweep across a row
/// ripples instead of flickering.
/// </summary>
public partial class TileHover : Control
{
    private readonly PosterTile _tile;
    private readonly Button _play;
    private readonly Button _more;
    private Tween? _fade;
    private Tween? _lift;
    private bool _on;

    public TileHover(PosterTile tile, Vector2 artSize)
    {
        _tile = tile;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Modulate = new Color(1, 1, 1, 0);


        var d = Math.Clamp(artSize.X * 0.34f, 40, 60);
        _play = Round("▶", d, UiTheme.Accent, UiTheme.Spec.Light ? Colors.White : UiTheme.Bg);
        _play.TooltipText = "Play";
        _play.Pressed += () => Play(_tile.Item);
        AddChild(_play);

        _more = Round("⋯", 30, new Color(0, 0, 0, 0.55f), Colors.White);
        _more.TooltipText = "More (right-click)";
        _more.Pressed += () => ItemMenu.ShowAt(_tile.Item, _more.GetGlobalRect().Position + new Vector2(0, _more.Size.Y + 4));
        AddChild(_more);

        Resized += Place;
        tile.MouseEntered += () => Set(true);
        tile.MouseExited += () => Callable.From(CheckOut).CallDeferred();
        _play.MouseExited += () => Callable.From(CheckOut).CallDeferred();
        _more.MouseExited += () => Callable.From(CheckOut).CallDeferred();
        tile.FocusExited += () => Callable.From(CheckOut).CallDeferred();
    }

    /// <summary>A soft rounded dim over the art, matching its corners, so the buttons read on any poster.</summary>
    public override void _Draw()
    {
        var box = UiTheme.Box(new Color(0, 0, 0, 0.32f), 0, 10);
        DrawStyleBox(box, new Rect2(Vector2.Zero, Size));
    }

    private void Place()
    {
        _play.Size = _play.CustomMinimumSize;
        _more.Size = _more.CustomMinimumSize;
        _play.Position = ((Size - _play.Size) / 2).Round();
        _more.Position = new Vector2(Size.X - _more.Size.X - 6, 6);
    }

    private static bool Playable(MediaItem i) =>
        !i.NotInLibrary && i.Id != MediaRow.SeeAllId && i.Kind is MediaKind.Movie or MediaKind.Episode or MediaKind.Track or MediaKind.Show or MediaKind.Album;

    private static void Play(MediaItem i)
    {
        if (i.Kind is MediaKind.Show or MediaKind.Album)
        {
            MediaActions.PlayContainer(i);
        }
        else
        {
            MediaActions.Play(i);
        }
    }

    private static Button Round(string glyph, float d, Color bg, Color fg)
    {
        var b = new Button
        {
            Text = glyph,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(d, d),
            Size = new Vector2(d, d),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        var r = (int)(d / 2);
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(bg, 0, r));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(bg.Lightened(0.15f), 0, r));
        b.AddThemeStyleboxOverride("pressed", UiTheme.Box(bg.Darkened(0.15f), 0, r));
        b.AddThemeColorOverride("font_color", fg);
        b.AddThemeColorOverride("font_hover_color", fg);
        b.AddThemeColorOverride("font_pressed_color", fg);
        b.AddThemeFontSizeOverride("font_size", (int)(d * 0.42f));
        return b;
    }

    private void CheckOut()
    {
        if (!IsInstanceValid(this) || !IsInsideTree())
        {
            return;
        }
        // Moving onto the play or ⋯ button isn't leaving the card.
        if (!_tile.GetGlobalRect().HasPoint(_tile.GetGlobalMousePosition()) || !IsVisibleInTree())
        {
            Set(false);
        }
    }

    private void Set(bool on)
    {
        if (on && (ContextMenu.IsOpen || !UiLayout.Desktop))
        {
            return;
        }
        if (on == _on)
        {
            return;
        }
        _on = on;
        _play.Visible = Playable(_tile.Item);
        _more.Visible = _tile.Item.Id != MediaRow.SeeAllId;
        MouseFilter = MouseFilterEnum.Ignore;
        _fade?.Kill();
        _lift?.Kill();
        var lifted = on || _tile.HasFocus();
        _tile.PivotOffset = _tile.Size / 2;
        if (!Anim.Enabled)
        {
            Modulate = new Color(1, 1, 1, on ? 1 : 0);
            _tile.Scale = Vector2.One * (lifted ? 1.03f : 1f);
            return;
        }
        _fade = CreateTween().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        _fade.TweenProperty(this, "modulate:a", on ? 1f : 0f, on ? Anim.Normal : Anim.Fast);
        _lift = _tile.CreateTween().SetEase(Tween.EaseType.Out).SetTrans(on ? Tween.TransitionType.Back : Tween.TransitionType.Cubic);
        _lift.TweenProperty(_tile, "scale", Vector2.One * (lifted ? 1.03f : 1f), on ? Anim.Normal : Anim.Fast);
    }
}
