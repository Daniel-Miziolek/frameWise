using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FrameWise.Core;

namespace FrameWise.Ai;

public sealed class AiSettings
{
    public static readonly string[] Models = ["claude-opus-5-6", "claude-sonnet-5-6"];
    private static readonly string FilePath = Path.Combine(Paths.Data, "settings.json");

    public string Model { get; set; } = Models[0];
    public bool AutoApproveSafe { get; set; }
    public string? ProtectedKey { get; set; }

    public static AiSettings Load()
    {
        try
        {
            var settings = File.Exists(FilePath) ? JsonSerializer.Deserialize<AiSettings>(File.ReadAllText(FilePath), Json.Options) ?? new() : new();
            if (!Models.Contains(settings.Model)) settings.Model = Models[0];
            return settings;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            Log.Error("Settings", ex);
            return new();
        }
    }

    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json.Options));

    public void SetKey(string? key) => ProtectedKey = string.IsNullOrWhiteSpace(key)
        ? null
        : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));

    public string? GetKey()
    {
        if (ProtectedKey is null) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedKey), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            Log.Error("API key", ex);
            return null;
        }
    }
}
