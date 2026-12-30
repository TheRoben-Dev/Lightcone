using Lightcone.Core;
using Lightcone.Host;
using Lightcone.Host.Library;
using Lightcone.Web;
using Xunit;

public class RememberedTracksTests
{
    private static SubtitleTrack Sub(int i, string? lang, string? title, bool forced = false) => new(i, "subrip", lang, title, false, forced, false);

    private static readonly SubtitleTrack[] Film = [Sub(2, "eng", null), Sub(3, "eng", "SDH"), Sub(4, "eng", null, true), Sub(5, null, null)];

    private static TrackChoice Picked(SubtitleTrack t, bool off = false)
    {
        var lists = new UserLists(null);
        lists.RememberTracks("x", subtitle: "fre", subtitlesOff: false);
        lists.RememberTracks("x", subtitlesOff: false, subtitleTrack: Streams.Mark(t));
        if (off)
        {
            lists.RememberTracks("x", subtitlesOff: true);
        }
        return lists.TrackChoice("x")!;
    }

    [Fact]
    public void Each_track_of_a_film_comes_back_also_without_a_language()
    {
        foreach (var t in Film)
        {
            Assert.Equal(t.Index, Streams.RememberedSubtitle(Film, Picked(t)));
        }
        var off = Picked(Film[1], off: true);
        Assert.True(off.SubtitlesOff);
        Assert.Equal(3, Streams.RememberedSubtitle(Film, off));  // for turning them on again
    }

    [Fact]
    public void Another_episode_gets_the_track_like_it()
    {
        SubtitleTrack[] next = [Sub(3, "eng", null), Sub(4, "swe", null), Sub(6, "eng", "SDH")];
        Assert.Equal(6, Streams.RememberedSubtitle(next, Picked(Film[1])));
        Assert.Equal(3, Streams.RememberedSubtitle(next, Picked(Film[0])));
        Assert.Null(Streams.RememberedSubtitle(next, Picked(Film[3])));
        // Found online: this episode's own found one.
        Assert.Equal(1001, Streams.RememberedSubtitle([.. next, Sub(1000, "sv", "a"), Sub(1001, "en", "b")], Picked(Sub(1000, "en", "c"))));
    }

    [Fact]
    public void Audio_comes_back_by_track_too()
    {
        AudioTrack[] film = [new(1, "ac3", 6, "eng", null, true), new(2, "aac", 2, "eng", "Commentary", false)];
        var lists = new UserLists(null);
        lists.RememberTracks("x", audioTrack: Streams.Mark(film[1]));
        Assert.Equal(2, Streams.RememberedAudio(film, lists.TrackChoice("x")));
        lists.RememberTracks("x", audio: "jpn");  // a language chosen elsewhere takes over
        Assert.Null(Streams.RememberedAudio(film, lists.TrackChoice("x")));
    }

    [Fact]
    public void Choices_survive_a_restart_and_anime_keeps_a_picked_track()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.Delete(file);
            new UserLists(file).RememberTracks("x", subtitlesOff: false, subtitleTrack: Streams.Mark(Film[3]));
            var again = new UserLists(file).TrackChoice("x");
            Assert.Equal(5, again!.SubtitleTrack!.Index);
            var (choice, signs) = AnimeTracks.Subtitles(again, new AppSettings { AnimeAudio = "dub" }, true, "eng");
            Assert.False(signs);
            Assert.NotNull(choice!.SubtitleTrack);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
