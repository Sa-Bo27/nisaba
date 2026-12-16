using ChangeIntelligence.Agent.Web;

namespace ChangeIntelligence.Agent.Tests;

public class UiSessionsTests
{
    private const string Token = "jeton-maitre-de-test-assez-long-pour-etre-valide";

    private static readonly DateTimeOffset Start = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void SessionId_IsRandom_AndNeverTheToken()
    {
        var sessions = new UiSessions(Token, new ManualTime(Start));

        var first = sessions.OpenWithToken(Token);
        var second = sessions.OpenWithToken(Token);

        Assert.NotNull(first);
        Assert.NotEqual(Token, first);
        Assert.NotEqual(first, second);
        Assert.True(sessions.IsValid(first));
        Assert.False(sessions.IsValid(Token));
    }

    [Fact]
    public void WrongToken_OpensNothing()
    {
        Assert.Null(new UiSessions(Token, TimeProvider.System).OpenWithToken("mauvais-jeton-mauvais-jeton-mauvais"));
    }

    [Fact]
    public void LaunchCode_OpensOneSession_ThenIsWorthless()
    {
        var time = new ManualTime(Start);
        var sessions = new UiSessions(Token, time);
        var code = UiAccess.CreateLaunchCode(Token, Start);

        Assert.DoesNotContain(Token, code);
        Assert.NotNull(sessions.OpenWithLaunchCode(code));
        Assert.Null(sessions.OpenWithLaunchCode(code));
    }

    [Fact]
    public void LaunchCode_ExpiresAfterTwoMinutes()
    {
        var time = new ManualTime(Start);
        var sessions = new UiSessions(Token, time);
        var code = UiAccess.CreateLaunchCode(Token, Start);

        time.Now = Start + UiSessions.LaunchCodeLifetime + TimeSpan.FromSeconds(1);

        Assert.Null(sessions.OpenWithLaunchCode(code));
    }

    [Fact]
    public void LaunchCode_FromTheFuture_IsRejected()
    {
        var sessions = new UiSessions(Token, new ManualTime(Start));

        Assert.Null(sessions.OpenWithLaunchCode(UiAccess.CreateLaunchCode(Token, Start.AddMinutes(10))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("pas-un-code")]
    [InlineData("a.b.c")]
    public void MalformedLaunchCode_IsRejected(string? code)
    {
        Assert.Null(new UiSessions(Token, new ManualTime(Start)).OpenWithLaunchCode(code));
    }

    [Fact]
    public void LaunchCode_SignedWithAnotherToken_OrTampered_IsRejected()
    {
        var sessions = new UiSessions(Token, new ManualTime(Start));
        var foreign = UiAccess.CreateLaunchCode("un-autre-jeton-qui-n-est-pas-celui-de-l-agent", Start);
        var genuine = UiAccess.CreateLaunchCode(Token, Start).Split('.');
        // Date repoussée pour prolonger le code : la signature ne correspond plus.
        var tampered = $"{genuine[0]}.{long.Parse(genuine[1]) + 60}.{genuine[2]}";

        Assert.Null(sessions.OpenWithLaunchCode(foreign));
        Assert.Null(sessions.OpenWithLaunchCode(tampered));
    }

    [Fact]
    public void Session_ExpiresWhenIdle_ButActivityKeepsItOpen()
    {
        var time = new ManualTime(Start);
        var sessions = new UiSessions(Token, time);
        var active = sessions.OpenWithToken(Token);
        var idle = sessions.OpenWithToken(Token);

        for (var hour = 1; hour <= 9; hour++)
        {
            time.Now = Start.AddHours(hour);
            Assert.True(sessions.IsValid(active));
        }

        Assert.False(sessions.IsValid(idle));
    }

    [Fact]
    public void Session_ExpiresAfterMaxLifetime_EvenWhenActive()
    {
        var time = new ManualTime(Start);
        var sessions = new UiSessions(Token, time);
        var session = sessions.OpenWithToken(Token);

        for (var hour = 1; hour <= 24; hour++)
        {
            time.Now = Start.AddHours(hour);
            sessions.IsValid(session);
        }

        time.Now = Start + UiSessions.MaxLifetime + TimeSpan.FromMinutes(1);

        Assert.False(sessions.IsValid(session));
    }

    [Fact]
    public void RevokedSession_IsWorthless()
    {
        var sessions = new UiSessions(Token, new ManualTime(Start));
        var session = sessions.OpenWithToken(Token);

        sessions.Revoke(session);

        Assert.False(sessions.IsValid(session));
    }

    [Fact]
    public void SessionCount_IsBounded_OldestClosedFirst()
    {
        var time = new ManualTime(Start);
        var sessions = new UiSessions(Token, time);
        var oldest = sessions.OpenWithToken(Token);

        for (var i = 0; i < 100; i++)
        {
            time.Now = Start.AddSeconds(i + 1);
            sessions.OpenWithToken(Token);
        }

        Assert.False(sessions.IsValid(oldest));
    }
}
