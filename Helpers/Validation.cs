using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace MediSlot.Helpers;

// One place for all input rules, so registration, login, booking and payment stay consistent.
// Note: [0-9] is used instead of \d so non-English digits (e.g. Arabic-Indic) are rejected.
public static class Rules
{
    // Pakistani mobile: exactly 11 digits, digits only, starts with 03 (e.g. 03001234567)
    public const string PhonePattern = @"^03[0-9]{9}\z";
    public const string PhoneMessage = "Mobile number must be exactly 11 digits (numbers only, no spaces or dashes), e.g. 03001234567.";

    // name@domain.tld : no spaces, no double dots, domain must have a real extension
    public const string EmailPattern = @"^[A-Za-z0-9]+([._%+\-][A-Za-z0-9]+)*@([A-Za-z0-9]+(-[A-Za-z0-9]+)*\.)+[A-Za-z]{2,}\z";
    public const string EmailMessage = "Enter a valid email address, e.g. name@example.com.";

    // letters (any language), spaces, dot, apostrophe, hyphen. 2 to 60 characters.
    public const string NamePattern = @"^\p{L}[\p{L} .'\-]{1,59}\z";
    public const string NameMessage = "Name can only contain letters, spaces, . ' and - (2 to 60 characters).";

    // job title / qualifications / expertise: letters, numbers, spaces and , . ( ) & ' / -
    public const string TextPattern = @"^[\p{L}0-9][\p{L}0-9 ,.()&'/\-]{1,199}\z";
    public const string TextMessage = "Only letters, numbers, spaces and , . ( ) & ' / - are allowed.";

    // PMDC registration number as printed on the certificate / shown on pmdc.pk, e.g. 12345-P or 6320-N
    public const string PmdcPattern = @"^[0-9]{3,6}-[A-Za-z]\z";
    public const string PmdcMessage = "PMDC number must look like 12345-P (3 to 6 digits, a dash and one letter).";

    // CNIC: 13 digits, no dashes. First digit is the province / region code (1 to 7).
    public const string CnicPattern = @"^[1-7][0-9]{12}\z";
    public const string CnicMessage = "CNIC must be exactly 13 digits (numbers only, no dashes), e.g. 3520212345671.";

    // city: letters, spaces and hyphen
    public const string CityPattern = @"^\p{L}[\p{L} \-]{1,39}\z";
    public const string CityMessage = "City can only contain letters, spaces and - (2 to 40 characters).";

    public const string HospitalPattern = @"^[\p{L}0-9][\p{L}0-9 ,.()&'/\-]{2,79}\z";
    public const string HospitalMessage = "Hospital / clinic name: 3 to 80 characters, letters, numbers and , . ( ) & ' / - only.";

    public const string AddressPattern = @"^[\p{L}0-9][\p{L}0-9 ,.()&'/#\-]{5,119}\z";
    public const string AddressMessage = "Address: 6 to 120 characters, letters, numbers and , . ( ) & ' / # - only.";

    // free text such as "About": no angle brackets (stops HTML / script injection), 20 to 500 characters
    public const string AboutPattern = @"^[^<>]{20,500}\z";
    public const string AboutMessage = "About must be 20 to 500 characters and cannot contain < or >.";

    // payment transaction id (TID) shown in JazzCash / Easypaisa / banking apps
    public const string TidPattern = @"^[A-Za-z0-9]{6,20}\z";
    public const string TidMessage = "Transaction ID must be 6 to 20 letters or numbers (no spaces).";

    // Pakistani IBAN: PK + 2 check digits + 4 letters/digits bank code + 16 digits = 24 characters
    public const string IbanPattern = @"^PK[0-9]{2}[A-Z0-9]{4}[0-9]{16}\z";
    public const string IbanMessage = "Enter a valid 24-character IBAN, e.g. PK56MEZN0001234567890123.";

