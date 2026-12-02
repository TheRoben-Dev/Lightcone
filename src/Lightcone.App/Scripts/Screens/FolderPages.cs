using Godot;
using Lightcone.App.Ui;
using Lightcone.Host.Library;

namespace Lightcone.App.Screens;

/// <summary>
/// Lightcone's own folder browser, the same with a controller, a mouse or a TV remote (no system
/// file dialog, which a controller can't drive in Game Mode). The first page lists places to start
/// from; each folder opened is a page of its own, so B (or Back) goes up a level and the
/// breadcrumb shows the path. Y or "Use this folder" picks the folder on screen.
/// </summary>
public partial class FolderBrowserPage : Screen
{
    /// <summary>The most subfolders listed on one page (a share with thousands of loose folders stays quick).</summary>
    private const int MaxRows = 400;

    private readonly string? _dir;
    private readonly Action<string> _picked;
    private readonly Screen _returnTo;
    private Control? _first;
    private ActionButton? _use;
    private CancellationTokenSource? _count;

    /// <param name="dir">The folder to show, or null for the list of places.</param>
    /// <param name="picked">Called with the chosen folder, once the browser pages have closed.</param>
    /// <param name="returnTo">The page the browser was opened from (every browser page closes back to it).</param>
    public FolderBrowserPage(string? dir, Action<string> picked, Screen returnTo)
    {
        _dir = dir;
        _picked = picked;
        _returnTo = returnTo;
    }

    public override string Crumb => _dir == null ? "Choose a folder" : System.IO.Path.GetFileName(_dir.TrimEnd('/', '\\')) is { Length: > 0 } n ? n : _dir;

    public override IEnumerable<(string Action, string Label)> Hints =>
        _dir == null ? [(Pad.Secondary, "Type a path")] : [(Pad.Secondary, "Use this folder")];

    protected override void Build()
    {
        var col = Column(Desktop ? 8 : 12);
        AddChild(Faded(Scroller(col)));
        col.AddChild(UiTheme.Label(_dir == null ? "Choose a folder" : Crumb, Desktop ? UiTheme.TitleSize - 8 : UiTheme.TitleSize - 4, UiTheme.Text));
        var rows = new List<Control>();
        if (_dir == null)
        {
            BuildPlaces(col, rows);
        }
        else
        {
            BuildFolder(col, rows, _dir);
        }
        Focus.Column(rows);
        _first = rows.FirstOrDefault();
    }

    private void BuildPlaces(VBoxContainer col, List<Control> rows)
    {
        col.AddChild(UiTheme.Label("Where are your movies or shows? Open a folder, then choose “Use this folder”.", UiTheme.FontSize - 2, UiTheme.Dim, wrap: true));
        var practice = System.IO.Path.Combine(Host.Paths.Data, "practice-folder");
        var places = FolderPlaces.List(Host.Paths, practice);
        string? section = null;
        foreach (var place in places)
        {
            var heading = place.Kind switch
            {
                "home" => "This device",
                "drive" or "computer" => "Drives",
                "removable" => "SD cards and USB drives",
                "network" => "Network shares",
                _ => "Try it out",
            };
            if (heading != section)
            {
                col.AddChild(Section(heading));
                section = heading;
            }
            var p = place;
            var row = new ListRow(p.Name, p.Detail, p.Kind == "practice" ? (Directory.Exists(p.Path) ? "Open" : "Make it") : null, UiTheme.Accent,
                onPress: () => OpenPlace(p), help: $"{p.Name}. {p.Detail}");
            row.SetMeta(PosterTile.NoHelp, true);
            col.AddChild(row);
            rows.Add(row);
        }
        col.AddChild(Section("Somewhere else"));
        var type = new ListRow("Type a path", TypeHint, null, null, onPress: TypePath, help: "Type the folder's full path on the keyboard.");
        type.SetMeta(PosterTile.NoHelp, true);
        col.AddChild(type);
        rows.Add(type);
        col.AddChild(UiTheme.Label(ShareHint, UiTheme.SmallSize + 1, UiTheme.Dim, wrap: true));
    }

    private static string TypeHint =>
        OperatingSystem.IsWindows() ? @"D:\Movies, or a share like \\nas\films"
        : OperatingSystem.IsMacOS() ? "/Volumes/Media/Movies"
        : "/mnt/nas/films, ~/Videos";

    private static string ShareHint =>
        OperatingSystem.IsWindows() ? @"Network share not listed? Map it as a network drive in File Explorer, or type its path (\\server\share)."
        : OperatingSystem.IsMacOS() ? "Network share not listed? Connect to it in Finder (Go › Connect to Server, ⌘K) and it shows up here."
        : "Network share not listed? Open it once in your file manager (Dolphin or Files), or mount it (fstab or mount.cifs), and it shows up here. In Game Mode, do that in Desktop Mode first.";

