using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MonitorApp.Tests.Api;

public class ClientEndpointsTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public ClientEndpointsTests(ApiFactory f) => _f = f;

    private static async Task<Guid> IdOf(HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

    [Fact]
    public async Task Create_list_update_delete()
    {
        var c = await _f.LoggedInClientAsync();
        var name = "Cliente " + Guid.NewGuid().ToString("N")[..6];
        var created = await c.PostAsJsonAsync("/api/clients", new { name, contact = "a@b.c" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = await IdOf(created);

        var list = await c.GetFromJsonAsync<JsonElement>("/api/clients");
        Assert.Contains(list.EnumerateArray(), x => x.GetProperty("id").GetGuid() == id && x.GetProperty("monitorCount").GetInt32() == 0);

        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/api/clients/{id}", new { name = name + "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/clients/{id}")).StatusCode);
    }

    [Fact]
    public async Task Duplicate_name_is_409()
    {
        var c = await _f.LoggedInClientAsync();
        var name = "Dup " + Guid.NewGuid().ToString("N")[..6];
        await c.PostAsJsonAsync("/api/clients", new { name });
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/api/clients", new { name })).StatusCode);
    }

    [Fact]
    public async Task Empty_name_is_400()
    {
        var c = await _f.LoggedInClientAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/clients", new { name = " " })).StatusCode);
    }

    [Fact]
    public async Task Deleting_client_with_monitors_is_409()
    {
        var c = await _f.LoggedInClientAsync();
        var id = await IdOf(await c.PostAsJsonAsync("/api/clients", new { name = "ConMon " + Guid.NewGuid().ToString("N")[..6] }));
        (await c.PostAsJsonAsync("/api/monitors", new { clientId = id, name = "Web", url = "https://a.test", intervalMinutes = 5, timeoutSeconds = 30 }))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await c.DeleteAsync($"/api/clients/{id}")).StatusCode);
    }
}