    public const string BankAccountPattern = @"^[A-Za-z0-9]{8,24}\z";
    public const string BankAccountMessage = "Account number must be 8 to 24 letters or numbers (no spaces or dashes).";

    public const int NotesMax = 300;

    public static readonly string[] PayMethods = { "JazzCash", "Easypaisa", "Bank" };            // doctor payout methods
    public static readonly string[] PatientPayMethods = { "JazzCash", "Easypaisa", "Card" };    // how a patient can pay

    // last 6 digits of the CNIC registered against the JazzCash / Easypaisa account
    public const string CnicLast6Pattern = @"^[0-9]{6}\z";
    public const string CnicLast6Message = "Enter the last 6 digits of the CNIC registered on this account (numbers only).";
    public static bool IsValidCnicLast6(string? v) => v != null && System.Text.RegularExpressions.Regex.IsMatch(v, CnicLast6Pattern);

    // card number: 13-19 digits that pass the Luhn check (catches typing mistakes)
    public static bool IsValidCardNumber(string? v)
    {
        if (v == null || v.Length < 13 || v.Length > 19 || !v.All(c => c is >= '0' and <= '9')) return false;
        int sum = 0; bool dbl = false;
        for (var i = v.Length - 1; i >= 0; i--)
        {
            var d = v[i] - '0';
            if (dbl) { d *= 2; if (d > 9) d -= 9; }
            sum += d; dbl = !dbl;
        }
        return sum % 10 == 0;
    }

    // "MM/YY" that is a real month and not yet expired (a card is valid through the END of its expiry month)
    public static bool TryParseExpiry(string? v, out int month, out int year)
    {
        month = year = 0;
        if (v == null || !System.Text.RegularExpressions.Regex.IsMatch(v, @"^[0-9]{2}/[0-9]{2}\z")) return false;
        month = int.Parse(v[..2]); year = 2000 + int.Parse(v[3..]);
        if (month < 1 || month > 12) return false;
        var endOfMonth = new DateTime(year, month, 1).AddMonths(1);
        return endOfMonth > DateTime.Now && year <= DateTime.Now.Year + 20;
    }

    public static bool IsValidCvv(string? v) => v != null && System.Text.RegularExpressions.Regex.IsMatch(v, @"^[0-9]{3,4}\z");
    public static readonly string[] Genders = { "Male", "Female" };

    static readonly Regex PhoneRx = new(PhonePattern, RegexOptions.Compiled);
    static readonly Regex PmdcRx = new(PmdcPattern, RegexOptions.Compiled);
    static readonly Regex CnicRx = new(CnicPattern, RegexOptions.Compiled);
    static readonly Regex IbanRx = new(IbanPattern, RegexOptions.Compiled);
    static readonly Regex TidRx = new(TidPattern, RegexOptions.Compiled);
    static readonly Regex BankAcctRx = new(BankAccountPattern, RegexOptions.Compiled);

    public static bool IsValidPhone(string? v) => v != null && PhoneRx.IsMatch(v);
    public static bool IsValidPmdc(string? v) => v != null && PmdcRx.IsMatch(v);
    public static bool IsValidCnic(string? v) => v != null && CnicRx.IsMatch(v);
    public static bool IsValidTid(string? v) => v != null && TidRx.IsMatch(v);

    // IBAN checksum (ISO 7064 mod 97-10): catches typing mistakes, not just the shape
    public static bool IsValidIban(string? v)
    {
        if (v == null || !IbanRx.IsMatch(v)) return false;
        var s = v[4..] + v[..4];
        int rem = 0;
        foreach (var c in s)
        {
            int n = char.IsDigit(c) ? c - '0' : c - 'A' + 10;
            rem = n < 10 ? (rem * 10 + n) % 97 : (rem * 100 + n) % 97;
        }
        return rem == 1;
    }

