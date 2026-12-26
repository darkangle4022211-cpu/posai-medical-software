using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using POSAI.Core.DTOs;

namespace POSAI.Services.Mistral;

public interface IMistralClient
{
    bool IsConfigured { get; }
    Task<string> GetChatResponseAsync(string prompt, bool requireJson = false);
    Task<string> GetChatResponseAsync(string systemPrompt, string userPrompt, IEnumerable<(string role, string content)>? history = null, CancellationToken ct = default);
    Task<AlternativesResponse> GetAlternativesAsync(string medicineName, string? composition, string? reason, CancellationToken ct = default);
    Task<CartLineDto?> GetMockSuggestionAsync(string itemName);

    Task<string> AnalyzeVisionImageAsync(byte[] imageBytes, string mimeType, string systemPrompt, bool requireJson = false, CancellationToken ct = default);
    Task<string> GetOCRResponseAsync(byte[] imageBytes, string prompt, bool requireJson = false);
}
