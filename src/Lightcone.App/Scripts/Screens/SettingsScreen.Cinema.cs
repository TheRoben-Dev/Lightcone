using Godot;
using Lightcone.App.Playback;
using Lightcone.App.Ui;
using Lightcone.Host;

namespace Lightcone.App.Screens;

/// <summary>Settings > Cinema: the pre-show, Lights down with room lights, what happens after a film, Home's picks and the picture's look.</summary>
public partial class SettingsScreen
{
    private void Save(Func<AppSettings, AppSettings> change) => Host.SaveSettings(change(Host.Settings));

    private Stepper Choice(string caption, (string, string)[] options, string current, string help, Action<string> changed, Func<string, string?>? detail = null)
    {
        var st = new Stepper(caption, options, current, help) { Expands = true, Wrap = false, DetailFor = detail };
        st.Changed += changed;
        return st;
    }

    private static string Nearest(int value, params int[] steps) => steps.OrderBy(x => Math.Abs(x - value)).First().ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void BuildCinema(VBoxContainer col, Action<Control> Add)
    {
        var s = Host.Settings;
        col.AddChild(Section("Before the film"));
        Add(Choice("Pre-show", [("0", "Off"), ("1", "1 trailer"), ("2", "2 trailers"), ("3", "3 trailers")], Nearest(s.PreShowTrailers, 0, 1, 2, 3),
            "Before a movie that starts from the beginning, trailers of films in your library you haven't seen, like at the cinema. A skips one, Start skips them all.",
            v => Save(x => x with { PreShowTrailers = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture) }),
            v => v == "0" ? "Straight to the film." : "Uses the trailers your Plex or Jellyfin server keeps with each film, same genre first."));
        Add(Toggle.Create("Feature presentation card", s.FeatureCard, on => Save(x => x with { FeatureCard = on }),
            "A \"Feature presentation\" card between the pre-show and the film.", "Shown after the trailers.", "The film starts right after the last trailer."));

