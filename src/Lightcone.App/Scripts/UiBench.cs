using System.Globalization;
using System.Net;
using System.Text;
using Godot;
using Lightcone.App.Ui;
using Lightcone.Host;
using Lightcone.Host.Library;

namespace Lightcone.App;

/// <summary>
/// <c>--ui-bench[=movies] &lt;out-dir&gt;</c>: loads a large made-up library (default 8000 movies and
/// 1000 shows with 20 episodes each, posters from a local test server with a little latency, like a
/// Plex server on the LAN), then drives the UI with scripted input and records every frame:
/// tab switches, holding down through the Movies grid, opening a title and going back, the same in
/// Desktop mode with the wheel and the list view. Writes ui-bench.txt with frame-time stats per
/// phase, then quits. Vsync is off so the numbers are what a frame really costs.
/// </summary>
public partial class UiBench : Node
{
    private readonly string _outDir;
    private readonly int _movies;
    private readonly List<(double At, double Ms)> _frames = new();
    private readonly List<string> _report = new();
    private ulong _last;
    private HttpListener? _server;
    private int _posterRequests;
    private AppSettings? _settings;

    public UiBench(string outDir, int movies)
    {
        _outDir = outDir;
        _movies = movies;
    }

    public override void _Ready()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        Directory.CreateDirectory(_outDir);
        Run();
    }

    public override void _Process(double delta)
    {
        var now = Time.GetTicksUsec();
        if (_last != 0)
        {
            _frames.Add((now / 1e6, (now - _last) / 1000.0));
        }
        _last = now;
    }

    private double Now => Time.GetTicksUsec() / 1e6;

    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private async void Run()
    {
        try
        {
            await RunInner();
        }
        catch (Exception e)
        {
            GD.PushError($"ui-bench failed: {e}");
            _report.Add("FAILED: " + e);
        }
        Finish();
    }

    private async Task RunInner()
    {
        var host = Main.Instance.Host!;
        _settings = host.Settings;  // put back when done: the bench can run on a real install
        host.SaveSettings(host.Settings with { AnimatedBackground = false, CheckForUpdates = false, Layout = "controller", DesktopView = "grid" });
        Main.Instance.ApplyLayout("controller");
        Main.Instance.RefreshBackground();
        var port = StartPosterServer();
        var shows = Math.Max(1, _movies / 8);
        var t0 = Now;
        host.Library.Add(new SyntheticSource(_movies, shows, 20, $"http://127.0.0.1:{port}/poster"));
        _report.Add($"library      {_movies} movies, {shows} shows x 20 episodes ({host.Library.All.Count()} items), added in {(Now - t0) * 1000:0} ms");
        _report.Add($"platform     {Lightcone.Core.Platform.Name}, {OS.GetProcessorName()} x{OS.GetProcessorCount()}, {RenderingServer.GetVideoAdapterName()}, driver {RenderingServer.GetCurrentRenderingDriverName()}, window {DisplayServer.WindowGetSize()}");
        _report.Add("");
        await Wait(4);
        Phase("home-idle", () => { }, 2);
        await Wait(2);

        // ---- Controller mode ----
        for (var round = 0; round < 3; round++)
        {
            await Hitch($"tab-home-to-movies#{round}", () => Tap(JoyButton.RightShoulder), 1.5);
            await Hitch($"tab-movies-to-shows#{round}", () => Tap(JoyButton.RightShoulder), 1.5);
            await Hitch($"tab-shows-to-movies#{round}", () => Tap(JoyButton.LeftShoulder), 1.5);
            await Hitch($"tab-movies-to-home#{round}", () => Tap(JoyButton.LeftShoulder), 1.5);
        }
        Tap(JoyButton.RightShoulder);
        await Wait(2);
        Nodes("movies-open");
        await Hold("grid-hold-down", JoyButton.DpadDown, 6);
        await Hold("grid-hold-up", JoyButton.DpadUp, 3);
        await Hold("grid-hold-right", JoyButton.DpadRight, 3);
        await Wait(1.5);
        await Hold("grid-hold-down-posters-cached", JoyButton.DpadDown, 4);
        await Wait(1);
        for (var i = 0; i < 3; i++)
        {
            await Hitch($"open-detail#{i}", () => Tap(JoyButton.A), 1.5);
            await Hitch($"back-to-grid#{i}", () => Tap(JoyButton.B), 1.5);
        }
        await Hitch("shows-tab", () => Tap(JoyButton.RightShoulder), 2);
        await Hold("shows-hold-down", JoyButton.DpadDown, 4);

        // ---- Desktop mode ----
        await Hitch("to-desktop-mode", () =>
        {
            Main.Instance.ApplyLayout("desktop");
            Main.Instance.SwitchTab("Home");
        }, 2.5);
        for (var round = 0; round < 3; round++)
        {
            await Hitch($"desktop-tab-movies#{round}", () => Key(Godot.Key.Key2, ctrl: true), 1.5);
            await Hitch($"desktop-tab-shows#{round}", () => Key(Godot.Key.Key3, ctrl: true), 1.5);
            await Hitch($"desktop-tab-home#{round}", () => Key(Godot.Key.Key1, ctrl: true), 1.5);
        }
        Key(Godot.Key.Key2, ctrl: true);
        await Wait(2);
        Nodes("desktop-movies-open");
        await Wheel("desktop-wheel-down", 5, down: true);
        await Wheel("desktop-wheel-up", 2, down: false);
        await Hitch("desktop-list-view", () =>
        {
            host.SaveSettings(host.Settings with { DesktopView = "list" });
            Main.Instance.SwitchTab("Movies");
        }, 2);
        await Wheel("desktop-list-wheel", 3, down: true);
        await Hitch("desktop-grid-view", () =>
        {
            host.SaveSettings(host.Settings with { DesktopView = "grid" });
            Main.Instance.SwitchTab("Movies");
        }, 2);
        Main.Instance.ApplyLayout("controller");
        await Wait(1);
        _report.Add("");
        _report.Add($"posters      {_posterRequests} requests to the test server");
        _report.Add($"memory       {OS.GetStaticMemoryUsage() / 1048576.0:0} MB engine, {GC.GetTotalMemory(false) / 1048576.0:0} MB .NET, {Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed) / 1048576.0:0} MB textures");
    }

    // ---- measuring ----

    /// <summary>Frames over the next <paramref name="seconds"/> after <paramref name="act"/>.</summary>
    private void Phase(string name, Action act, double seconds) => _ = Measure(name, act, seconds, hitch: false);

    private Task Hitch(string name, Action act, double seconds) => Measure(name, act, seconds, hitch: true);

    private async Task Measure(string name, Action act, double seconds, bool hitch)
    {
        var from = Now;
        var count = _frames.Count;
        act();
        await Wait(seconds);
        var ms = _frames.Skip(count).Where(f => f.At >= from).Select(f => f.Ms).ToList();
        _report.Add(hitch ? HitchLine(name, ms) : StatsLine(name, ms));
    }

    private async Task Hold(string name, JoyButton b, double seconds)
    {
        var from = Now;
        var count = _frames.Count;
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = true });
        await Wait(seconds);
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = false });
        var ms = _frames.Skip(count).Where(f => f.At >= from).Select(f => f.Ms).ToList();
        var focus = GetViewport().GuiGetFocusOwner();
        _report.Add(StatsLine(name, ms) + $"  focus={focus?.TooltipText.Split('\n')[0]}");
        await Wait(0.6);
    }

    private async Task Wheel(string name, double seconds, bool down)
    {
        var from = Now;
        var count = _frames.Count;
        var at = GetViewport().GetVisibleRect().Size * new Vector2(0.6f, 0.6f);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        while (Now - from < seconds)
        {
            var b = down ? MouseButton.WheelDown : MouseButton.WheelUp;
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = true, Position = at, GlobalPosition = at, Factor = 1 });
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = false, Position = at, GlobalPosition = at, Factor = 1 });
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        var ms = _frames.Skip(count).Where(f => f.At >= from).Select(f => f.Ms).ToList();
        _report.Add(StatsLine(name, ms));
    }

    private void Nodes(string name) =>
        _report.Add($"{name,-34} nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):0}, objects {Performance.GetMonitor(Performance.Monitor.ObjectCount):0}");

    private static string StatsLine(string name, List<double> ms)
    {
        if (ms.Count == 0)
        {
            return $"{name,-34} no frames";
        }
        var s = ms.OrderBy(x => x).ToList();
        double P(double q) => s[Math.Min(s.Count - 1, (int)(q * s.Count))];
        return string.Create(CultureInfo.InvariantCulture,
            $"{name,-34} frames {ms.Count,5}  avg {ms.Average(),6:0.0} ms  p50 {P(0.5),6:0.0}  p95 {P(0.95),6:0.0}  p99 {P(0.99),6:0.0}  max {s[^1],7:0.0}  >33ms {ms.Count(x => x > 33.4),4}");
    }

    private static string HitchLine(string name, List<double> ms) =>
        ms.Count == 0
            ? $"{name,-34} no frames"
            : string.Create(CultureInfo.InvariantCulture,
                $"{name,-34} worst frame {ms.Max(),7:0.0} ms  next worst {ms.OrderByDescending(x => x).Skip(1).FirstOrDefault(),6:0.0}  >33ms {ms.Count(x => x > 33.4),3}  frames {ms.Count}");

    private void Finish()
    {
        var text = $"Lightcone UI bench {DateTime.Now:yyyy-MM-dd HH:mm}, {Lightcone.Host.Updates.AppUpdater.DisplayVersion(Main.Instance.Host!.Updater.CurrentVersion)}\n" + string.Join('\n', _report) + "\n";
        File.WriteAllText(Path.Combine(_outDir, "ui-bench.txt"), text);
        GD.Print(text);
        AppLog.Info("ui-bench done");
        _server?.Stop();
        if (Main.Instance.Host is { } host)
        {
            host.Library.Remove(SyntheticSource.SourceId);
            if (_settings != null)
            {
                host.SaveSettings(_settings);
            }
        }
        GetTree().Quit();
    }

    // ---- input ----

    private static void Tap(JoyButton b)
    {
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = true });
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = false });
        Input.FlushBufferedEvents();
    }

    private static void Key(Key k, bool ctrl = false)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, CtrlPressed = ctrl, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, CtrlPressed = ctrl, Pressed = false });
        Input.FlushBufferedEvents();
    }

    // ---- poster server ----

    /// <summary>Serves made-up posters (JPEG, 300 x 450) with 20-60 ms latency, like Plex's photo transcoder on a LAN.</summary>
    private int StartPosterServer()
    {
        for (var port = 18650; port < 18700; port++)
        {
            try
            {
                var l = new HttpListener();
                l.Prefixes.Add($"http://127.0.0.1:{port}/");
                l.Start();
                _server = l;
                var cache = new System.Collections.Concurrent.ConcurrentDictionary<int, byte[]>();
                Task.Run(async () =>
                {
                    while (l.IsListening)
                    {
                        HttpListenerContext ctx;
                        try
                        {
                            ctx = await l.GetContextAsync();
                        }
                        catch (Exception) when (!l.IsListening)
                        {
                            return;
                        }
                        catch (HttpListenerException)
                        {
                            continue;
                        }
                        _ = Task.Run(async () =>
                        {
                            Interlocked.Increment(ref _posterRequests);
                            var n = int.TryParse(Path.GetFileNameWithoutExtension(ctx.Request.Url!.AbsolutePath), out var v) ? v : 0;
                            await Task.Delay(20 + n % 41);
                            var bytes = cache.GetOrAdd(n, MakePoster);
                            ctx.Response.ContentType = "image/jpeg";
                            ctx.Response.ContentLength64 = bytes.Length;
                            try
                            {
                                await ctx.Response.OutputStream.WriteAsync(bytes);
                                ctx.Response.Close();
                            }
                            catch (Exception)
                            {
                                // client went away
                            }
                        });
                    }
                });
                return port;
            }
            catch (HttpListenerException)
            {
            }
        }
        throw new InvalidOperationException("no free port for the poster server");
    }

    private static byte[] MakePoster(int n)
    {
        var img = Image.CreateEmpty(300, 450, false, Image.Format.Rgb8);
        var c = Color.FromHsv(n * 0.137f % 1f, 0.55f, 0.55f);
        img.Fill(c);
        img.FillRect(new Rect2I(0, 300, 300, 150), c.Darkened(0.5f));
        img.FillRect(new Rect2I(30 + n % 120, 40, 90, 200), c.Lightened(0.4f));
        // A bit of noise so the JPEG is about poster-sized (30-60 KB).
        var rnd = new Random(n);
        for (var i = 0; i < 6000; i++)
        {
            img.SetPixel(rnd.Next(300), rnd.Next(450), c.Lerp(Colors.White, (float)rnd.NextDouble()));
        }
        return img.SaveJpgToBuffer(0.85f);
    }
}
