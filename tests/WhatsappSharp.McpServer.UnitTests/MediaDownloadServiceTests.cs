using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.UnitTests;

public sealed class MediaDownloadServiceTests : IDisposable
{
    private readonly string _tempDirectoryPath = Path.Combine(Path.GetTempPath(), "WhatsappSharp.MediaDownload.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task DownloadAsync_DownloadsAndCachesMedia()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var repository = new InMemoryMediaItemRepository(
            new MediaItemRecord("media-1", "chat-1", "msg-1", "image", "photo.png", "https://example/photo.png", 4, null, "MetadataOnly", DateTimeOffset.UtcNow, null));
        var sut = CreateService(repository, new StubMediaContentFetcher(new byte[] { 1, 2, 3, 4 }, ".png"));

        var result = await sut.DownloadAsync("media-1", CancellationToken.None);
        var stored = await repository.GetMediaItemAsync("media-1", CancellationToken.None);

        Assert.False(result.FromCache);
        Assert.True(File.Exists(result.LocalPath));
        Assert.NotNull(stored);
        Assert.Equal("Downloaded", stored.DownloadStatus);
        Assert.Equal(result.LocalPath, stored.LocalPath);
    }

    [Fact]
    public async Task DownloadAsync_WhenAlreadyCached_ReturnsExistingFile()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var cachedPath = Path.Combine(_tempDirectoryPath, "media-1.bin");
        await File.WriteAllBytesAsync(cachedPath, new byte[] { 1, 2, 3 }, CancellationToken.None);
        var repository = new InMemoryMediaItemRepository(
            new MediaItemRecord("media-1", "chat-1", "msg-1", "image", "photo.png", "https://example/photo.png", 3, cachedPath, "Downloaded", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        var sut = CreateService(repository, new StubMediaContentFetcher([9], ".bin"));

        var result = await sut.DownloadAsync("media-1", CancellationToken.None);

        Assert.True(result.FromCache);
        Assert.Equal(cachedPath, result.LocalPath);
        Assert.Equal(3, result.ByteLength);
    }

    [Fact]
    public async Task DownloadAsync_WhenFetchFails_MarksFailure()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var repository = new InMemoryMediaItemRepository(
            new MediaItemRecord("media-1", "chat-1", "msg-1", "image", "photo.png", "https://example/photo.png", 4, null, "MetadataOnly", DateTimeOffset.UtcNow, null));
        var sut = CreateService(repository, new ThrowingMediaContentFetcher());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.DownloadAsync("media-1", CancellationToken.None).AsTask());
        var stored = await repository.GetMediaItemAsync("media-1", CancellationToken.None);

        Assert.Equal("Failed to download media content.", exception.Message);
        Assert.NotNull(stored);
        Assert.Equal("Failed", stored.DownloadStatus);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectoryPath))
        {
            Directory.Delete(_tempDirectoryPath, recursive: true);
        }
    }

    private MediaDownloadService CreateService(IMediaItemRepository repository, IMediaContentFetcher fetcher) =>
        new(
            repository,
            fetcher,
            Options.Create(new MediaCacheOptions { CacheDirectoryPath = _tempDirectoryPath }),
            TimeProvider.System);

    private sealed class InMemoryMediaItemRepository(MediaItemRecord mediaItem) : IMediaItemRepository
    {
        private MediaItemRecord? _current = mediaItem;

        public ValueTask UpsertAsync(MediaItemRecord mediaItem, CancellationToken cancellationToken)
        {
            _current = mediaItem;
            return ValueTask.CompletedTask;
        }

        public ValueTask<MediaItemRecord?> GetMediaItemAsync(string mediaItemId, CancellationToken cancellationToken) =>
            ValueTask.FromResult(_current?.MediaItemId == mediaItemId ? _current : null);
    }

    private sealed class StubMediaContentFetcher(byte[] content, string extension) : IMediaContentFetcher
    {
        public ValueTask<MediaContentFetchResult> FetchAsync(MediaItemRecord mediaItem, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new MediaContentFetchResult(content, extension));
    }

    private sealed class ThrowingMediaContentFetcher : IMediaContentFetcher
    {
        public ValueTask<MediaContentFetchResult> FetchAsync(MediaItemRecord mediaItem, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Failed to download media content.");
    }
}
