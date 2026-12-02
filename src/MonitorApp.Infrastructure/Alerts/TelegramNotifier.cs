using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using MonitorApp.Core.Alerts;
using MonitorApp.Infrastructure.Checking;

namespace MonitorApp.Infrastructure.Alerts;

public class TelegramOptions
{
    public const string Section = "Telegram";
    public string BotToken { get; set; } = "";
    public string ChatId { get; set; } = "";
}

public class TelegramNotifier(HttpClient http, IOptions<TelegramOptions> options, IOptions<MonitoringOptions> monitoring) : INotifier
{
    public async Task SendAsync(AlertMessage message, CancellationToken ct)
    {
        var o = options.Value;
        var body = new SendMessage(o.ChatId, AlertFormatter.Format(message, monitoring.Value.GetDisplayTimeZone()), "HTML", true);
        using var res = await http.PostAsJsonAsync($"https://api.telegram.org/bot{o.BotToken}/sendMessage", body, ct);
        if (!res.IsSuccessStatusCode)
        {
            var detail = await res.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Telegram respondió {(int)res.StatusCode}: {detail}");
        }
    }

    private record SendMessage(
        [property: JsonPropertyName("chat_id")] string ChatId,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("parse_mode")] string ParseMode,
        [property: JsonPropertyName("disable_web_page_preview")] bool DisableWebPagePreview);
}
