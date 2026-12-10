using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PS3PortStudio.Models;

namespace PS3PortStudio.Services;

/// <summary>
/// Real AI chat client. Supports any OpenAI-compatible chat completions endpoint
/// (OpenAI, OpenRouter, Groq, Gemini compat, Ollama, LM Studio…) and the native
/// Anthropic Messages API. There is no fake/offline mode: without a configured key
/// the service reports a clear configuration error instead of inventing answers.
/// </summary>
public sealed class AiChatService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(3) };

    public AiSettings Settings { get; }

    public AiChatService(AiSettings settings)
    {
        Settings = settings;
    }

    public bool IsConfigured
    {
        get
        {
            var provider = AiProviders.Find(Settings.ProviderId);
            var baseUrl = string.IsNullOrWhiteSpace(Settings.BaseUrl) ? provider?.DefaultBaseUrl : Settings.BaseUrl;
            var model = string.IsNullOrWhiteSpace(Settings.Model) ? provider?.DefaultModel : Settings.Model;
            var hasKey = provider is { Id: "ollama" } || SecureStore.HasSecret("ai_api_key");
            return !string.IsNullOrWhiteSpace(baseUrl) && !string.IsNullOrWhiteSpace(model) && hasKey;
        }
    }

    /// <summary>Sends the conversation to the configured provider and returns the reply text.</summary>
    public async Task<string> SendAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
        => await SendCoreAsync(messages, cancellationToken);

    /// <summary>Convenience overload: system prompt + user text (one-shot conversation).</summary>
    public Task<string> SendAsync(string systemPrompt, IReadOnlyList<string> userTurns, CancellationToken cancellationToken)
    {
        var messages = new List<ChatMessage> { ChatMessage.System(systemPrompt) };
        messages.AddRange(userTurns.Select(ChatMessage.User));
        return SendCoreAsync(messages, cancellationToken);
    }

    private async Task<string> SendCoreAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        var provider = AiProviders.Find(Settings.ProviderId);
        if (provider is null)
            throw new InvalidOperationException("Provedor de IA não reconhecido. Reconfigure em Assistente → Configurações.");

        var baseUrl = string.IsNullOrWhiteSpace(Settings.BaseUrl) ? provider.DefaultBaseUrl : Settings.BaseUrl.TrimEnd('/');
        var model = string.IsNullOrWhiteSpace(Settings.Model) ? provider.DefaultModel : Settings.Model;
        var apiKey = SecureStore.LoadSecret("ai_api_key") ?? "";

        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("Configure a URL base e o modelo do provedor de IA antes de conversar.");

        if (provider.Id != "ollama" && string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException(
                "Nenhuma chave de API configurada. Abra a aba do assistente → Configurações e informe sua chave. " +
                "O assistente não responde sem uma conexão real com o provedor.");

        return provider.Id == "anthropic"
            ? await SendAnthropicAsync(baseUrl, model, apiKey, messages, cancellationToken)
            : await SendOpenAiCompatibleAsync(baseUrl, model, apiKey, provider.Id, messages, cancellationToken);
    }

    // ------------------------------------------------------------------
    // OpenAI-compatible endpoint
    // ------------------------------------------------------------------
    private async Task<string> SendOpenAiCompatibleAsync(
        string baseUrl, string model, string apiKey, string providerId,
        IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        var url = baseUrl + "/chat/completions";
        var payload = new
        {
            model,
            messages = messages.Select(m => new { role = ToOpenAiRole(m.Role), content = m.Content }).ToArray(),
            temperature = Settings.Temperature
        };

        using var request = BuildJsonRequest(url, payload);
        if (!string.IsNullOrWhiteSpace(apiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        if (providerId == "openrouter")
            request.Headers.Add("HTTP-Referer", "https://github.com/ps3-windows-port-studio");
        if (providerId == "openrouter")
            request.Headers.Add("X-Title", "PS3 Windows Port Studio");

        return await ReadReplyAsync(request, "choices[0].message.content", cancellationToken);
    }

    // ------------------------------------------------------------------
    // Anthropic Messages API
    // ------------------------------------------------------------------
    private async Task<string> SendAnthropicAsync(
        string baseUrl, string model, string apiKey,
        IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        var url = baseUrl + "/messages";
        ChatMessage[] conversation = messages.Where(m => m.Role is ChatRole.User or ChatRole.Assistant).ToArray();
        var systemPrompt = string.Join("\n\n", messages.Where(m => m.Role == ChatRole.System).Select(m => m.Content));
        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            ["max_tokens"] = 4096,
            ["temperature"] = Settings.Temperature,
            ["messages"] = conversation.Select(m => new { role = m.Role == ChatRole.User ? "user" : "assistant", content = m.Content }).ToArray()
        };
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            payload["system"] = systemPrompt;

        using var request = BuildJsonRequest(url, payload);
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");

        return await ReadReplyAsync(request, "content[0].text", cancellationToken);
    }

    private static string ToOpenAiRole(ChatRole role) => role switch
    {
        ChatRole.User => "user",
        ChatRole.Assistant => "assistant",
        ChatRole.System => "system",
        _ => "user"
    };

    private static HttpRequestMessage BuildJsonRequest(string url, object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        return new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private async Task<string> ReadReplyAsync(HttpRequestMessage request, string contentPath, CancellationToken cancellationToken)
    {
        using var response = await _http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var detail = TryExtractError(body);
            throw new HttpRequestException(
                $"O provedor de IA respondeu {((int)response.StatusCode)} {response.StatusCode}." +
                (string.IsNullOrWhiteSpace(detail) ? "" : $" Detalhe: {detail}"));
        }

        using var document = JsonDocument.Parse(body);
        var node = document.RootElement;
        foreach (var segment in contentPath.Split('.', '[', ']').Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            if (int.TryParse(segment, out var index))
            {
                if (node.ValueKind == JsonValueKind.Array && index < node.GetArrayLength()) node = node[index];
                else throw new InvalidOperationException("Resposta do provedor em formato inesperado.");
            }
            else if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty(segment, out var child))
            {
                node = child;
            }
            else throw new InvalidOperationException("Resposta do provedor em formato inesperado.");
        }

        return node.ValueKind == JsonValueKind.String ? node.GetString() ?? "" : node.ToString();
    }

    private static string? TryExtractError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message))
                    return message.GetString();
                if (error.ValueKind == JsonValueKind.String) return error.GetString();
            }
        }
        catch { /* not JSON */ }
        return body.Length > 300 ? body[..300] + "…" : body;
    }

    public void Dispose() => _http.Dispose();
}
