using System.Globalization;
using System.Security.Claims;

namespace MediSlot.Helpers;

public static class Format
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Pkr(int v) => "PKR " + v.ToString("N0", Inv);
    public static string Time(DateTime d) => d.ToString("hh:mm tt", Inv);
    public static string DateKey(DateTime d) => d.ToString("yyyy-MM-dd", Inv);
    public static string Full(DateTime d) => d.ToString("dddd, d MMM yyyy", Inv) + " at " + Time(d);

    public static string Day(DateTime d)
    {
        var today = DateTime.Today;
        if (d.Date == today) return "Today";
        if (d.Date == today.AddDays(1)) return "Tomorrow";
        return d.ToString("ddd, d MMM", Inv);
    }

    // 3520212345671 -> 35202-1234567-1
    public static string Cnic(string c) => c.Length == 13 ? $"{c[..5]}-{c.Substring(5, 7)}-{c[12]}" : c;
    // 3520212345671 -> 35202-*******-1  (shown to the admin without exposing the full number in lists)
    public static string MaskCnic(string c) => c.Length == 13 ? $"{c[..5]}-*******-{c[12]}" : "*************";

    public static string Initials(string name)
    {
        var parts = name.Replace("Dr.", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        return (parts[0][0].ToString() + (parts.Length > 1 ? parts[^1][0].ToString() : "")).ToUpper();
    }
}

public static class ClaimsExtensions
{
    public static int GetUserId(this ClaimsPrincipal p) => int.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
