using System.Net;
using System.Net.Http.Json;

namespace MonitorApp.Tests.Api;

public class AuthTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public AuthTests(ApiFactory f) => _f = f;

    [Fact]
    public async Task Api_requires_login_with_401_not_redirect()
    {
        var res = await _f.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/api/monitors");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Seeded_admin_can_login_and_see_me()
    {
        var client = await _f.LoggedInClientAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/monitors")).StatusCode);
        var me = await client.GetFromJsonAsync<Dictionary<string, string>>("/api/auth/me");
        Assert.Equal(ApiFactory.AdminEmail, me!["email"]);
    }

    [Fact]
    public async Task Wrong_password_is_401()
    {
        var res = await _f.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = ApiFactory.AdminEmail, password = "mala" });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Logout_ends_session()
    {
        var client = await _f.LoggedInClientAsync();
        await client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Health_is_anonymous()
    {
        var res = await _f.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }
}
