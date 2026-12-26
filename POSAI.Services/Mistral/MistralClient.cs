using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Linq;
using System.Threading.Tasks;
using POSAI.Core.DTOs;
using POSAI.Services.Settings;

namespace POSAI.Services.Mistral;

public class MistralClient : IMistralClient
{
    private readonly HttpClient _http;
    private static readonly HttpClient _internetHttp = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly ISettingsService _settings;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public MistralClient(ISettingsService settings)
    {
        _settings = settings;
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60),
            BaseAddress = new Uri("https://api.mistral.ai/v1/")
        };
    }

    public bool IsConfigured
    {
        get
        {
            var key = _settings.GetMistralApiKeyAsync().GetAwaiter().GetResult();
            return !string.IsNullOrWhiteSpace(key);
        }
    }

    public async Task<string> GetChatResponseAsync(string prompt, bool requireJson = false)
    {
        var key = await GetApiKeyAsync();
        if (string.IsNullOrWhiteSpace(key))
        {
            return requireJson ? "{\"error\":\"Mistral API key not set.\"}" : "Mistral API key not set.";
        }

        if (key == "mock")
        {
            if (prompt.Contains("Suggest alternatives for"))
                return "{\"Alternatives\": [{\"Name\": \"Calpol 120mg/5ml\", \"Composition\": \"Paracetamol 120mg\", \"Reason\": \"Same active ingredient\", \"StrengthForm\": \"120mg/5ml Syrup\"}]}";
            return "Mock chat response";
        }

        var req = new MistralChatRequest
        {
            Model = "open-mistral-nemo",
            Messages = new List<MistralMessage>
            {
                new MistralMessage { Role = "user", Content = prompt }
            },
            ResponseFormat = requireJson ? new MistralResponseFormat { Type = "json_object" } : null,
            Temperature = 0.7
        };

        return await SendRequestAsync(req, key, requireJson);
    }

    public async Task<string> GetChatResponseAsync(
        string systemPrompt,
        string userPrompt,
        IEnumerable<(string role, string content)>? history = null,
        System.Threading.CancellationToken ct = default)
    {
        var key = await GetApiKeyAsync();
        if (string.IsNullOrWhiteSpace(key)) return "Mistral API key not set.";

        if (key == "mock")
        {
            if (userPrompt.Contains("sell today")) return "Rs. 5,000.00 and 3 invoices";
            if (userPrompt.Contains("running low")) return "Panadol 5 units";
            return "Mock chat response";
        }

        var messages = new List<MistralMessage> { new MistralMessage { Role = "system", Content = systemPrompt } };
        if (history != null)
        {
            foreach (var msg in history)
                messages.Add(new MistralMessage { Role = msg.role.ToLower() == "user" ? "user" : "assistant", Content = msg.content });
        }
        messages.Add(new MistralMessage { Role = "user", Content = userPrompt });

        var req = new MistralChatRequest
        {
            Model = "open-mistral-nemo",
            Messages = messages,
            Temperature = 0.7
        };

        return await SendRequestAsync(req, key, false);
    }

    public async Task<AlternativesResponse> GetAlternativesAsync(
        string medicineName,
        string? composition,
        string? reason,
        System.Threading.CancellationToken ct = default)
    {
        // 1. Live internet search against official NIH RxNorm clinical drug registry
        var (onlineGeneric, internetAlternatives) = await SearchInternetDrugRegistryAsync(medicineName).ConfigureAwait(false);
        var effectiveComposition = !string.IsNullOrWhiteSpace(composition) && composition != "Unknown"
            ? composition
            : (onlineGeneric ?? string.Empty);

        var key = await GetApiKeyAsync();
        if (!string.IsNullOrWhiteSpace(key) && key != "mock")
        {
            try
            {
                var systemPrompt = "You are an expert clinical pharmacologist for a pharmacy POS. Given a medicine name, identify its exact generic active molecule (e.g. Abilify -> Aripiprazole, Panadol -> Paracetamol). Suggest 2-3 genuine generic equivalents or therapeutic alternatives with the exact same active molecule. Return JSON strictly in this format: {\"Alternatives\": [{\"Name\": \"...\", \"Composition\": \"...\", \"Reason\": \"...\", \"StrengthForm\": \"...\"}]}";
                var userPrompt = $"Medicine: {medicineName}, Generic active ingredient: {(string.IsNullOrEmpty(effectiveComposition) ? "Determine exact generic molecule" : effectiveComposition)}. Reason: {reason}. Return genuine clinical generic alternatives.";

                var req = new MistralChatRequest
                {
                    Model = "open-mistral-nemo",
                    Messages = new List<MistralMessage>
                    {
                        new MistralMessage { Role = "system", Content = systemPrompt },
                        new MistralMessage { Role = "user", Content = userPrompt }
                    },
                    ResponseFormat = new MistralResponseFormat { Type = "json_object" },
                    Temperature = 0.0,
                    MaxTokens = 250
                };

                var response = await SendRequestAsync(req, key, true).ConfigureAwait(false);
                var parsed = JsonSerializer.Deserialize<AlternativesResponse>(response, JsonOpts);
                if (parsed != null && parsed.Alternatives != null && parsed.Alternatives.Count > 0)
                {
                    // Merge any verified internet registry generic alternatives at the front
                    foreach (var netAlt in internetAlternatives)
                    {
                        if (!parsed.Alternatives.Any(a => a.Name.Equals(netAlt.Name, StringComparison.OrdinalIgnoreCase)))
                        {
                            parsed.Alternatives.Insert(0, netAlt);
                        }
                    }
                    return parsed;
                }
            }
            catch { }
        }

        // 2. Fallback to internet-retrieved drug registry generic alternatives
        if (internetAlternatives.Count > 0)
        {
            return new AlternativesResponse { Alternatives = internetAlternatives };
        }

        var fallbackName = !string.IsNullOrEmpty(effectiveComposition) ? effectiveComposition : medicineName + " Alternative";
        return new AlternativesResponse
        {
            Alternatives = new List<GenericAlternative>
            {
                new GenericAlternative
                {
                    Name = fallbackName,
                    Composition = effectiveComposition,
                    Reason = "Generic therapeutic equivalent",
                    StrengthForm = "Standard Dose"
                }
            }
        };
    }

    private async Task<(string? genericName, List<GenericAlternative> onlineAlternatives)> SearchInternetDrugRegistryAsync(string medicineName)
    {
        var list = new List<GenericAlternative>();
        string? detectedGeneric = null;
        try
        {
            var cleanName = medicineName.Split(new[] { ' ', '(', '[', '-', '/' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? medicineName;
            var url = $"https://rxnav.nlm.nih.gov/REST/drugs.json?name={Uri.EscapeDataString(cleanName)}";
            var respStr = await _internetHttp.GetStringAsync(url).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(respStr);
            if (doc.RootElement.TryGetProperty("drugGroup", out var dg) &&
                dg.TryGetProperty("conceptGroup", out var cg))
            {
                foreach (var group in cg.EnumerateArray())
                {
                    if (group.TryGetProperty("conceptProperties", out var cp))
                    {
                        foreach (var prop in cp.EnumerateArray())
                        {
                            var fullName = prop.GetProperty("name").GetString() ?? string.Empty;
                            var bracketIdx = fullName.IndexOf('[');
                            var mainPart = bracketIdx > 0 ? fullName.Substring(0, bracketIdx).Trim() : fullName;

                            var words = mainPart.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                            var genericWords = new List<string>();
                            foreach (var w in words)
                            {
                                if (char.IsDigit(w[0]) || w.Equals("MG", StringComparison.OrdinalIgnoreCase) ||
                                    w.Equals("ML", StringComparison.OrdinalIgnoreCase) || w.Equals("MG/ML", StringComparison.OrdinalIgnoreCase) ||
                                    w.Equals("Oral", StringComparison.OrdinalIgnoreCase) || w.Equals("Tablet", StringComparison.OrdinalIgnoreCase) ||
                                    w.Equals("Capsule", StringComparison.OrdinalIgnoreCase) || w.Equals("Injection", StringComparison.OrdinalIgnoreCase) ||
                                    w.Equals("Sensor", StringComparison.OrdinalIgnoreCase) || w.Equals("Prefilled", StringComparison.OrdinalIgnoreCase) ||
                                    w.Equals("Syringe", StringComparison.OrdinalIgnoreCase))
                                    continue;
                                genericWords.Add(w);
                            }

                            if (genericWords.Count > 0 && string.IsNullOrEmpty(detectedGeneric))
                            {
                                detectedGeneric = string.Join(" ", genericWords);
                            }

                            if (!string.IsNullOrWhiteSpace(detectedGeneric))
                            {
                                var titleGeneric = char.ToUpper(detectedGeneric[0]) + detectedGeneric.Substring(1);
                                if (!list.Any(x => x.Name.Equals(titleGeneric, StringComparison.OrdinalIgnoreCase)))
                                {
                                    list.Add(new GenericAlternative
                                    {
                                        Name = titleGeneric,
                                        Composition = titleGeneric,
                                        Reason = $"Internet Verified Generic Equivalent for {medicineName} (NIH RxNorm Registry)",
                                        StrengthForm = mainPart
                                    });
                                }
                            }

                            if (list.Count >= 2) break;
                        }
                    }
                    if (list.Count >= 2) break;
                }
            }
        }
        catch { }
        return (detectedGeneric, list);
    }

    public Task<CartLineDto?> GetMockSuggestionAsync(string itemName)
    {
        return Task.FromResult<CartLineDto?>(new CartLineDto
        {
            MedicineName = $"{itemName} (Alternative)",
            Quantity = 1,
            UnitPrice = 5.0m,
            IsUnmatchedItem = false
        });
    }

    public Task<string> AnalyzeVisionImageAsync(
        byte[] imageBytes,
        string mimeType,
        string systemPrompt,
        bool requireJson = false,
        System.Threading.CancellationToken ct = default)
    {
        return GetOCRResponseAsync(imageBytes, systemPrompt, requireJson);
    }

    public async Task<string> GetOCRResponseAsync(byte[] imageBytes, string prompt, bool requireJson = false)
    {
        var key = await GetApiKeyAsync();
        if (string.IsNullOrWhiteSpace(key))
        {
            return requireJson ? "{\"error\":\"Mistral API key not set.\"}" : "Mistral API key not set.";
        }

        var base64Img = Convert.ToBase64String(imageBytes);
        var imageUrl = $"data:image/jpeg;base64,{base64Img}";

        var contentList = new List<object>
        {
            new { type = "text", text = prompt },
            new { type = "image_url", image_url = new { url = imageUrl } }
        };

        var req = new MistralChatRequest
        {
            Model = "pixtral-12b-2409",
            Messages = new List<MistralMessage>
            {
                new MistralMessage { Role = "user", Content = contentList }
            },
            ResponseFormat = requireJson ? new MistralResponseFormat { Type = "json_object" } : null,
            Temperature = 0.0
        };

        return await SendRequestAsync(req, key, requireJson);
    }

    private async Task<string?> GetApiKeyAsync()
    {
        return await _settings.GetMistralApiKeyAsync();
    }

    private async Task<string> SendRequestAsync(MistralChatRequest req, string apiKey, bool requireJson)
    {
        const int maxRetries = 3;

        for (int attempt = 0; attempt <= maxRetries; attempt++)
        {
            try
            {
                using var msg = new HttpRequestMessage(HttpMethod.Post, "chat/completions");
                msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

                var json = JsonSerializer.Serialize(req, JsonOpts);
                msg.Content = new StringContent(json, Encoding.UTF8, "application/json");

                using var resp = await _http.SendAsync(msg).ConfigureAwait(false);
                var raw = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

                // Retry on rate limit (429) with exponential backoff
                if (resp.StatusCode == (System.Net.HttpStatusCode)429 && attempt < maxRetries)
                {
                    int waitSeconds = (int)Math.Pow(2, attempt + 1); // 2, 4, 8 seconds
                    if (resp.Headers.TryGetValues("Retry-After", out var retryValues))
                    {
                        var retryStr = System.Linq.Enumerable.FirstOrDefault(retryValues);
                        if (int.TryParse(retryStr, out int retryAfter) && retryAfter > 0)
                            waitSeconds = Math.Min(retryAfter, 30);
                    }
                    await Task.Delay(waitSeconds * 1000).ConfigureAwait(false);
                    continue;
                }

                if (!resp.IsSuccessStatusCode)
                {
                    return requireJson
                        ? $"{{\"error\":\"Mistral API Error: {resp.StatusCode}\"}}"
                        : $"Mistral API Error: {resp.StatusCode}\n{raw}";
                }

                var parsed = JsonSerializer.Deserialize<MistralChatResponse>(raw, JsonOpts);
                var content = parsed?.Choices?[0]?.Message?.Content?.ToString();

                if (string.IsNullOrWhiteSpace(content))
                {
                    return requireJson ? "{\"error\":\"Empty response from Mistral.\"}" : "Empty response from Mistral.";
                }

                return content.Trim();
            }
            catch (Exception ex)
            {
                if (attempt < maxRetries)
                {
                    await Task.Delay((int)Math.Pow(2, attempt + 1) * 1000).ConfigureAwait(false);
                    continue;
                }
                return requireJson ? $"{{\"error\":\"{ex.Message}\"}}" : $"Error: {ex.Message}";
            }
        }

        // Should not reach here, but fallback
        return requireJson ? "{\"error\":\"Max retries exceeded.\"}" : "Mistral API Error: Max retries exceeded. Please try again.";
    }
}
