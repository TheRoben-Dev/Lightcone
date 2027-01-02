using System.Diagnostics;
using System.Globalization;
using Lightcone.Host.Library;
using Lightcone.Web;
using Xunit;

public class IntrosTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("intros").FullName;
    private string Root => Path.Combine(_dir, "Show", "Season 01");

    public IntrosTests() => Directory.CreateDirectory(Root);
    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class World : IIntroWorld
    {
        public volatile bool Busy;
        public List<CheckFile> Files = [];
        public Task<bool> BusyAsync(CancellationToken ct) => Task.FromResult(Busy);
        public Task<List<CheckFile>> ListAsync(string? titleId, CancellationToken ct) => Task.FromResult(Files.Where(f => titleId == null || f.TitleId == titleId).ToList());
    }

    private static CheckFile Ep(string path, int n) => new("f" + n, "e" + n, "show", "Show", 2000, true, $"S01E{n:00} · Name", path, null, ["en"], ["en"]);
    private Intros New(World w) => new(Path.Combine(_dir, "intros.json"), w) { Beat = TimeSpan.FromMilliseconds(50), Settle = TimeSpan.Zero };

    /// <summary>Music nobody else has: a new note every quarter of a second, in three voices.</summary>
    private static float[] Tune(int seed, double seconds)
    {
        const int rate = 22050;
        var (rng, x) = (new Random(seed), new float[(int)(seconds * rate)]);
        for (var voice = 0; voice < 3; voice++)
        {
            double phase = 0, hz = 0;
            for (var i = 0; i < x.Length; i++)
            {
                if (i % (rate / 4) == 0)
                {
                    hz = 110 * Math.Pow(2, rng.Next(0, 40) / 12.0);
                }
                phase += hz * 2 * Math.PI / rate;
                x[i] += (float)((Math.Sin(phase) + 0.4 * Math.Sin(2 * phase) + 0.2 * Math.Sin(3 * phase)) * 0.15 + (rng.NextDouble() - 0.5) * 0.01);
            }
        }
        return x;
    }

    /// <summary>An episode of these pieces, each with its own sound codec so nothing is the same to the byte.</summary>
    private string Episode(int n, params float[][] parts)
    {
        var (raw, path) = (Path.Combine(_dir, $"{n}.raw"), Path.Combine(Root, $"Show S01E{n:00}.mkv"));
        var all = parts.SelectMany(p => p).ToArray();
        File.WriteAllBytes(raw, System.Runtime.InteropServices.MemoryMarshal.AsBytes(all.AsSpan()).ToArray());
        var codec = (n % 3) switch { 0 => "-c:a aac -b:a 96k", 1 => "-c:a ac3 -b:a 192k -ac 2", _ => "-c:a libopus -b:a 64k -filter:a volume=0.5" };
        var psi = new ProcessStartInfo("ffmpeg", $"-v error -y -f f32le -ar 22050 -ac 1 -i \"{raw}\" -ar 48000 {codec} \"{path}\"") { RedirectStandardError = true };
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, err);
        File.Delete(raw);
        return path;
    }

    private static async Task Until(Func<bool> ok)
    {
        for (var i = 0; i < 1200; i++)
        {
            if (ok()) return;
            await Task.Delay(50);
        }
        throw new TimeoutException();
    }

    private static void Near(double want, double? got, double by = 1.5) => Assert.True(got is { } g && Math.Abs(g - want) <= by, string.Create(CultureInfo.InvariantCulture, $"wanted {want}, got {got}"));

    [Fact]
    public async Task IntroAndCreditsAreFoundWhereverTheyAre()
    {
        var (theme, end) = (Tune(1, 40), Tune(2, 30));
        double[] open = [0, 20, 45, 70];
        var w = new World();
        var lengths = new List<double>();
        for (var n = 1; n <= 4; n++)
        {
            // Episode 4 has a preview of 25 seconds behind its credits.
            double body = 400 - open[n - 1], after = n == 4 ? 25 : 4;
            w.Files.Add(Ep(Episode(n, Tune(10 + n, open[n - 1]), theme, Tune(20 + n, body), end, Tune(30 + n, after)), n));
            lengths.Add(open[n - 1] + 40 + body + 30 + after);
        }
        var c = New(w);
        using var stop = new CancellationTokenSource();
        w.Busy = true;
        var run = c.RunAsync(stop.Token);
        await Until(() => c.Waiting);
        Assert.Null(c.Of(w.Files[0]));
        w.Busy = false;
        c.Look();
        await Until(() => w.Files.All(f => c.Of(f) != null));
        for (var n = 1; n <= 4; n++)
        {
            var r = c.Of(w.Files[n - 1])!;
            Near(open[n - 1], r.Intro?.Start);
            Near(open[n - 1] + 40, r.Intro?.End);
            Near(440, r.Credits?.Start);
            Near(470, r.Credits?.End);
            Assert.Equal(n != 4, c.Markers("e" + n, "show", lengths[n - 1]).Single(m => m.Kind == Marker.Credits).Final);
        }
        // Another file in its place has other times, and a show can be left out.
        Assert.Empty(c.Markers("e1", "show", 1000));
        c.TurnOff("show", true);
        Assert.Empty(c.Markers("e1", "show", lengths[0]));
        c.TurnOff("show", false);
        // A move takes them along.
        c.Moved(p => p.Replace(Root, "/nas/Show"), new Dictionary<string, string> { ["e1"] = "new1" });
        Assert.Equal(2, c.Markers("new1", "show", lengths[0]).Count);
        Assert.Empty(c.Markers("e1", "show", lengths[0]));
        stop.Cancel();
        await run;
    }

    [Fact]
    public async Task ASecondEpisodeBringsTheFirstOneItsIntro()
    {
        var theme = Tune(1, 30);
        var w = new World { Files = [Ep(Episode(1, theme, Tune(11, 300)), 1)] };
        var c = New(w);
        using var stop = new CancellationTokenSource();
        var run = c.RunAsync(stop.Token);
        await Until(() => c.Of(w.Files[0]) != null);
        Assert.Null(c.Of(w.Files[0])!.Intro);
        w.Files = [.. w.Files, Ep(Episode(2, Tune(12, 30), theme, Tune(13, 300)), 2)];
        c.Soon("show");
        await Until(() => w.Files.All(f => c.Of(f)?.Intro != null));
        Near(0, c.Of(w.Files[0])!.Intro!.Start);
        Near(30, c.Of(w.Files[1])!.Intro!.Start);
        stop.Cancel();
        await run;
    }

    [Fact]
    public async Task UnrelatedSoundAndSilenceHaveNothingInCommon()
    {
        var w = new World();
        for (var n = 1; n <= 4; n++)
        {
            w.Files.Add(Ep(Episode(n, new float[22050 * 40], Tune(40 + n, 340), new float[22050 * 30]), n));
        }
        var c = New(w);
        using var stop = new CancellationTokenSource();
        var run = c.RunAsync(stop.Token);
        await Until(() => w.Files.All(f => c.Of(f) != null));
        Assert.All(w.Files, f => Assert.True(c.Of(f) is { Intro: null, Credits: null }, c.Of(f)!.ToString()));
        stop.Cancel();
        await run;
    }

    [Fact]
    public void ASceneFromOneRecapGetsNoVotes()
    {
        List<Shared> theme = [new(800, 300, 400)], recap = [new(0, 2000, 500), new(805, 900, 395)];
        Assert.Equal((800, 1200), SoundMatch.Agree([theme, recap, theme], 180));
        Assert.Null(SoundMatch.Agree([recap, [], []], 180));
        Assert.Equal((800, 1200), SoundMatch.Agree([theme], 180));
        // The same episode twice: all of it is alike, and that is no intro.
        Assert.Null(SoundMatch.Agree([[new(0, 0, 4000)]], 180));
    }

    [Fact]
    public void ChaptersThatSayItGoFirst()
    {
        static (IntroSpan? Intro, IntroSpan? Credits) Of(bool film, params (double At, string? Name)[] c) => Intros.FromChapters(c.Select(x => new Chapter(x.At, x.Name)).ToList(), 1440, film);
        var anime = Of(false, (0, "Intro"), (60, "OP"), (150, "Part A"), (700, "Part B"), (1290, "Ending"), (1380, "Preview"));
        Assert.Equal(new IntroSpan(60, 150, "chapter"), anime.Intro);
        Assert.Equal(new IntroSpan(1290, 1380, "chapter"), anime.Credits);
        Assert.Equal(new IntroSpan(30, 90, "chapter"), Of(false, (0, null), (30, "Intro"), (90, null)).Intro);
        // A film's opening is the film, and a chapter that only sounds like it isn't it.
        Assert.Equal((null, null), Of(true, (0, "Opening"), (100, "The Ending of Things"), (1000, null)));
        Assert.Equal(1300, Of(true, (0, null), (1300, "End Credits")).Credits!.Start);
        Assert.Null(Of(false, (0, "Opening"), (600, null)).Intro);
        Assert.Null(Of(false, (0, null), (100, "Credits"), (160, null)).Credits);
    }
}
