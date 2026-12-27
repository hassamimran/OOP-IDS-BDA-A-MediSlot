using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace MediSlot.Services;

public record WhatsAppResult(bool Ok, bool Simulated, string? Info);

public interface IWhatsAppSender
{
    // phone is a local Pakistani number (03001234567); bodyParams fill {{1}}, {{2}}, {{3}} of the approved template
    Task<WhatsAppResult> SendTemplateAsync(string phone, string[] bodyParams);
}

// WhatsApp Business Cloud API (Meta). Needs a Meta business account, a WhatsApp phone number id, an access token
// and ONE approved message template (see README: name "appointment_reminder", 3 body variables).
// Configure appsettings.json -> "WhatsApp": { "PhoneNumberId": "...", "AccessToken": "...", "Template": "appointment_reminder", "Language": "en", "ApiVersion": "v20.0" }
public class WhatsAppCloudSender : IWhatsAppSender
{
    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _cfg;
    public WhatsAppCloudSender(IHttpClientFactory http, IConfiguration cfg) { _http = http; _cfg = cfg; }

    public async Task<WhatsAppResult> SendTemplateAsync(string phone, string[] bodyParams)
    {
        var url = $"https://graph.facebook.com/{_cfg["WhatsApp:ApiVersion"] ?? "v20.0"}/{_cfg["WhatsApp:PhoneNumberId"]}/messages";
        var payload = new
        {
            messaging_product = "whatsapp",
            to = ToInternational(phone),
            type = "template",
            template = new
            {
                name = _cfg["WhatsApp:Template"] ?? "appointment_reminder",
                language = new { code = _cfg["WhatsApp:Language"] ?? "en" },
                components = new[] { new { type = "body", parameters = bodyParams.Select(p => new { type = "text", text = p }).ToArray() } }
            }
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _cfg["WhatsApp:AccessToken"]);
        try
        {
            var res = await _http.CreateClient().SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            return res.IsSuccessStatusCode ? new(true, false, null) : new(false, false, $"{(int)res.StatusCode}: {(text.Length > 300 ? text[..300] : text)}");
        }
        catch (Exception ex) { return new(false, false, ex.Message); }
    }

    // 03001234567 -> 923001234567
    public static string ToInternational(string phone) => phone.StartsWith("0") ? "92" + phone[1..] : phone;
}

// Used while WhatsApp is not configured: nothing is sent, the reminder is only written to the console log.
public class SimulatedWhatsAppSender : IWhatsAppSender
{
    public Task<WhatsAppResult> SendTemplateAsync(string phone, string[] bodyParams) => Task.FromResult(new WhatsAppResult(true, true, null));
}
