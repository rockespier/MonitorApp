using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Authentication;
using MonitorApp.Core.Monitoring;

namespace MonitorApp.Infrastructure.Checking;

public class HttpSiteChecker(IHttpClientFactory factory) : ISiteChecker
{
    public const string ClientName = "checker";

    public async Task<SiteCheckResult> CheckAsync(string url, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var client = factory.CreateClient(ClientName);
        var sw = Stopwatch.StartNew();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            var code = (int)res.StatusCode;
            var ok = code is >= 200 and < 400;
            return new(ok, code, Elapsed(sw), ok ? null : $"HTTP {code}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new(false, null, Elapsed(sw), $"Timeout ({timeout.TotalSeconds:0} s)");
        }
        catch (Exception ex)
        {
            return new(false, null, Elapsed(sw), Describe(ex));
        }
    }

    private static int Elapsed(Stopwatch sw) => (int)sw.ElapsedMilliseconds;

    private static string Describe(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case AuthenticationException auth:
                    return "Error SSL: " + auth.Message;
                case SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain }:
                    return "DNS: host no encontrado";
                case SocketException { SocketErrorCode: SocketError.ConnectionRefused }:
                    return "Conexión rechazada";
            }
        }
        return ex.Message;
    }
}
