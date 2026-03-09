using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class MediaDownloadService(
    IMediaItemRepository mediaItemRepository,
    IMediaContentFetcher mediaContentFetcher,
    IOptions<MediaCacheOptions> options,
    TimeProvider timeProvider)
{
    public async ValueTask<MediaDownloadResult> DownloadAsync(string mediaItemId, CancellationToken cancellationToken)
    {
        var mediaItem = await mediaItemRepository.GetMediaItemAsync(mediaItemId, cancellationToken);

        if (mediaItem is null)
        {
            throw new InvalidOperationException($"Media item '{mediaItemId}' was not found.");
        }

        if (!string.IsNullOrWhiteSpace(mediaItem.LocalPath) && File.Exists(mediaItem.LocalPath))
        {
            var cachedFile = new FileInfo(mediaItem.LocalPath);
            return new MediaDownloadResult(mediaItemId, mediaItem.LocalPath, true, cachedFile.Length);
        }

        if (string.IsNullOrWhiteSpace(mediaItem.ContentUrl))
        {
            throw new InvalidOperationException($"Media item '{mediaItemId}' does not have a downloadable content URL.");
        }

        try
        {
            var fetchResult = await mediaContentFetcher.FetchAsync(mediaItem, cancellationToken);
            var cacheDirectoryPath = ResolveDirectoryPath(options.Value.CacheDirectoryPath);
            Directory.CreateDirectory(cacheDirectoryPath);

            var extension = ResolveExtension(mediaItem, fetchResult.FileExtension);
            var localPath = Path.Combine(cacheDirectoryPath, $"{mediaItem.MediaItemId}{extension}");
            await File.WriteAllBytesAsync(localPath, fetchResult.Content, cancellationToken);

            var downloadedMediaItem = mediaItem with
            {
                LocalPath = localPath,
                DownloadStatus = "Downloaded",
                ByteLength = fetchResult.Content.LongLength,
                DownloadedAtUtc = timeProvider.GetUtcNow()
            };

            await mediaItemRepository.UpsertAsync(downloadedMediaItem, cancellationToken);

            return new MediaDownloadResult(mediaItem.MediaItemId, localPath, false, fetchResult.Content.LongLength);
        }
        catch
        {
            await mediaItemRepository.UpsertAsync(
                mediaItem with
                {
                    DownloadStatus = "Failed",
                    DownloadedAtUtc = timeProvider.GetUtcNow()
                },
                cancellationToken);
            throw;
        }
    }

    private static string ResolveDirectoryPath(string configuredPath) =>
        Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredPath));

    private static string ResolveExtension(MediaItemRecord mediaItem, string? fetchExtension)
    {
        if (!string.IsNullOrWhiteSpace(fetchExtension))
        {
            return fetchExtension.StartsWith(".", StringComparison.Ordinal) ? fetchExtension : $".{fetchExtension}";
        }

        var fileNameExtension = Path.GetExtension(mediaItem.FileName);

        if (!string.IsNullOrWhiteSpace(fileNameExtension))
        {
            return fileNameExtension;
        }

        var contentUrlExtension = Path.GetExtension(mediaItem.ContentUrl);
        return string.IsNullOrWhiteSpace(contentUrlExtension) ? ".bin" : contentUrlExtension;
    }
}
