using System.Text.RegularExpressions;

namespace MediSlot.Services;

// Stores uploaded CNIC images and PMDC certificates ENCRYPTED, outside wwwroot (App_Data/licenses), under
// random names. Only the admin can open them (AdminController.Document).
public class LicenseStorage
{
    private static readonly Regex SafeName = new(@"^[0-9a-f]{32}\.(pdf|jpg|jpeg|png)\z", RegexOptions.Compiled);
    private readonly string _folder;

    public LicenseStorage(IWebHostEnvironment env)
    {
        _folder = Path.Combine(env.ContentRootPath, "App_Data", "licenses");
        Directory.CreateDirectory(_folder);
    }

    public async Task<string> SaveAsync(IFormFile file)
    {
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        return Save(ms.ToArray(), Path.GetExtension(file.FileName).ToLowerInvariant());
    }

    public string Save(byte[] content, string extension)
    {
        var name = Guid.NewGuid().ToString("N") + extension;
        File.WriteAllBytes(Path.Combine(_folder, name), DataCrypto.Encrypt(content));
        return name;
    }

    // decrypted content, or null when there is no such file
    public byte[]? Read(string? storedName)
    {
        var p = PathFor(storedName);
        return p == null ? null : DataCrypto.Decrypt(File.ReadAllBytes(p));
    }

    // returns null for anything that is not one of our generated names (blocks ../ tricks)
    public string? PathFor(string? storedName) =>
        storedName != null && SafeName.IsMatch(storedName) && File.Exists(Path.Combine(_folder, storedName))
            ? Path.Combine(_folder, storedName) : null;

    public void Delete(string? storedName)
    {
        var p = PathFor(storedName);
        if (p != null) File.Delete(p);
    }

    public static string ContentType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        _ => "image/jpeg"
    };
}
