using System.IO;
using System.Text.Json;

namespace PS3PortStudio.Services;

/// <summary>Non-secret part of the AI configuration, stored as plain JSON.</summary>
public sealed class AiSettings
{
    public string ProviderId { get; set; } = "openai";
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";
    public double Temperature { get; set; } = 0.2;
    /// <summary>How many previous messages are sent as context with each request.</summary>
    public int ContextMessageCount { get; set; } = 16;
    public bool IncludeProjectContext { get; set; } = true;

    public static string SettingsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PS3WindowsPortStudio", "ai-settings.json");

    public static AiSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return new AiSettings();
            return JsonSerializer.Deserialize<AiSettings>(File.ReadAllText(SettingsFile)) ?? new AiSettings();
        }
        catch
        {
            return new AiSettings();
        }
    }

    public void Save()
    {
        var directory = Path.GetDirectoryName(SettingsFile)!;
        Directory.CreateDirectory(directory);
        File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
