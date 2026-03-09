using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.IntegrationTests;

public sealed class CanonicalStoreIntegrationTests : IDisposable
{
    private readonly string _tempDirectoryPath = Path.Combine(Path.GetTempPath(), "WhatsappSharp.CanonicalStore.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CanonicalStore_PersistsAndQueriesCanonicalEntities()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var store = CreateStore();
        await store.InitializeAsync(CancellationToken.None);

        await store.UpsertAsync(
            new DeviceSession("device-1", string.Empty, DateTimeOffset.Parse("2026-03-06T10:00:00+00:00"), null, DateTimeOffset.Parse("2026-03-06T10:01:00+00:00"), DeviceSessionStatus.Authenticated),
            CancellationToken.None);
        await store.UpsertAsync(
            new ChatRecord("chat-1", "Alpha", false, null, null, null, DateTimeOffset.UtcNow),
            CancellationToken.None);
        await store.UpsertAsync(
            new ChatRecord("chat-1", "Alpha Updated", false, "m-2", "Newest", DateTimeOffset.Parse("2026-03-06T10:05:00+00:00"), DateTimeOffset.UtcNow),
            CancellationToken.None);
        await store.UpsertAsync(new ContactRecord("contact-1", "Alice", DateTimeOffset.UtcNow), CancellationToken.None);
        await store.UpsertGroupChatAsync(new GroupChatRecord("group-1", "Launch Team", DateTimeOffset.UtcNow), CancellationToken.None);
        await store.UpsertParticipantAsync(new GroupParticipantRecord("group-1", "contact-1", "Alice", DateTimeOffset.UtcNow), CancellationToken.None);
        await store.UpsertAsync(
            new MessageRecord("chat-1", "m-1", "Hello", DateTimeOffset.Parse("2026-03-06T10:04:00+00:00"), false, null, "media-1", DateTimeOffset.UtcNow),
            CancellationToken.None);
        await store.UpsertAsync(
            new MediaItemRecord("media-1", "chat-1", "m-1", "image", "pic.jpg", "https://example/media", 128, null, "MetadataOnly", DateTimeOffset.UtcNow, null),
            CancellationToken.None);
        await store.UpsertAsync(
            new SyncCheckpointRecord("initial.overall", "complete", "Completed", 1, DateTimeOffset.UtcNow),
            CancellationToken.None);
        await ((IAuditTrailRepository)store).AppendAsync(
            new AuditEntry(AuditAction.SendMessageSucceeded, "chat-1", DateTimeOffset.UtcNow, "Sent"),
            CancellationToken.None);
        await ((ILifecycleEventRepository)store).AppendAsync(
            new LifecycleEventRecord(0, LifecycleState.Starting, LifecycleState.Ready, DateTimeOffset.UtcNow, "Completed"),
            CancellationToken.None);

        var storedSession = await store.GetSessionMetadataAsync("device-1", CancellationToken.None);
        var chats = await store.ListChatsAsync(10, CancellationToken.None);
        var messages = await store.ListMessagesByChatAsync("chat-1", 10, CancellationToken.None);
        var checkpoints = await store.ListCheckpointsAsync(CancellationToken.None);
        var audits = await store.ListAuditEntriesAsync(CancellationToken.None);
        var lifecycleEvents = await store.ListLifecycleEventsAsync(CancellationToken.None);

        Assert.NotNull(storedSession);
        Assert.Equal(DeviceSessionStatus.Authenticated, storedSession.Status);
        Assert.Single(chats);
        Assert.Equal("Alpha Updated", chats[0].DisplayName);
        Assert.Equal("m-1", messages[0].MessageId);
        Assert.Single(checkpoints);
        Assert.Single(audits);
        Assert.Single(lifecycleEvents);
        Assert.True(File.Exists(GetDatabasePath()));
    }

    [Fact]
    public async Task InitialSyncCoordinator_WritesBoundedDataAndTransitionsReady()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var store = CreateStore();
        await store.InitializeAsync(CancellationToken.None);

