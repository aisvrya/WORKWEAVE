using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Options;

namespace WorkWeave.API.Workflows.Attachments;

public sealed class SupabaseFileStorageService(
    IHttpClientFactory httpClientFactory,
    IOptions<AttachmentOptions> options) : IFileStorageService
{
    public const string HttpClientName = "SupabaseStorage";

    public async Task<string> SaveAsync(Stream content, CancellationToken cancellationToken = default)
    {
        var (baseUrl, bucket, serviceKey) = ValidateConfiguration();
        var now = DateTimeOffset.UtcNow;
        var storageKey = $"{now:yyyy}/{now:MM}/{Guid.NewGuid():N}.bin";
        var encodedKey = EncodeStorageKey(storageKey);

        if (content.CanSeek)
        {
            content.Position = 0;
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{baseUrl}/storage/v1/object/{Uri.EscapeDataString(bucket)}/{encodedKey}");
        ApplyAuthHeaders(request, serviceKey);
        request.Headers.TryAddWithoutValidation("x-upsert", "false");
        request.Content = new StreamContent(buffer);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Supabase storage upload failed with HTTP {(int)response.StatusCode}.");
        }

        return storageKey;
    }

    public async Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var normalizedKey = ValidateStorageKey(storageKey);
        var (baseUrl, bucket, serviceKey) = ValidateConfiguration();
        var encodedKey = EncodeStorageKey(normalizedKey);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"{baseUrl}/storage/v1/object/authenticated/{Uri.EscapeDataString(bucket)}/{encodedKey}");
        ApplyAuthHeaders(request, serviceKey);

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Supabase storage download failed with HTTP {(int)response.StatusCode}.");
        }

        var ms = new MemoryStream();
        await response.Content.CopyToAsync(ms, cancellationToken);
        ms.Position = 0;
        return ms;
    }

    public async Task<bool> DeleteIfExistsAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var normalizedKey = ValidateStorageKey(storageKey);
        var (baseUrl, bucket, serviceKey) = ValidateConfiguration();
        var encodedKey = EncodeStorageKey(normalizedKey);

        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"{baseUrl}/storage/v1/object/{Uri.EscapeDataString(bucket)}/{encodedKey}");
        ApplyAuthHeaders(request, serviceKey);

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Supabase storage deletion failed with HTTP {(int)response.StatusCode}.");
        }

        return true;
    }

    private (string BaseUrl, string Bucket, string ServiceKey) ValidateConfiguration()
    {
        var cfg = options.Value;
        if (string.IsNullOrWhiteSpace(cfg.SupabaseUrl)
            || !Uri.TryCreate(cfg.SupabaseUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("Attachments:SupabaseUrl must be a valid absolute HTTP/HTTPS URL.");
        }

        if (string.IsNullOrWhiteSpace(cfg.SupabaseBucket))
        {
            throw new InvalidOperationException("Attachments:SupabaseBucket must be configured.");
        }

        if (string.IsNullOrWhiteSpace(cfg.SupabaseServiceKey))
        {
            throw new InvalidOperationException("Attachments:SupabaseServiceKey must be configured.");
        }

        return (cfg.SupabaseUrl.Trim().TrimEnd('/'), cfg.SupabaseBucket.Trim(), cfg.SupabaseServiceKey.Trim());
    }

    private static string ValidateStorageKey(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey)
            || storageKey.Contains("..", StringComparison.Ordinal)
            || storageKey.Contains('?')
            || storageKey.Contains('#')
            || storageKey.StartsWith('/')
            || storageKey.StartsWith('\\')
            || Path.IsPathRooted(storageKey))
        {
            throw new InvalidOperationException("Invalid attachment storage key.");
        }

        return storageKey.Replace('\\', '/').Trim();
    }

    private static string EncodeStorageKey(string storageKey) =>
        string.Join('/', storageKey.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));

    private static void ApplyAuthHeaders(HttpRequestMessage request, string serviceKey)
    {
        request.Headers.TryAddWithoutValidation("apikey", serviceKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceKey);
    }
}
