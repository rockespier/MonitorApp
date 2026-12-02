using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using MonitorApp.Infrastructure.Checking;

namespace MonitorApp.Tests.Infrastructure;

public class HttpSiteCheckerTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => fn(r, ct);
    }

    private sealed class FakeFactory(HttpMessageHandler h) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(h, disposeHandler: false);
    }

    private static HttpSiteChecker Checker(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) =>
        new(new FakeFactory(new FakeHandler(fn)));

    private static Task<HttpResponseMessage> Status(HttpStatusCode c) => Task.FromResult(new HttpResponseMessage(c));

    private static Task<HttpResponseMessage> Throw(Exception e) => Task.FromException<HttpResponseMessage>(e);

    private static readonly TimeSpan T30 = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Ok_200_is_success()
    {
        var r = await Checker((_, _) => Status(HttpStatusCode.OK)).CheckAsync("https://a.test", T30, default);
        Assert.True(r.Success);
        Assert.Equal(200, r.StatusCode);
        Assert.Null(r.Error);
    }

    [Fact]
    public async Task Redirect_status_is_success()
    {
        var r = await Checker((_, _) => Status(HttpStatusCode.Found)).CheckAsync("https://a.test", T30, default);
        Assert.True(r.Success);
    }

    [Fact]
    public async Task Server_error_is_failure_with_code()
    {
        var r = await Checker((_, _) => Status(HttpStatusCode.InternalServerError)).CheckAsync("https://a.test", T30, default);
        Assert.False(r.Success);
        Assert.Equal(500, r.StatusCode);
        Assert.Equal("HTTP 500", r.Error);
    }

    [Fact]
    public async Task Slow_response_is_timeout()
    {
        var r = await Checker(async (_, ct) => { await Task.Delay(5000, ct); return new HttpResponseMessage(HttpStatusCode.OK); })
            .CheckAsync("https://a.test", TimeSpan.FromSeconds(1), default);
        Assert.False(r.Success);
        Assert.Equal("Timeout (1 s)", r.Error);
    }

    [Fact]
    public async Task Dns_failure_is_readable()
    {
        var r = await Checker((_, _) => Throw(new HttpRequestException("x", new SocketException((int)SocketError.HostNotFound))))
            .CheckAsync("https://nope.test", T30, default);
        Assert.False(r.Success);
        Assert.Equal("DNS: host no encontrado", r.Error);
    }

    [Fact]
    public async Task Connection_refused_is_readable()
    {
        var r = await Checker((_, _) => Throw(new HttpRequestException("x", new SocketException((int)SocketError.ConnectionRefused))))
            .CheckAsync("https://a.test", T30, default);
        Assert.Equal("Conexión rechazada", r.Error);
    }

    [Fact]
    public async Task Ssl_error_is_readable()
    {
        var r = await Checker((_, _) => Throw(new HttpRequestException("x", new AuthenticationException("certificado vencido"))))
            .CheckAsync("https://a.test", T30, default);
        Assert.False(r.Success);
        Assert.StartsWith("Error SSL: ", r.Error);
        Assert.Contains("certificado vencido", r.Error);
    }

    [Fact]
    public async Task Other_exception_never_throws()
    {
        var r = await Checker((_, _) => Throw(new InvalidOperationException("raro")))
            .CheckAsync("https://a.test", T30, default);
        Assert.False(r.Success);
        Assert.Equal("raro", r.Error);
    }

    [Fact]
    public async Task External_cancellation_propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Checker(async (_, ct) => { await Task.Delay(5000, ct); return new HttpResponseMessage(); }).CheckAsync("https://a.test", T30, cts.Token));
    }
}