        var sessionRepository = new StubSessionRepository();
        var authAdapter = new InMemoryWhatsappAuthAdapter(sessionRepository, TimeProvider.System);
        var syncAdapter = new InMemoryWhatsappSyncAdapter();
        syncAdapter.Chats.Add(new WhatsappChatSnapshot("chat-1", "Alpha", false, null));
        syncAdapter.Chats.Add(new WhatsappChatSnapshot("group-1", "Launch Team", true, null));
        syncAdapter.Contacts.Add(new WhatsappContactSnapshot("contact-1", "Alice"));
        syncAdapter.Contacts.Add(new WhatsappContactSnapshot("contact-2", "Bob"));
        syncAdapter.GroupParticipants.Add(new WhatsappGroupParticipantSnapshot("group-1", "contact-1", "Alice"));
        syncAdapter.GroupParticipants.Add(new WhatsappGroupParticipantSnapshot("group-1", "contact-2", "Bob"));
        syncAdapter.Messages.Add(new WhatsappMessageSnapshot("chat-1", "m-1", "One", DateTimeOffset.Parse("2026-03-06T09:00:00+00:00"), false));
        syncAdapter.Messages.Add(new WhatsappMessageSnapshot("chat-1", "m-2", "Two", DateTimeOffset.Parse("2026-03-06T09:01:00+00:00"), false));
        syncAdapter.Messages.Add(new WhatsappMessageSnapshot("chat-1", "m-3", "Three", DateTimeOffset.Parse("2026-03-06T09:02:00+00:00"), false));
        syncAdapter.Messages.Add(new WhatsappMessageSnapshot(
            "group-1",
            "m-4",
            "Image",
            DateTimeOffset.Parse("2026-03-06T09:03:00+00:00"),
            false,
            new WhatsappMediaSnapshot("media-2", "image", "photo.png", "https://example/photo.png", 256)));

        var lifecycleStateStore = new InMemoryLifecycleStateStore();
        lifecycleStateStore.TransitionTo(LifecycleState.SyncingInitialData, DateTimeOffset.UtcNow, "Test setup");
        var lifecycleEvents = new InMemoryLifecycleEventRepository();

        var coordinator = new InitialSyncCoordinator(
            authAdapter,
            syncAdapter,
            store,
            store,
            store,
            store,
            store,
            store,
            lifecycleStateStore,
            new LifecycleTransitionService(
                lifecycleStateStore,
                lifecycleEvents,
                TimeProvider.System,
                NullLogger<LifecycleTransitionService>.Instance),
            TimeProvider.System,
            Options.Create(new InitialSyncOptions { MessagesPerChatLimit = 2 }),
            NullLogger<InitialSyncCoordinator>.Instance);

        var result = await coordinator.RunAsync(CancellationToken.None);
        var chats = await store.ListChatsAsync(10, CancellationToken.None);
        var messages = await store.ListMessagesByChatAsync("chat-1", 10, CancellationToken.None);
        var syncStatus = await new SyncStatusReadService(store).GetStatusAsync(CancellationToken.None);

