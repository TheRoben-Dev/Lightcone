using System.Diagnostics;
using Lightcone.Web;
using Xunit;

public sealed class ScenesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-scenes-").FullName;
    private static readonly Account Ann = new() { Id = "ann", Username = "ann", DisplayName = "Ann" };

    public void Dispose() => Directory.Delete(_dir, true);

    private static Scene One(string id, string who = "ann", bool shared = true, bool ready = true) =>
        new() { Id = id, AccountId = who, ItemId = "m1", Kind = "movie", Title = "Heat", Shared = shared, Ready = ready, Start = 60, Length = 5 };

    private static ProbeInfo Film(int w = 1920, int h = 800, bool hdr = false) => new("matroska", 7200, "hevc", w, h, hdr, false, [new(1, "eac3", 6, "eng", null, true)], []);

    private static string After(List<string> args, string name) => args[args.LastIndexOf(name) + 1];

    private static (int Code, string Out) Run(string tool, params string[] args)
    {
        var psi = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }
        using var p = Process.Start(psi)!;
        _ = p.StandardError.ReadToEndAsync();
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, text);
    }

    [Fact]
    public void What_was_half_made_is_dropped_at_the_next_start_with_its_files()
    {
        var s = new Scenes(_dir);
        s.Add(One("aa"));
        s.Add(One("bb", ready: false));
        File.WriteAllText(s.VideoPath("aa"), "a");
        File.WriteAllText(s.VideoPath("bb") + ".tmp", "b");
        Assert.True(s.Busy);

        s = new Scenes(_dir);
        Assert.Equal(["aa"], s.All.Select(x => x.Id));
        Assert.True(File.Exists(s.VideoPath("aa")));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "scenes"), "bb*"));
        Assert.False(s.Busy);
    }

    [Fact]
    public void Only_a_few_wait_at_a_time_per_person()
    {
        var s = new Scenes(_dir);
        foreach (var id in new[] { "a", "b", "c" })
        {
            s.Add(One(id, ready: false));
        }
        Assert.Throws<ClipException>(() => s.Add(One("d", ready: false)));
        s.Add(One("e", who: "bo", ready: false));
    }

    [Fact]
    public void Removing_an_account_takes_its_scenes_and_likes_but_not_its_comments()
    {
        var s = new Scenes(_dir);
        s.Add(One("aa"));
        s.Add(One("bb", who: "bo"));
        s.Like("bb", "ann", true);
        s.Comment("bb", Ann, "Yes");
        File.WriteAllText(s.VideoPath("aa"), "a");
        s.ForgetAccount("ann");
        var left = Assert.Single(s.All);
        Assert.Empty(left.Likes);
        Assert.Single(left.Comments);
        Assert.False(File.Exists(s.VideoPath("aa")));
    }

    [Fact]
    public void A_deleted_scene_takes_its_messages_along_and_leaves_the_others()
    {
        var m = new Messages(Path.Combine(_dir, "messages"));
        m.Add("ann", "bo", "Look", title: "Heat", scene: "aa");
        m.Add("ann", "bo", "Another", title: "Heat", scene: "bb");
        m.Add("ann", "cy", null, title: "Heat", scene: "aa");
        m.Add("bo", "ann", "Nice");
        Assert.True(m.HasScene("aa"));
        Assert.Equal(2, m.DropScene("aa").Count);
        Assert.False(m.HasScene("aa"));
        Assert.Equal(["Another", "Nice"], m.Between("ann", "bo").Messages.Select(x => x.Text));
        Assert.Empty(m.Of("cy"));
    }

    [Fact]
    public void Hdr_is_brought_to_ordinary_colours_and_nothing_gets_larger_than_1080p()
    {
        var a = Scenes.Args(new SceneCut("/f.mkv", 100, 8, Film(3840, 1600, hdr: true), 1), null, "/o.mp4");
        Assert.Contains("tonemap", After(a, "-filter_complex"));
        Assert.Contains("min(ih,1080)", After(a, "-filter_complex"));
        Assert.Equal("100", After(a, "-ss"));
        Assert.Contains("0:1", a);
        Assert.DoesNotContain("tonemap", After(Scenes.Args(new SceneCut("/f.mkv", 100, 8, Film(), 1), null, "/o.mp4"), "-filter_complex"));
    }

    [Fact]
    public void Picture_subtitles_are_read_from_a_bit_earlier_and_cut_off_again()
    {
        var a = Scenes.Args(new SceneCut("/f.mkv", 100, 8, Film(), 1, ImageSub: 3), null, "/o.mp4");
        Assert.Equal("90", After(a, "-ss"));
        Assert.Contains("[0:3]scale=1920:-2", After(a, "-filter_complex"));
        Assert.Contains("trim=start=10", After(a, "-filter_complex"));
        Assert.StartsWith("atrim=start=10", After(a, "-af"));
        Assert.Equal("0", After(Scenes.Args(new SceneCut("/f.mkv", 4, 8, Film(), 1, ImageSub: 3), null, "/o.mp4"), "-ss"));
    }

    [Fact]
    public async Task A_scene_is_exactly_what_was_picked_with_its_subtitle_in_the_picture()
    {
        // A black film that is red from second 10 to 14, between two keyframes, with a tone.
        var film = Path.Combine(_dir, "film's [cut], 1.mkv");
        Assert.Equal(0, Run("ffmpeg", "-v", "error", "-y", "-f", "lavfi", "-i", "color=black:s=640x360:r=24:d=30", "-f", "lavfi", "-i", "sine=d=30",
            "-vf", "drawbox=c=red:t=fill:enable='between(t,10,13.99)'", "-g", "200", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", film).Code);
        var (_, json) = Run("ffprobe", "-v", "error", "-print_format", "json", "-show_format", "-show_streams", film);
        var probe = Clips.Probe(json)!.Info;
        var odd = Path.Combine(_dir, "it's, here: [1]");
        var s = new Scenes(odd);
        const string ass = "[Script Info]\nScriptType: v4.00+\nPlayResX: 640\nPlayResY: 360\n[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, Alignment\nStyle: D,Liberation Sans,60,&H00FFFFFF,2\n[Events]\nFormat: Layer, Start, End, Style, Text\nDialogue: 0,0:00:00.00,0:00:02.00,D,HELLO\n";
        foreach (var (id, sub) in new[] { ("aa", (string?)null), ("bb", ass) })
        {
            s.Add(One(id, ready: false));
            var made = await s.CutAsync(id, new SceneCut(film, 10, 3.5, probe, probe.Audio[0].Index, sub));
            Assert.NotNull(made);
            Assert.True(made.Ready);
            Assert.InRange(made.Length, 3.4, 3.7);
        }
        Assert.Equal((255, 0), Look("aa", 0.05));
        Assert.Equal((255, 0), Look("aa", 3.4));
        Assert.Equal((255, 255), Look("bb", 1));
        Assert.Equal((255, 0), Look("bb", 3));
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(odd, "scenes")), f => Path.GetExtension(f) is not (".mp4" or ".jpg"));

        // The brightest red and the brightest green in one frame: green there is only in white letters.
        (int Red, int Green) Look(string id, double at)
        {
            var raw = Path.Combine(_dir, "frame.rgb");
            Assert.Equal(0, Run("ffmpeg", "-v", "error", "-y", "-ss", at.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", s.VideoPath(id), "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", raw).Code);
            var d = File.ReadAllBytes(raw);
            int Most(int c) => Enumerable.Range(0, d.Length / 3).Max(i => d[i * 3 + c]);
            return (Most(0) > 240 ? 255 : Most(0), Most(1) > 200 ? 255 : Most(1) < 20 ? 0 : Most(1));
        }
    }

    [Fact]
    public async Task A_film_that_cant_be_read_leaves_nothing_behind()
    {
        var s = new Scenes(_dir);
        s.Add(One("aa", ready: false));
        Assert.Null(await s.CutAsync("aa", new SceneCut("/nowhere.mkv", 10, 3, Film(), 1)));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "scenes")));
    }
}
