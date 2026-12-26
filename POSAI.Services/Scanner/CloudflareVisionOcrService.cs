using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using POSAI.Services.Settings;

namespace POSAI.Services.Scanner;

public interface ICloudflareVisionOcrService
{
    Task<string?> ExtractMedicinesFromImageAsync(byte[] imageBytes);
}

public sealed class CloudflareVisionOcrService : ICloudflareVisionOcrService
{
    private readonly ISettingsService _settings;
    private readonly HttpClient _http;

    public CloudflareVisionOcrService(ISettingsService settings, HttpClient? http = null)
    {
        _settings = settings;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
    }

    public async Task<string?> ExtractMedicinesFromImageAsync(byte[] imageBytes)
    {
        if (imageBytes == null || imageBytes.Length == 0) return null;

        try
        {
            var accountId = (await _settings.GetAsync("CloudflareAccountId").ConfigureAwait(false))?.Trim();
            var apiToken = (await _settings.GetAsync("CloudflareApiToken").ConfigureAwait(false))?.Trim();

            if (string.IsNullOrEmpty(apiToken)) return null;

            // Default Account ID fallback if not set
            if (string.IsNullOrEmpty(accountId)) accountId = "f37fc72d1b98a0a57648c11b16db3d0c";

            // Endpoint for Cloudflare Workers AI Vision Model
            var url = $"https://api.cloudflare.com/client/v4/accounts/{accountId}/ai/run/@cf/meta/llama-3.2-11b-vision-instruct";

            var base64Image = Convert.ToBase64String(imageBytes);

            var prompt = @"Analyze this medical prescription / pharmacy invoice image. 
Extract all pharmaceutical medicine/drug names, quantities, unit prices, batch numbers, and expiry dates.
Return ONLY valid raw JSON format without any markdown or extra text:
{
  ""items"": [
    {
      ""ItemName"": ""Medicine Name 500mg"",
      ""Quantity"": 1,
      ""UnitPrice"": 0.0,
      ""BatchNo"": ""B123"",
      ""ExpiryDate"": ""YYYY-MM-DD""
    }
  ]
}";

            var requestBody = new
            {
                image = Array.ConvertAll(imageBytes, b => (int)b),
                prompt = prompt,
                max_tokens = 1024
            };

            var jsonContent = JsonSerializer.Serialize(requestBody);
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

            if (!string.IsNullOrEmpty(apiToken))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
            }

            var response = await _http.SendAsync(req).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                // Fallback to @cf/llava-hf/llava-1.5-7b-hf
                var fallbackUrl = $"https://api.cloudflare.com/client/v4/accounts/{accountId}/ai/run/@cf/llava-hf/llava-1.5-7b-hf";
                using var fallbackReq = new HttpRequestMessage(HttpMethod.Post, fallbackUrl);
                fallbackReq.Content = new StringContent(jsonContent, Encoding.UTF8, "application/json");
                if (!string.IsNullOrEmpty(apiToken))
                {
                    fallbackReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
                }

                response = await _http.SendAsync(fallbackReq).ConfigureAwait(false);
            }

            if (response.IsSuccessStatusCode)
            {
                var respStr = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(respStr);

                if (doc.RootElement.TryGetProperty("result", out var resultObj))
                {
                    if (resultObj.TryGetProperty("response", out var textResp))
                    {
                        return textResp.GetString();
                    }
                    if (resultObj.TryGetProperty("description", out var descResp))
                    {
                        return descResp.GetString();
                    }
                }
                return respStr;
            }
        }
        catch { }

        return null;
    }
}