        col.AddChild(Section("Lights down"));
        Add(Toggle.Create("Lights down", s.LightsDown, on => Save(x => x with { LightsDown = on }),
            "As a movie starts the picture fades up out of black, menu sounds slide under the film, and linked room lights dim.",
            "Everything dims together.", "No fades, and room lights stay as they are."));
        Add(Choice("Fade time", [("2", "2 seconds"), ("4", "4 seconds"), ("6", "6 seconds"), ("10", "10 seconds")], Nearest(s.LightsDownSeconds, 2, 4, 6, 10),
            "How long Lights down takes, for the screen, the sounds and the room.", v => Save(x => x with { LightsDownSeconds = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture) })));
        Add(Toggle.Create("Room lights", s.RoomLights, on => Save(x => x with { RoomLights = on }),
            "Dim the lights in the room with Lights down (Hue, IKEA, LIFX, WiZ, Govee, Nanoleaf, Home Assistant, Apple Home on a Mac). Each light goes back to exactly how it was.",
            "Linked lights dim with the film.", "Lights are left alone."));
        Add(Choice("Dim lights to", [("0", "Off"), ("5", "5 %"), ("10", "10 %"), ("20", "20 %"), ("35", "35 %")], Nearest(s.RoomDimLevel, 0, 5, 10, 20, 35),
            "How dark the room gets. Lights never get brighter than they were, and lights that were off stay off.",
            v => Save(x => x with { RoomDimLevel = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture) }),
            v => v == "0" ? "Lights switch off, then come back on afterwards." : "A glow to find the snacks by."));
        Add(Toggle.Create("For episodes too", s.RoomLightsEpisodes, on => Save(x => x with { RoomLightsEpisodes = on }),
            "Dim the room for TV episodes as well as movies.", "Movies and episodes.", "Movies only."));
        Add(Toggle.Create("Lights up over the credits", s.CreditsLightsUp, on => Save(x => x with { CreditsLightsUp = on }),
            "When the server marks a film's end credits (Plex and Jellyfin can), the room comes back up slowly across them.",
            "Lights rise with the credits.", "Lights come back when you stop."));
        Add(Toggle.Create("Post-credits hint", s.PostCreditsHint, on => Save(x => x with { PostCreditsHint = on }),
            "\"Stay seated\" when the credits markers show more film after them, and the lights dip again for that scene.",
            "You'll know when to stay.", "No hint."));

        var lights = Host.Lights;
        foreach (var link in lights.Links)
        {
            var provider = lights.Provider(link.Provider);
            var rooms = link.Targets.Count == 0 ? "no rooms chosen yet" : link.Targets.Count == 1 ? "1 room or light" : $"{link.Targets.Count} rooms or lights";
            var key = link.Key;
            Add(new ActionButton($"{provider?.Name ?? link.Provider}  ·  {(link.Name is { Length: > 0 } n ? n : link.Address)}  ·  {rooms}",
                () => App.Push(new LightTargetsPage(key)), "Choose rooms, test the lights or remove this system."));
        }
        Add(new ActionButton(lights.Links.Count == 0 ? "Link your lights…" : "Link another system…", () => App.Push(new LightsSetupPage()),
            "Find Philips Hue, IKEA Dirigera, LIFX, WiZ, Govee or Nanoleaf lights on your network, or link Home Assistant or Apple Home."));

        col.AddChild(Section("After the film"));
        Add(Toggle.Create("Ticket stubs", s.TicketStubs, on => Save(x => x with { TicketStubs = on }),
            "Every movie you finish prints a stub (date, seat, runtime) into your Ticket box.", "A stub per finished film.", "No stubs."));
        Add(Toggle.Create("Review card", s.ReviewCard, on => Save(x => x with { ReviewCard = on }),
            "Rate a movie 1 to 5 stars when it ends. The stars go on its stub and to your server (Plex rating, Jellyfin like).",
            "Asked after each movie.", "Never asked."));
        Add(new ActionButton($"Open the Ticket box ({Host.Tickets.Count})", () => App.Push(new TicketBoxPage()), "Every film you've finished, as ticket stubs."));

        col.AddChild(Section("On Home"));
        Add(Toggle.Create("Usher's pick", s.UsherPick, on => Save(x => x with { UsherPick = on }),
            "A \"What's on tonight\" card: one film that ends before the time you set (change it on the card).",
            $"Any length by day; in the evening, ends before {s.UsherEndBy}.", "No card."));
        Add(Toggle.Create("Festival nights", s.Festivals, on => Save(x => x with { Festivals = on }),
            "Themed programmes from your library (80s night, a director's retrospective, Swedish cinema...), three films each, new every week.",
            "A Festival nights row on Home.", "No festivals."));

        col.AddChild(Section("Atmosphere"));
        Add(Toggle.Create("Projector hum", s.ProjectorHum, on => Save(x => x with { ProjectorHum = on }),
            "A soft projector hum in the menus and while paused. It's silent while a film plays and follows the menu-sound volume.",
            "A quiet hum in the menus.", "Silence."));
        Add(Choice("Film grain", [("off", "Off"), ("subtle", "Subtle"), ("film", "Film")], s.FilmGrain,
            "A fine, moving grain over the picture, like a print. Not on trailers.", v => Save(x => x with { FilmGrain = v }),
            v => v == "off" ? "The picture as it is." : "Costs next to nothing, also on a Steam Deck."));
        Add(Choice("Scope matte", [("black", "Black bars"), ("curtain", "Velvet curtain"), ("vignette", "Soft vignette")], s.ScopeMatte,
            "Wide (scope) films on a 16:9 screen leave bars above and below. Fill them with a curtain lit by the picture, or a soft glow.",
            v => Save(x => x with { ScopeMatte = v }),
            v => v == "black" ? "Plain black, the most neutral." : "Only for films whose bars aren't part of the video file."));
    }
}

/// <summary>Lets the light pages refresh Settings > Cinema's list of linked systems.</summary>
public partial class SettingsScreen
{
    public static event Action? LightsChanged;

    public static void NotifyLights() => LightsChanged?.Invoke();

    public override void _EnterTree() => LightsChanged += OnLightsChanged;

    public override void _ExitTree() => LightsChanged -= OnLightsChanged;

    private void OnLightsChanged() => Callable.From(() =>
    {
        if (IsInstanceValid(this) && IsInsideTree())
        {
            RefreshPane();
        }
    }).CallDeferred();
}
