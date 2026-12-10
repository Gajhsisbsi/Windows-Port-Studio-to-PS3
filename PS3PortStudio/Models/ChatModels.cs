namespace PS3PortStudio.Models;

public enum ChatRole
{
    User,
    Assistant,
    System,
    Error
}

/// <summary>One message in the AI assistant conversation.</summary>
public sealed class ChatMessage
{
    public ChatRole Role { get; set; }
    public string Content { get; set; } = "";
    public DateTime Timestamp { get; init; } = DateTime.Now;

    public static ChatMessage User(string content) => new() { Role = ChatRole.User, Content = content };
    public static ChatMessage Assistant(string content) => new() { Role = ChatRole.Assistant, Content = content };
    public static ChatMessage Error(string content) => new() { Role = ChatRole.Error, Content = content };
    public static ChatMessage System(string content) => new() { Role = ChatRole.System, Content = content };
}

/// <summary>Supported AI providers with OpenAI-compatible chat APIs.</summary>
public sealed record AiProviderInfo(string Id, string DisplayName, string DefaultBaseUrl, string DefaultModel, string KeyUrl);

public static class AiProviders
{
    public static readonly IReadOnlyList<AiProviderInfo> All =
    [
        new("openai", "OpenAI", "https://api.openai.com/v1", "gpt-4o-mini", "https://platform.openai.com/api-keys"),
        new("anthropic", "Anthropic", "https://api.anthropic.com/v1", "claude-sonnet-4-20250514", "https://console.anthropic.com/settings/keys"),
        new("openrouter", "OpenRouter", "https://openrouter.ai/api/v1", "openai/gpt-4o-mini", "https://openrouter.ai/keys"),
        new("groq", "Groq", "https://api.groq.com/openai/v1", "llama-3.3-70b-versatile", "https://console.groq.com/keys"),
        new("gemini", "Google Gemini (OpenAI-compat)", "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-2.0-flash", "https://aistudio.google.com/apikey"),
        new("ollama", "Ollama (local)", "http://localhost:11434/v1", "llama3.1", ""),
        new("custom", "Custom (OpenAI-compatible)", "", "", "")
    ];

    public static AiProviderInfo? Find(string id) => All.FirstOrDefault(p => p.Id == id);
}
