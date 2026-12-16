using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using ChangeIntelligence.Agent.Configuration;
using ChangeIntelligence.Agent.Hosting;
using ChangeIntelligence.Agent.Platform;
using ChangeIntelligence.Agent.Web;
using ChangeIntelligence.Application.Monitoring;
using ChangeIntelligence.Domain.Monitoring;
using ChangeIntelligence.Domain.Repositories;
using ChangeIntelligence.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ChangeIntelligence.Agent.Tests;

public sealed class LocalWebApiTests : IAsyncLifetime
{
    private readonly AgentPaths _paths = new(Path.Combine(Path.GetTempPath(), "ci-tests", "web-" + Guid.NewGuid().ToString("N")));
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _token = null!;

    public async Task InitializeAsync()
    {
        _paths.EnsureDirectories();
        var store = await SqliteChangeStore.OpenAsync(_paths.DatabaseFile);
        _app = AgentApplication.Build([], _paths, new AgentOptions(), store, includeWorker: false,
            configure: builder => builder.WebHost.UseTestServer());
        await _app.StartAsync();
        _client = _app.GetTestClient();
        _token = File.ReadAllText(_paths.UiTokenFile);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_paths.Root, recursive: true);
    }

    private async Task<string> OpenSessionCookieAsync()
    {
        var response = await _client.PostAsJsonAsync("/api/session", new { token = _token });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        return cookie.Split(';')[0];
    }

    private Task<HttpResponseMessage> GetWithCookieAsync(string path, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", cookie);
        return _client.SendAsync(request);
    }

    [Fact]
    public async Task Status_WithoutCredentials_IsUnauthorized()
    {
        var response = await _client.GetAsync("/api/status");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Session_WithWrongToken_IsRejected_WithoutCookie()
    {
        var response = await _client.PostAsJsonAsync("/api/session", new { token = "mauvais-jeton-mauvais-jeton-mauvais" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Session_WithToken_SetsHttpOnlyStrictCookie_ThatGrantsAccess()
    {
        var response = await _client.PostAsJsonAsync("/api/session", new { token = _token });
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));

        Assert.StartsWith(LocalWebApi.SessionCookie + "=", setCookie);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);

        var status = await GetWithCookieAsync("/api/status", setCookie.Split(';')[0]);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
    }

    [Fact]
    public async Task SessionCookie_NeverContainsTheToken()
    {
        var cookie = await OpenSessionCookieAsync();

        Assert.DoesNotContain(_token, cookie);
        // Le jeton présenté comme cookie n'ouvre rien : seul un identifiant de session est accepté.
        var forged = await GetWithCookieAsync("/api/status", $"{LocalWebApi.SessionCookie}={_token}");
        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
    }

    [Fact]
    public async Task LaunchCode_OpensASession_OnlyOnce()
    {
        var code = UiAccess.CreateLaunchCode(_token, DateTimeOffset.UtcNow);

        var first = await _client.PostAsJsonAsync("/api/session", new { code });
        var replay = await _client.PostAsJsonAsync("/api/session", new { code });

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.False(replay.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Logout_RevokesTheSession_EvenIfTheCookieWasCopied()
    {
        var cookie = await OpenSessionCookieAsync();
        var logout = new HttpRequestMessage(HttpMethod.Delete, "/api/session");
        logout.Headers.Add("Cookie", cookie);

        await _client.SendAsync(logout);

        Assert.Equal(HttpStatusCode.Unauthorized, (await GetWithCookieAsync("/api/status", cookie)).StatusCode);
    }

    [Fact]
    public async Task NewSession_ReplacesThePreviousOneOfTheSameBrowser()
    {
        var previous = await OpenSessionCookieAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/session") { Content = JsonContent.Create(new { token = _token }) };
        request.Headers.Add("Cookie", previous);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(request)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetWithCookieAsync("/api/status", previous)).StatusCode);
    }

    [Fact]
    public async Task BearerToken_GrantsAccess()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/status");
        request.Headers.Authorization = new("Bearer", _token);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Status_ReportsAgentStateAndDatabase()
    {
        var state = _app.Services.GetRequiredService<AgentState>();
        state.RecordDiscovery([new RepositoryIdentity("/repos/a", "a"), new RepositoryIdentity("/repos/b", "b")]);
        state.RecordRun(new AgentRun(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, AgentRunStatus.Succeeded, 2, 0, 3));

        var response = await GetWithCookieAsync("/api/status", await OpenSessionCookieAsync());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;

        Assert.Equal(2, root.GetProperty("repositoryCount").GetInt32());
        Assert.Equal(20, root.GetProperty("scanIntervalSeconds").GetInt32());
        Assert.Equal("Succeeded", root.GetProperty("lastRun").GetProperty("status").GetString());
        Assert.Equal(SqliteChangeStore.LatestSchemaVersion, root.GetProperty("database").GetProperty("schemaVersion").GetInt32());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("version").GetString()));
    }

    [Fact]
    public async Task ForeignHostHeader_IsRejected_AgainstDnsRebinding()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/status");
        request.Headers.Host = "evil.example";
        request.Headers.Authorization = new("Bearer", _token);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.MisdirectedRequest, response.StatusCode);
    }

    [Fact]
    public async Task Session_FromForeignOrigin_IsRejected()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/session") { Content = JsonContent.Create(new { token = _token }) };
        request.Headers.Add("Origin", "http://evil.example");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ApiResponses_CarryStrictSecurityHeaders()
    {
        var response = await _client.GetAsync("/api/status");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        var csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Contains("script-src 'self'", csp);
        // Indispensable à <base href="/"> : sinon une adresse profonde (/repositories/2) affiche une page vide.
        Assert.Contains("base-uri 'self'", csp);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task UnknownApiRoute_IsNotFound()
    {
        var response = await _client.GetAsync("/api/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Logout_ClearsCookie()
    {
        var response = await _client.DeleteAsync("/api/session");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains("expires=Thu, 01 Jan 1970", Assert.Single(response.Headers.GetValues("Set-Cookie")), StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class UiAccessTests : IDisposable
{
    private readonly string _directory = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ci-tests", "ui-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        SqliteChangeStore.ReleaseAllConnections();
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void Token_IsLongRandomAndStable()
    {
        var file = Path.Combine(_directory, "ui-token");

        var first = UiAccess.LoadOrCreateToken(file);
        var second = UiAccess.LoadOrCreateToken(file);

        Assert.Equal(first, second);
        Assert.True(first.Length >= 40);
        Assert.DoesNotContain('+', first);
        Assert.DoesNotContain('/', first);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        }
    }

    [Fact]
    public void TokenProvidedByParentProcess_IsUsed_WithoutTouchingTheTokenFile()
    {
        var file = Path.Combine(_directory, "ui-token");
        var provided = new string('k', 43);
        Environment.SetEnvironmentVariable(UiAccess.TokenVariable, provided);
        try
        {
            Assert.Equal(provided, UiAccess.LoadOrCreateToken(file));
            Assert.False(File.Exists(file));
        }
        finally
        {
            Environment.SetEnvironmentVariable(UiAccess.TokenVariable, null);
        }
    }

    [Theory]
    [InlineData("chrome", true)]
    [InlineData("Edge", true)]
    [InlineData("firefox", true)]
    [InlineData("default", true)]
    [InlineData("", true)]
    [InlineData("netscape", false)]
    public void BrowserNames_AreValidated(string name, bool known)
    {
        Assert.Equal(known, BrowserLauncher.IsKnown(name));
    }

    [Fact]
    public void ChoosePort_FallsBackToSystemPort_WhenPreferredIsTaken()
    {
        var occupant = new TcpListener(IPAddress.Loopback, 0);
        occupant.Start();
        try
        {
            var taken = ((IPEndPoint)occupant.LocalEndpoint).Port;

            Assert.Equal(0, UiAccess.ChoosePort(taken));
        }
        finally
        {
            occupant.Stop();
        }
    }

    [Fact]
    public void EndpointFile_RoundTrips_AndLaunchUrlKeepsCodeInFragment()
    {
        var file = Path.Combine(_directory, "ui.json");
        var endpoint = new UiEndpoint("http://127.0.0.1:47820", 47820, 1234, DateTimeOffset.UnixEpoch);

        UiAccess.WriteEndpoint(file, endpoint);

        Assert.Equal(endpoint, UiAccess.ReadEndpoint(file));
        Assert.Equal("http://127.0.0.1:47820/#code=abc", UiAccess.LaunchUrl(endpoint, "abc"));
    }

    [Fact]
    public async Task UiDisabled_StartsWithoutTokenOrListener()
    {
        var paths = new AgentPaths(_directory);
        paths.EnsureDirectories();
        var store = await SqliteChangeStore.OpenAsync(paths.DatabaseFile);
        await using var app = AgentApplication.Build([], paths, new AgentOptions { UiEnabled = false }, store, includeWorker: false);

        await app.StartAsync();
        await app.StopAsync();

        Assert.False(File.Exists(paths.UiTokenFile));
        Assert.False(File.Exists(paths.UiEndpointFile));
    }
}
