using System.Net.Http.Json;
using System.Text.Json;
using ModelContextProtocol;

namespace BookCatalog.McpServer;

public sealed class BookCatalogClient : IDisposable
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public BookCatalogClient(Uri gateway)
    {
        _http = new HttpClient
        {
            BaseAddress = gateway,
            Timeout = TimeSpan.FromSeconds(20)
        };
    }

    public async Task<string> GetAsync(string path, CancellationToken cancellationToken)
        => await SendAsync(HttpMethod.Get, path, null, cancellationToken);

    public async Task<string> PostAsync(string path, object body, CancellationToken cancellationToken)
        => await SendAsync(HttpMethod.Post, path, body, cancellationToken);

    public async Task<string> PutAsync(string path, object body, CancellationToken cancellationToken)
        => await SendAsync(HttpMethod.Put, path, body, cancellationToken);

    public async Task<string> DeleteAsync(string path, CancellationToken cancellationToken)
        => await SendAsync(HttpMethod.Delete, path, null, cancellationToken);

    public async Task<List<BookRecord>> GetBooksAsync(CancellationToken cancellationToken)
    {
        var json = await GetAsync("api/books", cancellationToken);
        return JsonSerializer.Deserialize<List<BookRecord>>(json, JsonOptions)
               ?? throw new InvalidOperationException("Gateway returned no book list.");
    }

    private async Task<string> SendAsync(HttpMethod method, string path, object? body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
        {
            NoCache = true
        };
        if (body is not null) request.Content = JsonContent.Create(body, options: JsonOptions);

        using var response = await _http.SendAsync(request, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new McpException(
                $"BookCatalog Gateway returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");

        return string.IsNullOrWhiteSpace(content) ? "{\"ok\":true}" : content;
    }

    public void Dispose() => _http.Dispose();
}

public sealed record BookRecord(
    string Id,
    string Title,
    string Author,
    int PublishedYear,
    string? Description,
    List<string>? Tags);