    // Collapse repeated spaces and trim ("  Ali   Raza " -> "Ali Raza")
    public static string Clean(string? v) => string.Join(" ", (v ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    // PMDC numbers are compared in upper case ("12345-p" -> "12345-P")
    public static string NormalizePmdc(string? v) => (v ?? "").Trim().ToUpperInvariant();

    // CNIC last digit: odd = male, even = female
    public static bool CnicMatchesGender(string cnic, string gender)
    {
        if (cnic.Length != 13) return false;
        var odd = (cnic[12] - '0') % 2 == 1;
        return gender == "Male" ? odd : !odd;
    }

    // a doctor must hold a basic PMDC-recognised degree (MBBS for doctors, BDS for dentists)
    public static bool HasBaseDegree(string? quals) =>
        quals != null && (Regex.IsMatch(quals, @"\bMBBS\b", RegexOptions.IgnoreCase) || Regex.IsMatch(quals, @"\bBDS\b", RegexOptions.IgnoreCase));

    // Checks an account number for a payment / payout method. Returns an error message, or null when valid.
    // JazzCash and Easypaisa use a mobile number; Bank uses an IBAN (payouts) or an account number (patient payments).
    public static string? CheckAccount(string method, string? account, bool iban)
    {
        account = (account ?? "").Trim();
        if (method is "JazzCash" or "Easypaisa")
            return IsValidPhone(account) ? null : $"{method} account: {PhoneMessage}";
        if (method == "Bank")
        {
            if (iban) return IsValidIban(account.ToUpperInvariant()) ? null : IbanMessage + " The check digits do not match.";
            return BankAcctRx.IsMatch(account) ? null : BankAccountMessage;
        }
        return "Choose a valid method.";
    }
}

// Strong password: 8-64 chars, upper + lower + digit + special character, no spaces.
public class StrongPasswordAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext ctx)
    {
        var p = value as string ?? "";
        if (p.Length == 0) return ValidationResult.Success;   // [Required] reports empty values

        var missing = new List<string>();
        if (p.Length < 8) missing.Add("at least 8 characters");
        if (p.Length > 64) missing.Add("at most 64 characters");
        if (!p.Any(char.IsUpper)) missing.Add("an uppercase letter");
        if (!p.Any(char.IsLower)) missing.Add("a lowercase letter");
        if (!p.Any(char.IsDigit)) missing.Add("a number");
        if (!p.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c))) missing.Add("a special character (e.g. @ # $ !)");
        if (p.Any(char.IsWhiteSpace)) missing.Add("no spaces");

        return missing.Count == 0
            ? ValidationResult.Success
            : new ValidationResult("Password needs: " + string.Join(", ", missing) + ".");
    }
}

// Checks an uploaded document (CNIC / PMDC certificate): type, size and the real file signature,
// so a renamed .exe or .html cannot be uploaded as a ".pdf".
public static class UploadRules
{
    public const long MaxBytes = 2 * 1024 * 1024;   // 2 MB
    public static readonly string[] Extensions = { ".pdf", ".jpg", ".jpeg", ".png" };

    public static async Task<string?> CheckAsync(Microsoft.AspNetCore.Http.IFormFile? file, string what)
    {
        if (file == null || file.Length == 0) return $"Please upload your {what} (PDF, JPG or PNG).";
        if (file.Length > MaxBytes) return "The file is too large. Maximum size is 2 MB.";
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!Extensions.Contains(ext)) return "Only PDF, JPG or PNG files are allowed.";

        var head = new byte[8];
        await using (var s = file.OpenReadStream())
        {
            var read = 0;
            while (read < head.Length) { var n = await s.ReadAsync(head.AsMemory(read, head.Length - read)); if (n == 0) break; read += n; }
        }
        bool pdf = head[0] == 0x25 && head[1] == 0x50 && head[2] == 0x44 && head[3] == 0x46;                 // %PDF
        bool jpg = head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF;
        bool png = head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47;
        var ok = ext == ".pdf" ? pdf : ext == ".png" ? png : jpg;
        return ok ? null : "The file content does not match its type. Upload a real PDF, JPG or PNG.";
    }
}