    private void BuildFolder(VBoxContainer col, List<Control> rows, string dir)
    {
        col.AddChild(UiTheme.Label(dir, UiTheme.FontSize - 2, UiTheme.Dim, wrap: true));
        if (!Directory.Exists(dir))
        {
            col.AddChild(UiTheme.Label("This folder isn't there any more (a drive unplugged, or a share that went offline).", UiTheme.FontSize - 1, UiTheme.Warn, wrap: true));
        }
        _use = new ActionButton("Use this folder", Pick, "Adds this folder (and everything inside it) to your library.");
        col.AddChild(_use);
        rows.Add(_use);
        CountVideos(dir);
        var children = FolderPlaces.Children(dir);
        col.AddChild(Section(children.Count == 0 ? "No folders inside" : $"Folders inside ({children.Count})"));
        foreach (var c in children.Take(MaxRows))
        {
            var entry = c;
            var row = new ListRow(entry.Name, "", null, null, onPress: () => App.Push(new FolderBrowserPage(entry.Path, _picked, _returnTo)), help: entry.Path);
            row.SetMeta(PosterTile.NoHelp, true);
            row.CustomMinimumSize = new Vector2(0, Desktop ? 44 : 56);
            col.AddChild(row);
            rows.Add(row);
        }
        if (children.Count > MaxRows)
        {
            col.AddChild(UiTheme.Label($"…and {children.Count - MaxRows} more. Type a path to go straight to one.", UiTheme.SmallSize + 1, UiTheme.Dim, wrap: true));
        }
    }

    /// <summary>"12 videos inside" on the Use button, counted in the background (a network share can be slow).</summary>
    private void CountVideos(string dir)
    {
        _count?.Cancel();
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        _count = cts;
        const int cap = 5000;
        Task.Run(() => FolderPlaces.CountVideos(dir, cap, cts.Token)).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully)
            {
                return;
            }
            var n = t.Result;
            var timedOut = cts.IsCancellationRequested;
            Callable.From(() =>
            {
                if (_use == null || !IsInstanceValid(_use))
                {
                    return;
                }
                var what = n == 0 && !timedOut ? "no videos yet" : $"{n}{(n >= cap || timedOut ? "+" : "")} video{(n == 1 ? "" : "s")} inside";
                _use.Text = $"Use this folder  ·  {what}";
            }).CallDeferred();
        });
    }

    public override void _ExitTree() => _count?.Cancel();

    public override void FocusDefault() => _first?.GrabFocus();

    public override void OnAction(string action)
    {
        if (action != Pad.Secondary)
        {
            return;
        }
        if (_dir == null)
        {
            TypePath();
        }
        else
        {
            Pick();
        }
    }

    private void Pick()
    {
        if (_dir == null)
        {
            return;
        }
        var dir = _dir;
        var picked = _picked;
        App.PopTo(_returnTo);
        picked(dir);
    }

    private void OpenPlace(FolderPlace place)
    {
        if (place.Kind != "practice")
        {
            App.Push(new FolderBrowserPage(place.Path, _picked, _returnTo));
            return;
        }
        App.Busy("Making the practice folder…", (_, _) => Task.Run(() => PracticeFolder.Create(place.Path)), made =>
        {
            App.Success("Practice folder ready: add “Movies” as Movies and “TV Shows” as TV shows");
            App.Push(new FolderBrowserPage(place.Path, _picked, _returnTo));
        }, cancellable: false);
    }

    private void TypePath()
    {
        App.Push(new TextEntryPage("Folder path", "", text =>
        {
            if (FolderPlaces.Normalize(text, Host.Paths.Home) is not { } path)
            {
                App.Error("That isn't a full folder path. Start with / or ~" + (OperatingSystem.IsWindows() ? @", a drive letter (D:\) or \\server\share." : "."));
                return;
            }
            if (!Directory.Exists(path))
            {
                App.Error($"Can't find {path}. Is the drive plugged in, or the share mounted?");
                return;
            }
            App.Push(new FolderBrowserPage(path, _picked, _returnTo));
        }, TypeHint));
    }
}

/// <summary>
/// Adding or editing one folder source: its name (typed on Lightcone's keyboard), what it holds
/// (movies, TV shows or videos) and where it is. The same page in both layouts.
/// </summary>
public partial class FolderSetupPage : Screen
{
    private readonly LocalFolder? _existing;
    private string _path;
    private string _name;
    private string _kind;
    private Control? _first;
    private string? _focus;

