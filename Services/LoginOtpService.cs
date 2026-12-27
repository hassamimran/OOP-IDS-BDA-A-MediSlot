using System.Security.Cryptography;
using System.Text;
using MediSlot.Models;
using Microsoft.Extensions.Caching.Memory;

namespace MediSlot.Services;

public class PendingLoginOtp
{
    public string Token { get; init; } = "";
    public int UserId { get; init; }
    public string Email { get; init; } = "";
    public string FullName { get; init; } = "";
    public string? ReturnUrl { get; init; }
    public string Salt { get; init; } = "";
    public string CodeHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime LastSentAt { get; set; }
    public int Attempts { get; set; }
    public int Resends { get; set; }
}

// E-mail 2FA verification for login (after email + password succeed).
// Codes live 10 minutes, 5 wrong tries cancel the login attempt, a new code can be requested after 60 seconds (max 3 times).
// Only a salted SHA-256 hash of the 6-digit code is kept in memory cache (never the plaintext code).
public class LoginOtpService
{
    public const int CodeMinutes = 10, MaxAttempts = 5, MaxResends = 3, ResendSeconds = 60;
    private const string Prefix = "login-otp:";
    private const string UserKeyPrefix = "login-otp-user:";
    private static readonly object Gate = new();

    private readonly IMemoryCache _cache;
    private readonly IMailSender _mail;
    private readonly ILogger<LoginOtpService> _log;

    public LoginOtpService(IMemoryCache cache, IMailSender mail, ILogger<LoginOtpService> log)
    {
        _cache = cache;
        _mail = mail;
        _log = log;
    }

    public bool EmailIsReal => _mail.IsReal;

