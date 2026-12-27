using System.Net;
using System.Net.Mail;

namespace MediSlot.Services;

public interface IMailSender
{
    bool IsReal { get; }   // false = nothing is really e-mailed (development fallback)
    Task SendAsync(string toEmail, string subject, string body);
}

// Real e-mail through any SMTP server (Gmail app password, SendGrid, Brevo, your hosting mail ...).
// Configure appsettings.json -> "Email": { "Host": "...", "Port": 587, "User": "...", "Password": "...", "From": "...", "EnableSsl": true }
public class SmtpMailSender : IMailSender
{
    private readonly IConfiguration _cfg;
    private readonly ILogger<SmtpMailSender> _log;
    public SmtpMailSender(IConfiguration cfg, ILogger<SmtpMailSender> log) { _cfg = cfg; _log = log; }
    public bool IsReal => true;

    public async Task SendAsync(string toEmail, string subject, string body)
    {
        var host = _cfg["Email:Host"]?.Trim();
        var user = _cfg["Email:User"]?.Trim();
        var password = _cfg["Email:Password"];
        var from = string.IsNullOrWhiteSpace(_cfg["Email:From"]) ? user : _cfg["Email:From"]!.Trim();
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from))
            throw new InvalidOperationException("SMTP is not fully configured. Set Email:Host, Email:User, Email:Password, and Email:From.");

        using var client = new SmtpClient(host, _cfg.GetValue("Email:Port", 587))
        {
            DeliveryMethod = SmtpDeliveryMethod.Network,
            EnableSsl = _cfg.GetValue("Email:EnableSsl", true),
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(user, password),
            Timeout = 15000
        };
        using var msg = new MailMessage(new MailAddress(from, "MediSlot"), new MailAddress(toEmail)) { Subject = subject, Body = body };
        try
        {
            await client.SendMailAsync(msg);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "SMTP send failed to {To} via {Host}:{Port}", toEmail, host, _cfg.GetValue("Email:Port", 587));
            throw;
        }
    }
}

// Used while no SMTP server is configured: writes the e-mail to the console instead of sending it.
public class ConsoleMailSender : IMailSender
{
    private readonly ILogger<ConsoleMailSender> _log;
    public ConsoleMailSender(ILogger<ConsoleMailSender> log) => _log = log;
    public bool IsReal => false;

    public Task SendAsync(string toEmail, string subject, string body)
    {
        _log.LogWarning("EMAIL (not sent, SMTP not configured) to {To} | {Subject} | {Body}", toEmail, subject, body);
        return Task.CompletedTask;
    }
}
