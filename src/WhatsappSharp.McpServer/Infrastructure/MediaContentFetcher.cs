using System.Net.Http.Headers;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Infrastructure;

public sealed class HttpMediaContentFetcher : IMediaContentFetcher
{
    private readonly HttpClient _httpClient = new();

    public async ValueTask<MediaContentFetchResult> FetchAsync(MediaItemRecord mediaItem, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(mediaItem.ContentUrl, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Media download failed for '{mediaItem.MediaItemId}' with HTTP {(int)response.StatusCode}.");
        }

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return new MediaContentFetchResult(content, InferExtension(response.Content.Headers.ContentType));
    }

    private static string? InferExtension(MediaTypeHeaderValue? contentType) =>
        contentType?.MediaType switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/gif" => ".gif",
            "application/pdf" => ".pdf",
            "audio/mpeg" => ".mp3",
            _ => null
        };
}
