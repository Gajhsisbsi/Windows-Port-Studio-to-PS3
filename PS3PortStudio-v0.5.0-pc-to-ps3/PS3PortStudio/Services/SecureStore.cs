using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PS3PortStudio.Services;

/// <summary>
/// Protects secrets (like API keys) using Windows DPAPI (CurrentUser scope).
/// The encrypted blob can only be decrypted on the same machine, by the same user,
/// so the file on disk is useless if copied elsewhere.
/// </summary>
public static class SecureStore
{
    private static readonly string StoreDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PS3WindowsPortStudio");

    private static readonly string SecretsFile = Path.Combine(StoreDirectory, "secrets.bin");

    private static readonly object Lock = new();

    public static void SaveSecret(string name, string value)
    {
        lock (Lock)
        {
            Directory.CreateDirectory(StoreDirectory);
            var entries = LoadEntries();
            if (value.Length == 0) entries.Remove(name);
            else entries[name] = value;

            var plain = JsonSerializer.Serialize(entries);
            var entropy = Encoding.UTF8.GetBytes("PS3WindowsPortStudio.Secrets.v1");
            var encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), entropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(SecretsFile, encrypted);
        }
    }

    public static string? LoadSecret(string name)
    {
        lock (Lock)
        {
            var entries = LoadEntries();
            return entries.TryGetValue(name, out var value) ? value : null;
        }
    }

    public static bool HasSecret(string name)
    {
        lock (Lock)
        {
            return LoadEntries().ContainsKey(name);
        }
    }

    private static Dictionary<string, string> LoadEntries()
    {
        if (!File.Exists(SecretsFile)) return new Dictionary<string, string>();
        try
        {
            var encrypted = File.ReadAllBytes(SecretsFile);
            var entropy = Encoding.UTF8.GetBytes("PS3WindowsPortStudio.Secrets.v1");
            var plain = ProtectedData.Unprotect(encrypted, entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(plain) ?? new Dictionary<string, string>();
        }
        catch
        {
            // Corrupt or unreadable store — start fresh instead of crashing.
            return new Dictionary<string, string>();
        }
    }
}
