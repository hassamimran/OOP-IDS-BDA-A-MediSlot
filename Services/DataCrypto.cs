using System.Security.Cryptography;
using System.Text;

namespace MediSlot.Services;

// Encrypts CNIC numbers and uploaded ID documents (AES-256-GCM).
// The key is created on first run in App_Data/keys/medislot.key. Keep it with the database:
// without it the stored CNICs and documents cannot be read.
public static class DataCrypto
{
    private static byte[] _key = Array.Empty<byte>();

    public static void Init(string contentRoot)
    {
        var folder = Path.Combine(contentRoot, "App_Data", "keys");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "medislot.key");
        if (!File.Exists(path)) File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(32));
        _key = File.ReadAllBytes(path);
    }

    // stored layout: 12-byte nonce + 16-byte tag + encrypted data
    public static byte[] Encrypt(byte[] plain)
    {
        var result = new byte[28 + plain.Length];
        RandomNumberGenerator.Fill(result.AsSpan(0, 12));
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(result.AsSpan(0, 12), plain, result.AsSpan(28), result.AsSpan(12, 16));
        return result;
    }

    public static byte[] Decrypt(byte[] data)
    {
        var plain = new byte[data.Length - 28];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain);
        return plain;
    }

    public static string EncryptText(string s) => Convert.ToBase64String(Encrypt(Encoding.UTF8.GetBytes(s)));
    public static string DecryptText(string s) => Encoding.UTF8.GetString(Decrypt(Convert.FromBase64String(s)));

    // same input always gives the same hash, so duplicate CNICs can be found without decrypting anything
    public static string Hash(string s) => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(s)));
}
