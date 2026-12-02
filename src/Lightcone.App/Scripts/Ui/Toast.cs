using Godot;

namespace Lightcone.App.Ui;

/// <summary>Transient message at the bottom of the screen.</summary>
public partial class Toast : PanelContainer
{
    private readonly Label _label;
    private Tween? _tween;
    private bool _marked;

    public Toast()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _label = UiTheme.Label("", wrap: true);
        _label.HorizontalAlignment = HorizontalAlignment.Center;
        AddChild(_label);
        Modulate = Colors.Transparent;
        SetAnchorsPreset(LayoutPreset.CenterBottom);
        GrowHorizontal = GrowDirection.Both;
        GrowVertical = GrowDirection.Begin;
        CustomMinimumSize = new Vector2(560, 0);
        SetRestingOffset(-86);
    }

    private void SetRestingOffset(float y)
    {
        OffsetTop = y;
        OffsetBottom = y;
        // Collapse any stretched height so the panel shrinks back to its content.
        ResetSize();
    }

    /// <summary>Theme changed: pick up the new font and colours.</summary>
    public void Restyle() => _label.RemoveThemeColorOverride("font_color");

    /// <summary>True until the toast has faded out (shown and not yet dismissed).</summary>
    public bool Active => _tween != null && _tween.IsValid() && _tween.IsRunning();

    public void Show(string text, Color? color = null)
    {
        _label.Text = text;
        if (UiTheme.Dossier)
        {
            // One-line status: Instrument Serif italic in a hairline frame with crosshairs.
            _label.AddThemeFontOverride("font", DossierFonts.Italic);
            _label.AddThemeFontSizeOverride("font_size", 25);
            var box = UiTheme.Box(Dossier.Ink0, 1, 12, color is { } c && c != UiTheme.Accent ? c : Dossier.Rule);
            box.ContentMarginTop = 12;
            box.ContentMarginBottom = 14;
            AddThemeStyleboxOverride("panel", box);
            if (!_marked)
            {
                _marked = true;
                CornerMarks.On(this, 0, Dossier.Paper2);
            }
        }
        else
        {
            _label.RemoveThemeFontOverride("font");
            _label.AddThemeFontSizeOverride("font_size", UiTheme.FontSize);
            AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.PanelHi, 2, 12, color ?? UiTheme.Accent));
        }
        _tween?.Kill();
        _tween = CreateTween().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        if (Anim.Enabled)
        {
            // Rise in from just below its spot.
            // Top and bottom offsets stay equal and the height comes from the minimum size (grow
            // up), so repeated toasts never accumulate height (deriving offset_top from Size did).
            Modulate = Colors.Transparent;
            SetRestingOffset(-66);
            _tween.SetParallel();
            _tween.TweenProperty(this, "modulate", Colors.White, Anim.Normal);
            _tween.TweenProperty(this, "offset_bottom", -86f, Anim.Slow);
            _tween.TweenProperty(this, "offset_top", -86f, Anim.Slow);
            _tween.SetParallel(false);
        }
        else
        {
            SetRestingOffset(-86);
            Modulate = Colors.White;
        }
        _tween.TweenInterval(Math.Clamp(text.Length / 18.0, 2.5, 8));
        _tween.TweenProperty(this, "modulate", Colors.Transparent, 0.4);
    }
}