    public FolderSetupPage(LocalFolder? existing, string path)
    {
        _existing = existing;
        _path = path;
        var home = Main.Instance.Host!.Paths.Home;
        _name = existing?.Name ?? FolderPlaces.SuggestName(path, home);
        _kind = existing?.Kind ?? FolderPlaces.GuessKind(path);
    }

    public override string Crumb => _existing == null ? "Add folder" : _existing.Name;

    protected override void Build()
    {
        var col = Column(Desktop ? 8 : 12);
        AddChild(Faded(Scroller(col)));
        col.AddChild(UiTheme.Label(_existing == null ? "Add a folder" : $"Edit {_existing.Name}", Desktop ? UiTheme.TitleSize - 8 : UiTheme.TitleSize - 4, UiTheme.Text));
        var rows = new List<Control>();
        void Row(string key, ListRow row)
        {
            row.SetMeta(PosterTile.NoHelp, true);
            row.SetMeta("key", key);
            col.AddChild(row);
            rows.Add(row);
        }
        Row("name", new ListRow("Name", _name, "Change", UiTheme.Accent, onPress: () => App.Push(new TextEntryPage("Folder name", _name, t =>
        {
            if (t.Trim() is { Length: > 0 } n)
            {
                _name = n.Length > 60 ? n[..60] : n;
                Refocus("name");
            }
        }, "What Home, search and Sources call this folder.")), help: "The name shown on Home and in search."));
        Row("path", new ListRow("Folder", _path, Directory.Exists(_path) ? "Change" : "Not found", Directory.Exists(_path) ? UiTheme.Accent : UiTheme.Warn,
            onPress: () => App.Push(new FolderBrowserPage(FolderPlaces.Parent(_path) is { } up && Directory.Exists(up) ? up : null, p =>
            {
                _path = p;
                if (_existing == null)
                {
                    _name = FolderPlaces.SuggestName(p, Host.Paths.Home);
                }
                Refocus("path");
            }, this)), help: "Where the files are. Subfolders are included."));
        col.AddChild(Section("What's in it"));
        foreach (var kind in LocalFolder.Kinds)
        {
            var k = kind;
            var on = k == _kind;
            Row("kind:" + k, new ListRow(LocalFolder.KindLabel(k), LocalFolder.KindHelp(k), on ? "Chosen" : null, on ? UiTheme.Good : null, onPress: () =>
            {
                _kind = k;
                Refocus("kind:" + k);
            }, help: LocalFolder.KindHelp(k)));
            if (rows[^1] is ListRow lr)
            {
                lr.CustomMinimumSize = new Vector2(0, Desktop ? 70 : 92);
            }
        }
        var save = new ActionButton(_existing == null ? "Add to library" : "Save changes", Save,
            _existing == null ? "Adds the folder; Lightcone looks through it straight away and keeps watching it for new files." : "Saves the changes; the folder is looked through again.");
        save.SetMeta("key", "save");
        col.AddChild(save);
        rows.Add(save);
        if (_existing != null)
        {
            var remove = new ActionButton("Remove from Lightcone", () => App.Confirm($"Stop showing {_existing.Name}? The files stay where they are.", "Remove", () =>
            {
                Host.RemoveFolder(_existing);
                App.PopTo(this);
                App.Pop();
                App.Toast($"{_existing.Name} removed");
            }), "Takes the folder out of the library. Nothing on disk is touched.");
            col.AddChild(remove);
            rows.Add(remove);
        }
        var cancel = new ActionButton("Cancel", () => App.Pop(), "Goes back without changing anything.");
        col.AddChild(cancel);
        rows.Add(cancel);
        Focus.Column(rows);
        _first = rows.FirstOrDefault();
        if (_focus != null && rows.FirstOrDefault(r => r.HasMeta("key") && (string)r.GetMeta("key") == _focus) is { } f)
        {
            _first = f;
        }
    }

    private void Refocus(string key)
    {
        _focus = key;
        Rebuild();
    }

    public override void FocusDefault() => _first?.GrabFocus();

    private void Save()
    {
        if (Host.FolderAt(_path) is { } other && other != _existing)
        {
            App.Error($"That folder is in your library already, as {other.Name}. Edit it on the Sources page instead.");
            return;
        }
        if (_name.Trim().Length == 0)
        {
            App.Error("Give the folder a name first.");
            return;
        }
        var folder = new LocalFolder(_path, _name.Trim(), _kind);
        if (folder == _existing)
        {
            App.Pop();
            return;
        }
        Host.SaveFolder(folder, _existing);
        App.Pop();
        App.Success(_existing == null
            ? $"{folder.Name} added. Looking for {LocalFolder.KindLabel(folder.Kind).ToLowerInvariant()}…"
            : $"{folder.Name} saved");
    }
}
