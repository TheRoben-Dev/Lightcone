using Lightcone.Web;
using Xunit;

public class AccountTests
{
    [Fact]
    public void SecretsHashAndVerify()
    {
        var h = AccountStore.HashSecret("correct horse");
        Assert.True(AccountStore.VerifySecret("correct horse", h));
        Assert.False(AccountStore.VerifySecret("Correct horse", h));
        Assert.NotEqual(h, AccountStore.HashSecret("correct horse"));   // salted
    }

    [Fact]
    public void LocksAfterRepeatedFailures()
    {
        var file = Path.Combine(Path.GetTempPath(), $"lc-accounts-{Guid.NewGuid():N}.json");
        try
        {
            var store = new AccountStore(file);
            var a = new Account
            {
                Id = AccountStore.NewId(), Username = "roben", DisplayName = "Roben", Role = Role.Owner,
                PasswordHash = AccountStore.HashSecret("hunter22pass"), JellyfinUserId = "", JellyfinPassword = "",
            };
            store.Add(a);
            for (var i = 0; i < 5; i++)
            {
                Assert.Null(store.Verify("roben", "wrong", out _));
            }
            Assert.Null(store.Verify("roben", "hunter22pass", out var locked));
            Assert.True(locked);
            Assert.NotNull(new AccountStore(file).Verify("ROBEN", "hunter22pass", out _));   // a fresh start forgets the lock
        }
        finally
        {
            File.Delete(file);
        }
    }
}
