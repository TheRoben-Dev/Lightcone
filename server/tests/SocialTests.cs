using Lightcone.Host.Cinema;
using Lightcone.Web;
using Xunit;

public sealed class SocialTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-social-").FullName;
    private static readonly Account Ann = new() { Id = "ann", Username = "ann", DisplayName = "Ann" };

    public void Dispose() => Directory.Delete(_dir, true);

    private Social Make() => new(_dir);

    private static Review Rev(string who, string item = "m1", int number = 1, bool shared = true, string? text = "Good") =>
        new() { Id = Social.NewId(), AccountId = who, ItemId = item, Kind = "movie", Title = item, Number = number, Stars = 4, Text = text, Shared = shared };

    [Fact]
    public void A_public_page_is_followed_at_once_and_a_private_one_on_a_yes()
    {
        var s = Make();
        Assert.True(s.Follow("bo", "ann", true));
        Assert.True(s.MaySee("cy", "ann"));

        s.Change("ann", p => p with { Private = true });
        Assert.True(s.MaySee("bo", "ann"));      // already followed
        Assert.False(s.MaySee("cy", "ann"));
        Assert.True(s.MaySee("ann", "ann"));
        Assert.False(s.Follow("cy", "ann", true));
        Assert.False(s.Follow("cy", "ann", true));  // asking twice is asking once
        Assert.Equal(["cy"], s.Requests("ann"));
        Assert.Equal(["cy"], s.Asked("cy") is ["ann"] ? ["cy"] : Array.Empty<string>());
        Assert.False(s.MaySee("cy", "ann"));
        Assert.Equal(["bo"], s.Followers("ann"));

        Assert.True(s.Answer("ann", "cy", true));
        Assert.True(s.MaySee("cy", "ann"));
        Assert.False(s.Answer("ann", "cy", false));   // answered already: a late second tap can't undo it
        s.Follow("cy", "ann", false);
        Assert.False(s.MaySee("cy", "ann"));
        s.Follow("cy", "ann", true);
        Assert.True(s.Answer("ann", "cy", false));
        Assert.Null(s.Follows("cy", "ann"));

        // It all holds after a restart.
        Assert.False(Make().MaySee("cy", "ann"));
        Assert.True(Make().MaySee("bo", "ann"));
    }

    [Fact]
    public void Going_public_lets_in_who_was_waiting()
    {
        var s = Make();
        s.Change("ann", p => p with { Private = true });
        s.Follow("bo", "ann", true);
        s.Change("ann", p => p with { Private = false });
        Assert.True(s.Follows("bo", "ann"));
        Assert.Empty(s.Requests("ann"));
    }

    [Fact]
    public void Nobody_follows_themselves()
    {
        var s = Make();
        Assert.Null(s.Follow("ann", "ann", true));
        Assert.Empty(s.Following("ann"));
    }

    [Fact]
    public void A_review_changed_later_keeps_its_place_likes_and_comments()
    {
        var s = Make();
        var r = s.Put(Rev("ann"));
        s.Like(r.Id, "bo", true);
        s.Comment(r.Id, Ann, " hi ");
        var again = s.Put(Rev("ann", text: "Great"));
        Assert.Equal((r.Id, r.Added, "Great", 1, 1), (again.Id, again.Added, again.Text, again.Likes.Count, again.Comments.Count));
        Assert.NotNull(again.Edited);
        Assert.NotEqual(r.Id, s.Put(Rev("ann", number: 2)).Id);   // another evening, another ticket
        Assert.NotEqual(r.Id, s.Put(Rev("bo")).Id);
        Assert.Throws<ClipException>(() => s.Comment(r.Id, Ann, "  "));
    }

    [Fact]
    public void Shared_for_the_first_time_a_review_is_news()
    {
        var s = Make();
        var draft = s.Put(Rev("ann", shared: false) with { Added = DateTime.UtcNow.AddDays(-9) });
        Assert.True(s.Put(Rev("ann")).Added > draft.Added.AddDays(8));
    }

    [Fact]
    public void Stars_and_day_changed_on_the_ticket_reach_the_review()
    {
        var s = Make();
        var r = s.Put(Rev("ann"));
        var day = new DateTime(2026, 12, 24);
        s.Follow("ann", new Ticket("m1", "m1", null, null, day, null, "", 1, Stars: 2));
        Assert.Equal((2, day), (s.Review(r.Id)!.Stars, s.Review(r.Id)!.When));
    }

    [Fact]
    public void A_removed_account_leaves_nothing_but_its_comments()
    {
        var s = Make();
        var theirs = s.Put(Rev("bo"));
        s.Put(Rev("ann"));
        s.Like(theirs.Id, "ann", true);
        s.Comment(theirs.Id, Ann, "hello");
        s.Follow("bo", "ann", true);
        var file = s.SavePicture([0xFF, 0xD8, 0xFF, 0xE0, 0]);
        s.Change("ann", p => p with { Picture = file });
        s.ForgetAccount("ann");
        Assert.Single(s.Reviews);
        Assert.Empty(s.Reviews[0].Likes);
        Assert.Single(s.Reviews[0].Comments);
        Assert.Empty(s.Following("bo"));
        Assert.False(File.Exists(Path.Combine(s.Folder, file)));
    }

    [Fact]
    public void Only_pictures_are_kept_and_an_old_one_goes()
    {
        var s = Make();
        Assert.Throws<ClipException>(() => s.SavePicture("<svg onload=x>"u8.ToArray()));
        var a = s.SavePicture([0x89, 0x50, 0x4E, 0x47, 1]);
        Assert.True(Social.IsPictureName(a));
        Assert.False(Social.IsPictureName("../social.json"));
        s.Change("ann", p => p with { Banner = a });
        s.Change("ann", p => p with { Banner = null });
        Assert.False(File.Exists(Path.Combine(s.Folder, a)));
    }

    [Fact]
    public void A_broken_file_stops_the_server_instead_of_opening_every_private_page()
    {
        File.WriteAllText(Path.Combine(_dir, "social.json"), "{ nope");
        Assert.Throws<InvalidOperationException>(Make);
        Assert.Equal("{ nope", File.ReadAllText(Path.Combine(_dir, "social.json.broken")));
    }
}

