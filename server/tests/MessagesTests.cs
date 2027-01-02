using Lightcone.Web;
using Xunit;

public sealed class MessagesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-messages-").FullName;
    private static readonly SentTitle Dune = new("tmdb:movie:1", "movie", 2021);

    public void Dispose() => Directory.Delete(_dir, true);

    private Messages Make() => new(Path.Combine(_dir, "messages"));

    [Fact]
    public void Both_see_the_same_chat_and_it_survives_a_restart()
    {
        var m = Make();
        m.Add("ann", "bo", "Hi");
        m.Add("bo", "ann", "Hello", Dune, "Dune");
        m.Add("cy", "ann", "Hey");

        m = Make();
        Assert.Equal(["Hi", "Hello"], m.Between("bo", "ann").Messages.Select(x => x.Text));
        Assert.Equal(["cy", "bo"], m.Of("ann").Select(c => c.Other("ann")));
        Assert.Equal("ann", Assert.Single(m.Of("bo")).Other("bo"));
        Assert.Empty(m.Between("bo", "cy").Messages);
    }

    [Fact]
    public void Reading_leaves_what_came_in_since()
    {
        var m = Make();
        var first = m.Add("ann", "bo", "One").Message;
        m.Add("ann", "bo", "Two");
        m.See("bo", "ann", first.At);
        Assert.Equal(["Two"], m.Between("ann", "bo").Unread("bo").Select(x => x.Text));
        Assert.Empty(m.Between("ann", "bo").Unread("ann"));
    }

    [Fact]
    public void A_title_sent_again_while_unread_is_one_message_with_the_new_words()
    {
        var m = Make();
        Assert.True(m.Add("bo", "ann", "See it big", Dune, "Dune").News);
        Assert.False(m.Add("bo", "ann", "Tonight!", Dune, "Dune").News);
        var only = Assert.Single(m.Between("ann", "bo").Messages);
        Assert.Equal("Tonight!", only.Text);
        m.See("ann", "bo", only.At);
        Assert.True(m.Add("bo", "ann", "And again", Dune, "Dune").News);
        Assert.Equal(2, m.Between("ann", "bo").Messages.Count);
    }

    [Fact]
    public void The_same_message_tried_again_is_still_one()
    {
        var m = Make();
        var first = m.Add("ann", "bo", "Hi", key: "k1");
        var again = m.Add("ann", "bo", "Hi", key: "k1");
        Assert.Equal((first.Message.Id, true, false), (again.Message.Id, first.News, again.News));
        m.Add("bo", "ann", "Hi", key: "k1");
        m.Add("ann", "bo", "Hi", key: "k2");
        Assert.Equal(3, Make().Between("ann", "bo").Messages.Count);
    }

    [Fact]
    public void Reactions_go_on_and_off_and_stay()
    {
        var m = Make();
        var first = m.Add("ann", "bo", "Hi").Message;
        m.Add("ann", "bo", null, gif: new Gif("https://static.klipy.com/a.webp", 200, 100, "Wow"));
        Assert.True(m.Mark("bo", "ann", first.Id, "tomato", true)!.Value.Changed);
        Assert.False(m.Mark("bo", "ann", first.Id, "tomato", true)!.Value.Changed);
        m.Mark("ann", "bo", first.Id, "tomato", true);
        m.Mark("ann", "bo", first.Id, "boom", true);
        m.Mark("bo", "ann", first.Id, "tomato", false);
        Assert.Null(m.Mark("cy", "ann", first.Id, "boom", true));

        var got = Make().Between("ann", "bo").Messages;
        Assert.Equal([new("ann", "tomato"), new("ann", "boom")], got[0].Marks!);
        Assert.Equal((first.At, "Wow"), (got[0].At, got[1].Gif!.Title));
        Assert.Null(got[1].Marks);
    }

    [Fact]
    public void Only_your_own_messages_can_be_taken_back()
    {
        var m = Make();
        var id = m.Add("ann", "bo", "Oops").Message.Id;
        Assert.False(m.Remove("bo", "ann", id));
        Assert.True(m.Remove("ann", "bo", id));
        Assert.Empty(m.Of("bo"));
    }

    [Fact]
    public void Someone_who_leaves_takes_their_chats_along()
    {
        var m = Make();
        m.Add("ann", "bo", "Hi");
        m.Add("ann", "cy", "Hi");
        m.ForgetAccount("bo");
        Assert.Equal("cy", Assert.Single(Make().Of("ann")).Other("ann"));
    }

    [Fact]
    public void Titles_sent_as_notifications_become_messages_once()
    {
        var file = Path.Combine(_dir, "notices.json");
        File.WriteAllText(file, """
            {"ann":[
              {"id":"n3","kind":"sent","about":"bo|tmdb:movie:2","people":["bo"],"title":"Arrival","note":null,"sent":{"id":"tmdb:movie:2","kind":"movie","year":2016},"at":"2027-01-01T12:00:00Z","seen":false},
              {"id":"n2","kind":"like","about":"clip:1","people":["bo"],"at":"2027-01-01T11:00:00Z","seen":true},
              {"id":"n1","kind":"sent","about":"bo|tmdb:movie:1","people":["bo"],"title":"Dune","note":"See it big","sent":{"id":"tmdb:movie:1","kind":"movie","year":2021},"at":"2027-01-01T10:00:00Z","seen":true}]}
            """);
        var m = Make();
        var n = new Notices(file);
        n.MoveSent((to, x) => m.Import(to, x.People[0], x));
        n.MoveSent((_, _) => Assert.Fail("nothing should be left"));
        Assert.Equal("like", Assert.Single(new Notices(file).Of("ann")).Kind);

        var chat = Make().Between("ann", "bo");
        Assert.Equal(["Dune", "Arrival"], chat.Messages.Select(x => x.Title));
        Assert.Equal(("See it big", Dune), (chat.Messages[0].Text, chat.Messages[0].Sent));
        Assert.Equal("Arrival", Assert.Single(chat.Unread("ann")).Title);
    }

    [Fact]
    public void A_file_that_cant_be_read_is_kept_aside()
    {
        Make().Add("ann", "bo", "Hi");
        var file = Path.Combine(_dir, "messages", "ann_bo.json");
        File.WriteAllText(file, "{");
        var m = Make();
        m.Add("ann", "bo", "Again");
        Assert.True(File.Exists(file + ".broken"));
        Assert.Single(Make().Between("ann", "bo").Messages);
    }
}