        Assert.True(authAdapter.IsConnected);
        Assert.Equal(LifecycleState.Ready, lifecycleStateStore.CurrentState);
        Assert.Equal(2, result.ChatCount);
        Assert.Equal(2, result.ContactCount);
        Assert.Equal(2, result.GroupParticipantCount);
        Assert.Equal(3, result.MessageCount);
        Assert.Equal(1, result.MediaMetadataCount);
        Assert.Equal(5, result.CheckpointCount);
        Assert.Equal(2, chats.Count);
        Assert.Equal(2, messages.Count);
        Assert.Equal("Completed", syncStatus.State);
    }

    [Fact]
    public async Task RealtimeEventIngestion_PersistsInboundUpdatesChatAndHandlesInvalidationIdempotently()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var store = CreateStore();
        await store.InitializeAsync(CancellationToken.None);
        await store.UpsertAsync(new ChatRecord("chat-1", "Alpha", false, null, null, null, DateTimeOffset.UtcNow), CancellationToken.None);

        var eventStreamAdapter = new InMemoryWhatsappEventStreamAdapter();
        var authAdapter = new InMemoryWhatsappAuthAdapter(new StubSessionRepository(), TimeProvider.System);
        await authAdapter.ConnectAsync(CancellationToken.None);
        var lifecycleStateStore = new InMemoryLifecycleStateStore();
        lifecycleStateStore.TransitionTo(LifecycleState.Ready, DateTimeOffset.UtcNow, "Test setup");
        var lifecycleEvents = new InMemoryLifecycleEventRepository();
        var sessionRepository = new StubSessionRepository();

        var service = new RealtimeEventIngestionService(
            eventStreamAdapter,
            store,
            store,
            store,
            store,
            lifecycleStateStore,
            new LifecycleTransitionService(
                lifecycleStateStore,
                lifecycleEvents,
                TimeProvider.System,
                NullLogger<LifecycleTransitionService>.Instance),
            authAdapter,
            sessionRepository,
            TimeProvider.System,
            NullLogger<RealtimeEventIngestionService>.Instance);

        var inboundEvent = new InboundMessageEvent(
            "event-1",
            DateTimeOffset.Parse("2026-03-06T11:00:00+00:00"),
            new WhatsappMessageSnapshot("chat-1", "m-1", "Hello from inbound", DateTimeOffset.Parse("2026-03-06T11:00:00+00:00"), false));

        var firstProcessed = await service.ProcessEventAsync(inboundEvent, CancellationToken.None);
        var secondProcessed = await service.ProcessEventAsync(inboundEvent, CancellationToken.None);
        await service.ProcessEventAsync(
            new SessionInvalidatedEvent("event-2", DateTimeOffset.UtcNow, "Session expired"),
            CancellationToken.None);

        var chats = await store.ListChatsAsync(10, CancellationToken.None);
        var messages = await store.ListMessagesByChatAsync("chat-1", 10, CancellationToken.None);

        Assert.True(firstProcessed);
        Assert.False(secondProcessed);
        Assert.Single(messages);
        Assert.Equal("Hello from inbound", chats[0].LastMessagePreview);
        Assert.Equal(LifecycleState.ReauthRequired, lifecycleStateStore.CurrentState);
        Assert.False(authAdapter.IsConnected);
        Assert.True(sessionRepository.DeleteCalled);
    }

    [Fact]
    public async Task ReadServices_ReturnDatabaseBackedModels()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var store = CreateStore();
        await store.InitializeAsync(CancellationToken.None);
        await store.UpsertAsync(
            new ChatRecord("chat-1", "Alpha", false, "m-1", "Hello", DateTimeOffset.Parse("2026-03-06T10:00:00+00:00"), DateTimeOffset.UtcNow),
            CancellationToken.None);
        await store.UpsertAsync(
            new MessageRecord("chat-1", "m-1", "Hello", DateTimeOffset.Parse("2026-03-06T10:00:00+00:00"), false, null, null, DateTimeOffset.UtcNow),
            CancellationToken.None);
        await store.UpsertAsync(
            new SyncCheckpointRecord("initial.overall", "complete", "Completed", 1, DateTimeOffset.UtcNow),
            CancellationToken.None);

        var chatReadService = new ChatReadService(store);
        var messageReadService = new MessageReadService(store);
        var syncStatusReadService = new SyncStatusReadService(store);

        var chats = await chatReadService.ListChatsAsync(10, CancellationToken.None);
        var messages = await messageReadService.ListMessagesAsync("chat-1", 10, CancellationToken.None);
        var syncStatus = await syncStatusReadService.GetStatusAsync(CancellationToken.None);

        Assert.Single(chats);
        Assert.Single(messages);
        Assert.Equal("Completed", syncStatus.State);
        Assert.Single(syncStatus.Checkpoints);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        if (Directory.Exists(_tempDirectoryPath))
        {
            try
            {
                Directory.Delete(_tempDirectoryPath, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private SqliteCanonicalStore CreateStore() =>
        new(Options.Create(new CanonicalStoreOptions { FilePath = GetDatabasePath() }));

    private string GetDatabasePath() => Path.Combine(_tempDirectoryPath, "whatsappsharp.db");

    private sealed class StubSessionRepository : ISessionRepository
    {
        public bool DeleteCalled { get; private set; }

        public ValueTask SaveAsync(DeviceSession session, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask<SessionLoadResult> LoadAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(SessionLoadResult.NotFound());

        public ValueTask DeleteAsync(CancellationToken cancellationToken)
        {
            DeleteCalled = true;
            return ValueTask.CompletedTask;
        }
    }
}
