using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MonitorApp.Core.Alerts;
using MonitorApp.Core.Monitoring;
using MonitorApp.Infrastructure.Alerts;
using MonitorApp.Infrastructure.Checking;

namespace MonitorApp.Tests.Infrastructure;

public class TelegramNotifierTests
{
    private sealed class CaptureHandler(HttpStatusCode code) : HttpMessageHandler
    {
        public HttpRequestMessage? Request;
        public string? Body;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Request = r;
            Body = await r.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(code) { Content = new StringContent("{}") };
        }
    }

    private static readonly AlertMessage Msg =
        new(StatusTransition.WentDown, "Acme", "Web", "https://acme.com", "HTTP 500", DateTimeOffset.UnixEpoch, null);

    private static TelegramNotifier Create(CaptureHandler h) =>
        new(new HttpClient(h),
            Options.Create(new TelegramOptions { BotToken = "123:ABC", ChatId = "-100999" }),
            Options.Create(new MonitoringOptions { DisplayTimeZone = "UTC" }));

    [Fact]
    public async Task Posts_sendMessage_with_html()
    {
        var h = new CaptureHandler(HttpStatusCode.OK);
        await Create(h).SendAsync(Msg, default);

        Assert.Equal(HttpMethod.Post, h.Request!.Method);
        Assert.Equal("https://api.telegram.org/bot123:ABC/sendMessage", h.Request.RequestUri!.ToString());
        using var json = JsonDocument.Parse(h.Body!);
        Assert.Equal("-100999", json.RootElement.GetProperty("chat_id").GetString());
        Assert.Equal("HTML", json.RootElement.GetProperty("parse_mode").GetString());
        Assert.True(json.RootElement.GetProperty("disable_web_page_preview").GetBoolean());
        Assert.StartsWith("🔴 <b>CAÍDO</b>", json.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Non_success_throws()
    {
        var h = new CaptureHandler(HttpStatusCode.Unauthorized);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Create(h).SendAsync(Msg, default));
    }
}
