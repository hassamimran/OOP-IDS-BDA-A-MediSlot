using System.Security.Cryptography;
using System.Text;
using MediSlot.Data;
using MediSlot.Models;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Services;

public enum OtpResult { Ok, Wrong, Expired, TooManyAttempts, NotFound }

// E-mail verification for PATIENT sign-up only (logging in later needs just the password). The account does not exist until the 6-digit code is entered.
// Codes live 10 minutes, 5 wrong tries cancel the sign-up, a new code can be requested after 60 seconds (max 3 times).
// The code is never stored, only a salted hash of it.
public class SignupOtpService
{
    public const int CodeMinutes = 10, MaxAttempts = 5, MaxResends = 3, ResendSeconds = 60;
    private readonly AppDbContext _db;
    private readonly IMailSender _mail;
    private readonly ILogger<SignupOtpService> _log;
    public SignupOtpService(AppDbContext db, IMailSender mail, ILogger<SignupOtpService> log) { _db = db; _mail = mail; _log = log; }

    public bool EmailIsReal => _mail.IsReal;

    private static string NewCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
    private static string Hash(string salt, string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(salt + code)));

    private async Task<bool> SendCodeAsync(string email, string name, string code)
    {
        try
        {
            await _mail.SendAsync(email, "Your MediSlot verification code",
                $"Hello {name},\n\nYour MediSlot verification code is {code}.\nIt expires in {CodeMinutes} minutes. If you did not try to create a MediSlot account, ignore this email.\n\n- MediSlot");
            return true;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to send sign-up OTP email to {Email}", email);
            return false;
        }
    }

    // returns the token for the verification page (and the code, only so the demo can show it when no SMTP server is set up)
    public async Task<(string? Token, string Code)> StartAsync(string fullName, string email, string phone, string passwordHash)
    {
        var now = DateTime.Now;
        var old = await _db.PendingSignups.Where(p => p.Email == email || p.ExpiresAt < now.AddHours(-1)).ToListAsync();
        foreach (var o in old) _db.PendingSignups.Remove(o);

        var code = NewCode();
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var p = new PendingSignup
        {
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            FullName = fullName, Email = email, Phone = phone, PasswordHash = passwordHash,
            Salt = salt, CodeHash = Hash(salt, code), ExpiresAt = now.AddMinutes(CodeMinutes), LastSentAt = now
        };
        _db.PendingSignups.Add(p);
        await _db.SaveChangesAsync();

        if (await SendCodeAsync(email, fullName, code)) return (p.Token, code);
        _db.PendingSignups.Remove(p);
        await _db.SaveChangesAsync();
        return (null, "");
    }

    public Task<PendingSignup?> FindAsync(string token) =>
        _db.PendingSignups.FirstOrDefaultAsync(p => p.Token == token && p.ExpiresAt > DateTime.Now);

    public int SecondsUntilResend(PendingSignup p) => Math.Max(0, ResendSeconds - (int)(DateTime.Now - p.LastSentAt).TotalSeconds);

    public async Task<(bool Ok, string Message, string Code)> ResendAsync(string token)
    {
        var p = await FindAsync(token);
        if (p == null) return (false, "This verification has expired. Please sign up again.", "");
        if (p.Resends >= MaxResends) return (false, "You have requested too many codes. Please sign up again.", "");
        var wait = SecondsUntilResend(p);
        if (wait > 0) return (false, $"Please wait {wait} seconds before asking for a new code.", "");

        var code = NewCode();
        p.CodeHash = Hash(p.Salt, code);
        p.ExpiresAt = DateTime.Now.AddMinutes(CodeMinutes);
        p.LastSentAt = DateTime.Now;
        p.Attempts = 0;
        p.Resends++;
        await _db.SaveChangesAsync();
        return await SendCodeAsync(p.Email, p.FullName, code)
            ? (true, "A new code was sent to your email.", code)
            : (false, "We could not send the email. Please try again in a moment.", "");
    }

    public async Task<(OtpResult Result, PendingSignup? Pending)> VerifyAsync(string token, string code)
    {
        var p = await _db.PendingSignups.FirstOrDefaultAsync(x => x.Token == token);
        if (p == null) return (OtpResult.NotFound, null);
        if (p.ExpiresAt < DateTime.Now) return (OtpResult.Expired, null);

        var ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Hash(p.Salt, code)), Encoding.UTF8.GetBytes(p.CodeHash));
        if (ok) return (OtpResult.Ok, p);

        p.Attempts++;
        if (p.Attempts >= MaxAttempts)
        {
            _db.PendingSignups.Remove(p);
            await _db.SaveChangesAsync();
            return (OtpResult.TooManyAttempts, null);
        }
        await _db.SaveChangesAsync();
        return (OtpResult.Wrong, p);
    }

    public async Task RemoveAsync(PendingSignup p) { _db.PendingSignups.Remove(p); await _db.SaveChangesAsync(); }

    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at < 2) return email;
        return email[0] + new string('*', Math.Min(at - 2, 6)) + email[(at - 1)..];
    }
}