public sealed class SignInTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lc-signin-").FullName;
    private string File_ => Path.Combine(_dir, "accounts.json");

    public void Dispose() => Directory.Delete(_dir, true);

    private static Account Make(string name, string? password = null, string? pin = null) => new()
    {
        Id = AccountStore.NewId(), Username = name, DisplayName = char.ToUpper(name[0]) + name[1..] + " B", PasswordHash = password == null ? "" : AccountStore.HashSecret(password), PinHash = pin == null ? "" : AccountStore.HashSecret(pin),
    };

    [Fact]
    public void A_pin_signs_in_until_there_is_a_password_and_never_again()
    {
        var store = new AccountStore(File_);
        var a = store.Add(Make("mia", pin: "4821"));
        Assert.True(a.NeedsPassword);
        Assert.Null(store.SignIn("mia", "0000", out _));
        Assert.Equal(a.Id, store.SignIn("mia", "4821", out _)?.Id);
        Assert.Equal(a.Id, store.SignIn("Mia B", "4821", out _)?.Id);     // the name they used to tap
        Assert.Null(store.Verify("mia", "4821", out _));                   // nowhere but at the door
        var done = store.Update(a.Id, x => x.WithPassword("violet-tractor"))!;
        Assert.False(done.NeedsPassword);
        Assert.Equal("", done.PinHash);
        Assert.Null(store.SignIn("mia", "4821", out _));
        Assert.NotNull(store.SignIn("mia", "violet-tractor", out _));
    }

    [Fact]
    public void No_password_and_no_pin_signs_nobody_in()
    {
        var store = new AccountStore(File_);
        store.Add(Make("kim"));
        Assert.Null(store.SignIn("kim", "", out _));
        Assert.Null(store.SignIn("kim", "not-a-real-password", out _));
    }

    [Fact]
    public void Pins_beside_a_password_are_cleared_at_the_start()
    {
        new AccountStore(File_).Add(Make("roben", "hunter22pass", "1111"));
        Assert.Equal("", new AccountStore(File_).ByName("roben")!.PinHash);
        Assert.DoesNotContain("1111", File.ReadAllText(File_));
    }

    [Fact]
    public void A_password_from_an_admin_has_to_be_changed()
    {
        var a = Make("mia", "old-password").WithPassword(AccountStore.NewPassword(), mustChange: true);
        Assert.True(a.NeedsPassword);
        Assert.False(a.WithPassword("violet-tractor").NeedsPassword);
    }

    [Theory]
    [InlineData("short", false)]
    [InlineData("aaaaaaaaaa", false)]
    [InlineData("Password1", false)]
    [InlineData("mia-andersson", false)]
    [InlineData("violet-tractor", true)]
    public void Easy_passwords_are_refused(string password, bool ok) => Assert.Equal(ok, AccountStore.CheckPassword(password, "mia-andersson") == null);

    [Fact]
    public void A_code_signs_in_its_maker_and_a_device_holds_one_account()
    {
        var p = new Pairing(Path.Combine(_dir, "devices.json"));
        p.Issue("Laptop", "ann", "web", out _);
        var ann = p.NewCode("ann");
        var bo = p.NewCode("bo");       // someone else's code leaves hers working
        Assert.Equal(Pairing.PairResult.Ok, p.TryPair(ann, "TV", out _, out var tv));
        Assert.Equal("ann", tv!.AccountId);
        Assert.Equal(Pairing.PairResult.Wrong, p.TryPair(ann, "TV", out _, out _));
        Assert.Equal(Pairing.PairResult.Ok, p.TryPair(bo, "Phone", out _, out _));

        p.SetAccount(tv.Id, "cy");
        p = new Pairing(Path.Combine(_dir, "devices.json"));
        Assert.Equal("cy", p.Devices.First(d => d.Id == tv.Id).AccountId);
        p.ForgetAccount("ann");
        Assert.Equal("cy", p.Devices.First(d => d.Id == tv.Id).AccountId);
        p.ForgetAccount("cy");
        Assert.Null(p.Devices.First(d => d.Id == tv.Id).AccountId);
    }

    /// <summary>A shared device from before, with its Who's watching list: whoever was on it stays signed in.</summary>
    [Fact]
    public void A_device_with_several_people_from_before_keeps_the_one_signed_in()
    {
        var file = Path.Combine(_dir, "devices.json");
        File.WriteAllText(file, """[{"id":"x","name":"TV","tokenHash":"00","paired":"2026-01-01T00:00:00Z","lastSeen":"2026-01-01T00:00:00Z","accountId":"ann","kind":"web","known":["ann","bo"]}]""");
        var p = new Pairing(file);
        Assert.Equal("ann", p.Devices[0].AccountId);
        p.Rename("x", "Living room");
        Assert.DoesNotContain("known", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("ann", new Pairing(file).Devices[0].AccountId);
    }
}