    private static string NewCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
    private static string Hash(string salt, string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(salt + code)));

    private async Task<bool> SendCodeAsync(string email, string name, string code)
    {
        try
        {
            await _mail.SendAsync(email, "Your MediSlot login verification code",
                $"Hello {name},\n\nYour MediSlot login verification code is {code}.\nIt expires in {CodeMinutes} minutes. If you did not try to log in, please change your password right away.\n\n- MediSlot");
            return true;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to send login OTP email to {Email}", email);
            return false;
        }
    }

    // Returns the token for the verification page (and the code, only so dev/demo mode can show it when no SMTP server is configured).
    public async Task<(string? Token, string Code)> StartAsync(User user, string? returnUrl)
    {
        var now = DateTime.UtcNow;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var code = NewCode();
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var pending = new PendingLoginOtp
        {
            Token = token,
            UserId = user.Id,
            Email = user.Email,
            FullName = user.FullName,
            ReturnUrl = returnUrl,
            Salt = salt,
            CodeHash = Hash(salt, code),
            ExpiresAt = now.AddMinutes(CodeMinutes),
            LastSentAt = now
        };

        var userKey = UserKeyPrefix + user.Id;
        lock (Gate)
        {
            // Invalidate any earlier pending login challenge for the same user
            if (_cache.TryGetValue(userKey, out string? oldToken) && !string.IsNullOrEmpty(oldToken))
                _cache.Remove(Prefix + oldToken);

            var ttl = TimeSpan.FromMinutes(CodeMinutes);
            _cache.Set(Prefix + token, pending, ttl);
            _cache.Set(userKey, token, ttl);
        }

        if (await SendCodeAsync(user.Email, user.FullName, code)) return (token, code);

        Remove(token);
        return (null, "");
    }

    public PendingLoginOtp? Find(string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        lock (Gate)
        {
            if (!_cache.TryGetValue(Prefix + token, out PendingLoginOtp? p) || p == null) return null;
            if (p.ExpiresAt <= DateTime.UtcNow)
            {
                RemoveUnlocked(token, p.UserId);
                return null;
            }
            return p;
        }
    }

    public int SecondsUntilResend(PendingLoginOtp p) => Math.Max(0, ResendSeconds - (int)(DateTime.UtcNow - p.LastSentAt).TotalSeconds);

    public async Task<(bool Ok, string Message, string Code)> ResendAsync(string token)
    {
        string email, name, code;
        int userId;
        string prevHash;
        DateTime prevExpires, prevLastSent;
        int prevAttempts, prevResends;

        lock (Gate)
        {
            if (!_cache.TryGetValue(Prefix + token, out PendingLoginOtp? p) || p == null || p.ExpiresAt <= DateTime.UtcNow)
                return (false, "This verification has expired. Please log in again.", "");
            if (p.Resends >= MaxResends)
                return (false, "You have requested too many codes. Please log in again.", "");
            var wait = SecondsUntilResend(p);
            if (wait > 0)
                return (false, $"Please wait {wait} seconds before asking for a new code.", "");

            prevHash = p.CodeHash;
            prevExpires = p.ExpiresAt;
            prevLastSent = p.LastSentAt;
            prevAttempts = p.Attempts;
            prevResends = p.Resends;

            code = NewCode();
            p.CodeHash = Hash(p.Salt, code);
            p.ExpiresAt = DateTime.UtcNow.AddMinutes(CodeMinutes);
            p.LastSentAt = DateTime.UtcNow;
            p.Attempts = 0;
            p.Resends++;
            email = p.Email;
            name = p.FullName;
            userId = p.UserId;

            var ttl = TimeSpan.FromMinutes(CodeMinutes);
            _cache.Set(Prefix + token, p, ttl);
            _cache.Set(UserKeyPrefix + userId, token, ttl);
        }

        if (await SendCodeAsync(email, name, code))
            return (true, "A new login code was sent to your email.", code);

        // Revert if sending failed so the user can retry without losing a resend count
        lock (Gate)
        {
            if (_cache.TryGetValue(Prefix + token, out PendingLoginOtp? p) && p != null)
            {
                p.CodeHash = prevHash;
                p.ExpiresAt = prevExpires;
                p.LastSentAt = prevLastSent;
                p.Attempts = prevAttempts;
                p.Resends = prevResends;
                var remaining = prevExpires - DateTime.UtcNow;
                if (remaining > TimeSpan.Zero)
                {
                    _cache.Set(Prefix + token, p, remaining);
                    _cache.Set(UserKeyPrefix + userId, token, remaining);
                }
            }
        }
        return (false, "We could not send the email. Please try again in a moment.", "");
    }

    public (OtpResult Result, PendingLoginOtp? Pending) Verify(string token, string code)
    {
        if (string.IsNullOrWhiteSpace(token)) return (OtpResult.NotFound, null);
        lock (Gate)
        {
            if (!_cache.TryGetValue(Prefix + token, out PendingLoginOtp? p) || p == null)
                return (OtpResult.NotFound, null);
            if (p.ExpiresAt <= DateTime.UtcNow)
            {
                RemoveUnlocked(token, p.UserId);
                return (OtpResult.Expired, null);
            }

            var ok = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Hash(p.Salt, code)),
                Encoding.UTF8.GetBytes(p.CodeHash));
            if (ok) return (OtpResult.Ok, p);

            p.Attempts++;
            if (p.Attempts >= MaxAttempts)
            {
                RemoveUnlocked(token, p.UserId);
                return (OtpResult.TooManyAttempts, null);
            }

            var remaining = p.ExpiresAt - DateTime.UtcNow;
            if (remaining > TimeSpan.Zero) _cache.Set(Prefix + token, p, remaining);
            return (OtpResult.Wrong, p);
        }
    }

    public void Remove(string token)
    {
        lock (Gate)
        {
            if (_cache.TryGetValue(Prefix + token, out PendingLoginOtp? p) && p != null)
                RemoveUnlocked(token, p.UserId);
            else
                _cache.Remove(Prefix + token);
        }
    }

    private void RemoveUnlocked(string token, int userId)
    {
        _cache.Remove(Prefix + token);
        var userKey = UserKeyPrefix + userId;
        if (_cache.TryGetValue(userKey, out string? current) && current == token)
            _cache.Remove(userKey);
    }

    public static string MaskEmail(string email) => SignupOtpService.MaskEmail(email);
}
