using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace POSAI.Online.Services;

public interface ICloudflareD1Service
{
    Task<List<T>> QueryAsync<T>(string sql, params object[] parameters);
    Task<int> ExecuteAsync(string sql, params object[] parameters);
    Task EnsureSchemaMigratedAsync();
}

public sealed class CloudflareD1Service : ICloudflareD1Service
{
    private readonly HttpClient _http;
    private readonly string _accountId;
    private readonly string _databaseId;
    private readonly string _apiToken;

    public CloudflareD1Service(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _accountId = "f37fc72d1b98a0a57648c11b16db3d0c";
        _databaseId = "posai-cloud-d1";
        _apiToken = "f1169ec4327dce3379932d64a6bb9a8b98f624b01ef96090d49dac3872918424";
    }

    public async Task<List<T>> QueryAsync<T>(string sql, params object[] parameters)
    {
        var jsonResponse = await ExecuteCloudflareD1ApiAsync(sql, parameters).ConfigureAwait(false);
        if (string.IsNullOrEmpty(jsonResponse)) return new List<T>();

        try
        {
            using var doc = JsonDocument.Parse(jsonResponse);
            if (doc.RootElement.TryGetProperty("result", out var resultArr) && resultArr.GetArrayLength() > 0)
            {
                var firstResult = resultArr[0];
                if (firstResult.TryGetProperty("results", out var resultsElem))
                {
                    var items = JsonSerializer.Deserialize<List<T>>(resultsElem.GetRawText(), new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                    return items ?? new List<T>();
                }
            }
        }
        catch { }

        return new List<T>();
    }

    public async Task<int> ExecuteAsync(string sql, params object[] parameters)
    {
        var jsonResponse = await ExecuteCloudflareD1ApiAsync(sql, parameters).ConfigureAwait(false);
        if (string.IsNullOrEmpty(jsonResponse)) return 0;

        try
        {
            using var doc = JsonDocument.Parse(jsonResponse);
            if (doc.RootElement.TryGetProperty("result", out var resultArr) && resultArr.GetArrayLength() > 0)
            {
                var firstResult = resultArr[0];
                if (firstResult.TryGetProperty("meta", out var metaElem) && metaElem.TryGetProperty("changes", out var changesElem))
                {
                    return changesElem.GetInt32();
                }
            }
        }
        catch { }

        return 1;
    }

    public async Task EnsureSchemaMigratedAsync()
    {
        var sqls = new[]
        {
            @"CREATE TABLE IF NOT EXISTS Users (
                Username TEXT PRIMARY KEY,
                PasswordHash TEXT NOT NULL,
                UserRole TEXT NOT NULL,
                PinHash TEXT,
                CreatedBy TEXT,
                IsLocked INTEGER DEFAULT 0,
                CreatedAt TEXT
            )",
            @"CREATE TABLE IF NOT EXISTS Medicines (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                GenericName TEXT,
                Category TEXT,
                Manufacturer TEXT,
                Barcode TEXT,
                RetailPrice REAL DEFAULT 0,
                CostPrice REAL DEFAULT 0,
                StockQuantity INTEGER DEFAULT 0,
                MinStockAlert INTEGER DEFAULT 5,
                LocationRack TEXT,
                ManagerUsername TEXT NOT NULL,
                UpdatedAt TEXT
            )",
            @"CREATE TABLE IF NOT EXISTS Batches (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                MedicineId INTEGER NOT NULL,
                BatchNumber TEXT NOT NULL,
                ExpiryDate TEXT NOT NULL,
                Quantity INTEGER DEFAULT 0,
                CostPrice REAL DEFAULT 0,
                RetailPrice REAL DEFAULT 0,
                ManagerUsername TEXT NOT NULL
            )",
            @"CREATE TABLE IF NOT EXISTS Invoices (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                InvoiceNumber TEXT NOT NULL,
                CustomerName TEXT,
                CustomerPhone TEXT,
                TotalAmount REAL DEFAULT 0,
                DiscountAmount REAL DEFAULT 0,
                TaxAmount REAL DEFAULT 0,
                GrandTotal REAL DEFAULT 0,
                PaymentMethod TEXT,
                ManagerUsername TEXT NOT NULL,
                CreatedBy TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            )",
            @"CREATE TABLE IF NOT EXISTS InvoiceItems (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                InvoiceId INTEGER NOT NULL,
                MedicineId INTEGER NOT NULL,
                MedicineName TEXT NOT NULL,
                BatchNumber TEXT,
                Quantity INTEGER NOT NULL,
                UnitPrice REAL NOT NULL,
                TotalPrice REAL NOT NULL
            )",
            @"CREATE TABLE IF NOT EXISTS Customers (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                Phone TEXT,
                Email TEXT,
                Address TEXT,
                ManagerUsername TEXT NOT NULL
            )",
            @"CREATE TABLE IF NOT EXISTS Suppliers (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                ContactPerson TEXT,
                Phone TEXT,
                Email TEXT,
                Address TEXT,
                ManagerUsername TEXT NOT NULL
            )",
            @"CREATE TABLE IF NOT EXISTS Settings (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL,
                UpdatedAt TEXT
            )"
        };

        foreach (var sql in sqls)
        {
            try
            {
                await ExecuteAsync(sql).ConfigureAwait(false);
            }
            catch { }
        }
    }

    private async Task<string?> ExecuteCloudflareD1ApiAsync(string sql, object[] parameters)
    {
        try
        {
            var url = $"https://api.cloudflare.com/client/v4/accounts/{_accountId}/d1/database/{_databaseId}/query";
            var body = new
            {
                sql = sql,
                @params = parameters ?? Array.Empty<object>()
            };

            var json = JsonSerializer.Serialize(body);
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiToken);

            var resp = await _http.SendAsync(req).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }
        catch { }

        return null;
    }
}
