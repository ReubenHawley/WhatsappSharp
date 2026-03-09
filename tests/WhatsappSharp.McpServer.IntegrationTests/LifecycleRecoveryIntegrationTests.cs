using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.IntegrationTests;

public sealed class LifecycleRecoveryIntegrationTests : IDisposable
{
    private readonly string _tempDirectoryPath = Path.Combine(Path.GetTempPath(), "WhatsappSharp.LifecycleRecovery.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task FirstRun_Pairing_Sync_TransitionsToReady_AndPersistsSideEffects()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        using var scenario = CreateScenario("first-run");
        await scenario.Store.InitializeAsync(CancellationToken.None);
        SeedSyncData(scenario.SyncAdapter);

        var startupState = await scenario.StartupCoordinator.StartAsync(CancellationToken.None);
        var qrPayload = await scenario.PairingCoordinator.GetPairingCodeAsync(CancellationToken.None);
        scenario.AuthAdapter.CompletePairing(
            new LinkedDeviceSession(
                "device-1",
                "session-material",
                DateTimeOffset.Parse("2026-03-09T08:00:00+00:00")));

        var pairingState = await scenario.PairingCoordinator.CompletePairingAsync(CancellationToken.None);
        var syncResult = await scenario.InitialSyncCoordinator.RunAsync(CancellationToken.None);
        var lifecycleEvents = await scenario.Store.ListLifecycleEventsAsync(CancellationToken.None);
        var syncStatus = await scenario.SyncStatusReadService.GetStatusAsync(CancellationToken.None);
        var restoredSession = await scenario.SessionRepository.LoadAsync(CancellationToken.None);

        Assert.Equal(LifecycleState.PairingRequired, startupState);
        Assert.Equal(LifecycleState.SyncingInitialData, pairingState);
        Assert.Equal(LifecycleState.Ready, scenario.LifecycleStateStore.CurrentState);
        Assert.Equal("pairing-1", qrPayload.Payload);
        Assert.Equal(3, syncResult.MessageCount);
        Assert.NotNull(restoredSession.Session);
        Assert.Equal(DeviceSessionStatus.Authenticated, restoredSession.Session.Status);
        Assert.Equal("Completed", syncStatus.State);
        Assert.Contains(lifecycleEvents, entry => entry.CurrentState == LifecycleState.PairingRequired);
        Assert.Contains(lifecycleEvents, entry => entry.CurrentState == LifecycleState.QrCodeAvailable);
        Assert.Contains(lifecycleEvents, entry => entry.CurrentState == LifecycleState.SyncingInitialData);
        Assert.Contains(lifecycleEvents, entry => entry.CurrentState == LifecycleState.Ready);
        Assert.True(File.Exists(scenario.SessionFilePath));
        Assert.False(File.Exists(scenario.PairingFilePath));
    }

    [Fact]
    public async Task Restart_Restore_Sync_TransitionsToReady_AndMarksSessionRestored()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        await SeedPersistedSessionAsync("restart");

        using var restartScenario = CreateScenario("restart");
        await restartScenario.Store.InitializeAsync(CancellationToken.None);
        SeedSyncData(restartScenario.SyncAdapter);

        var startupState = await restartScenario.StartupCoordinator.StartAsync(CancellationToken.None);
        var syncResult = await restartScenario.InitialSyncCoordinator.RunAsync(CancellationToken.None);
        var restoredSession = await restartScenario.SessionRepository.LoadAsync(CancellationToken.None);
        var lifecycleEvents = await restartScenario.Store.ListLifecycleEventsAsync(CancellationToken.None);

        Assert.Equal(LifecycleState.RestoringSession, startupState);
        Assert.Equal(LifecycleState.Ready, restartScenario.LifecycleStateStore.CurrentState);
        Assert.Equal(3, syncResult.MessageCount);
        Assert.NotNull(restoredSession.Session);
        Assert.Equal(DeviceSessionStatus.Restored, restoredSession.Session.Status);
        Assert.NotNull(restoredSession.Session.RestoredAtUtc);
        Assert.Contains(lifecycleEvents, entry => entry.CurrentState == LifecycleState.RestoringSession);
        Assert.Contains(lifecycleEvents, entry => entry.CurrentState == LifecycleState.SyncingInitialData);
        Assert.Contains(lifecycleEvents, entry => entry.CurrentState == LifecycleState.Ready);
    }

    [Fact]
    public async Task InvalidStoredSession_TransitionsToReauthRequired()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var sessionFilePath = GetSessionFilePath("invalid");
        Directory.CreateDirectory(Path.GetDirectoryName(sessionFilePath)!);
        await File.WriteAllTextAsync(sessionFilePath, "{invalid-json", CancellationToken.None);

        using var scenario = CreateScenario("invalid");
        await scenario.Store.InitializeAsync(CancellationToken.None);

        var startupState = await scenario.StartupCoordinator.StartAsync(CancellationToken.None);
        var lifecycleEvents = await scenario.Store.ListLifecycleEventsAsync(CancellationToken.None);

        Assert.Equal(LifecycleState.ReauthRequired, startupState);
        Assert.Equal(LifecycleState.ReauthRequired, scenario.LifecycleStateStore.CurrentState);
        Assert.Contains(lifecycleEvents, entry => entry.CurrentState == LifecycleState.ReauthRequired);
    }

    [Fact]
    public async Task LiveDisconnect_TransitionsThroughRecoveryPath()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        await SeedPersistedSessionAsync("recovery");

        using var scenario = CreateScenario("recovery");
        await scenario.Store.InitializeAsync(CancellationToken.None);
        await scenario.AuthAdapter.ConnectAsync(CancellationToken.None);
        await scenario.LifecycleTransitions.TransitionAsync(LifecycleState.Ready, "Test setup", CancellationToken.None);

        await scenario.RealtimeEventIngestionService.ProcessEventAsync(
            new ConnectionStateChangedEvent("event-1", DateTimeOffset.UtcNow, false),
            CancellationToken.None);
        await scenario.RealtimeEventIngestionService.ProcessEventAsync(
            new ConnectionStateChangedEvent("event-2", DateTimeOffset.UtcNow, true),
            CancellationToken.None);

        var checkpoints = await scenario.Store.ListCheckpointsAsync(CancellationToken.None);
        var lifecycleEvents = await scenario.Store.ListLifecycleEventsAsync(CancellationToken.None);

        Assert.True(scenario.AuthAdapter.IsConnected);
        Assert.Equal(LifecycleState.Ready, scenario.LifecycleStateStore.CurrentState);
        Assert.Contains(lifecycleEvents, entry => entry.CurrentState == LifecycleState.RestoringSession);
        Assert.Equal("connected", checkpoints.Single(checkpoint => checkpoint.Scope == "realtime.connection").Cursor);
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

    private async Task SeedPersistedSessionAsync(string scenarioName)
    {
        using var scenario = CreateScenario(scenarioName);
        await scenario.Store.InitializeAsync(CancellationToken.None);
        await scenario.SessionRepository.SaveAsync(
            new DeviceSession(
                "device-1",
                "session-material",
                DateTimeOffset.Parse("2026-03-09T07:00:00+00:00"),
                null,
                DateTimeOffset.Parse("2026-03-09T07:01:00+00:00"),
                DeviceSessionStatus.Authenticated),
            CancellationToken.None);
    }

    private ScenarioContext CreateScenario(string scenarioName)
    {
        var store = new SqliteCanonicalStore(Options.Create(new CanonicalStoreOptions { FilePath = GetDatabasePath(scenarioName) }));
        var lifecycleStateStore = new InMemoryLifecycleStateStore();
        var lifecycleTransitions = new LifecycleTransitionService(
            lifecycleStateStore,
            store,
            TimeProvider.System,
            NullLogger<LifecycleTransitionService>.Instance);
        var fileSessionRepository = new FileSessionRepository(
            Options.Create(new SessionStorageOptions { FilePath = GetSessionFilePath(scenarioName) }),
            new PassthroughSessionSecretProtector());
        var sessionRepository = new CompositeSessionRepository(fileSessionRepository, store);
        var authAdapter = new InMemoryWhatsappAuthAdapter(sessionRepository, TimeProvider.System);
        var syncAdapter = new InMemoryWhatsappSyncAdapter();
        var eventStreamAdapter = new InMemoryWhatsappEventStreamAdapter();
        var pairingStore = new FilePairingQrPresentationStore(
            Options.Create(new PairingPresentationOptions { FilePath = GetPairingFilePath(scenarioName) }));

        return new ScenarioContext(
            store,
            sessionRepository,
            authAdapter,
            syncAdapter,
            lifecycleStateStore,
            lifecycleTransitions,
            GetSessionFilePath(scenarioName),
            GetPairingFilePath(scenarioName),
            new StartupLifecycleCoordinator(
                lifecycleStateStore,
                lifecycleTransitions,
                sessionRepository,
                TimeProvider.System),
            new PairingCoordinator(
                authAdapter,
                lifecycleStateStore,
                lifecycleTransitions,
                sessionRepository,
                pairingStore,
                TimeProvider.System,
                NullLogger<PairingCoordinator>.Instance),
            new InitialSyncCoordinator(
                authAdapter,
                syncAdapter,
                store,
                store,
                store,
                store,
                store,
                store,
                lifecycleStateStore,
                lifecycleTransitions,
                TimeProvider.System,
                Options.Create(new InitialSyncOptions { MessagesPerChatLimit = 10 }),
                NullLogger<InitialSyncCoordinator>.Instance),
            new RealtimeEventIngestionService(
                eventStreamAdapter,
                store,
                store,
                store,
                store,
                lifecycleStateStore,
                lifecycleTransitions,
                authAdapter,
                sessionRepository,
                TimeProvider.System,
                NullLogger<RealtimeEventIngestionService>.Instance),
            new SyncStatusReadService(store));
    }

    private static void SeedSyncData(InMemoryWhatsappSyncAdapter syncAdapter)
    {
        syncAdapter.Chats.Add(new WhatsappChatSnapshot("chat-1", "Alpha", false, DateTimeOffset.Parse("2026-03-09T08:05:00+00:00")));
        syncAdapter.Chats.Add(new WhatsappChatSnapshot("group-1", "Launch Team", true, DateTimeOffset.Parse("2026-03-09T08:06:00+00:00")));
        syncAdapter.Contacts.Add(new WhatsappContactSnapshot("contact-1", "Alice"));
        syncAdapter.Contacts.Add(new WhatsappContactSnapshot("contact-2", "Bob"));
        syncAdapter.GroupParticipants.Add(new WhatsappGroupParticipantSnapshot("group-1", "contact-1", "Alice"));
        syncAdapter.GroupParticipants.Add(new WhatsappGroupParticipantSnapshot("group-1", "contact-2", "Bob"));
        syncAdapter.Messages.Add(new WhatsappMessageSnapshot("chat-1", "m-1", "One", DateTimeOffset.Parse("2026-03-09T08:00:00+00:00"), false));
        syncAdapter.Messages.Add(new WhatsappMessageSnapshot("chat-1", "m-2", "Two", DateTimeOffset.Parse("2026-03-09T08:01:00+00:00"), false));
        syncAdapter.Messages.Add(new WhatsappMessageSnapshot(
            "group-1",
            "m-3",
            "Image",
            DateTimeOffset.Parse("2026-03-09T08:02:00+00:00"),
            false,
            new WhatsappMediaSnapshot("media-1", "image", "photo.png", "https://example/photo.png", 128)));
    }

    private string GetDatabasePath(string scenarioName) => Path.Combine(_tempDirectoryPath, scenarioName, "whatsappsharp.db");

    private string GetSessionFilePath(string scenarioName) => Path.Combine(_tempDirectoryPath, scenarioName, "device-session.json");

    private string GetPairingFilePath(string scenarioName) => Path.Combine(_tempDirectoryPath, scenarioName, "current-pairing-qr.json");

    private sealed record ScenarioContext(
        SqliteCanonicalStore Store,
        CompositeSessionRepository SessionRepository,
        InMemoryWhatsappAuthAdapter AuthAdapter,
        InMemoryWhatsappSyncAdapter SyncAdapter,
        InMemoryLifecycleStateStore LifecycleStateStore,
        LifecycleTransitionService LifecycleTransitions,
        string SessionFilePath,
        string PairingFilePath,
        StartupLifecycleCoordinator StartupCoordinator,
        PairingCoordinator PairingCoordinator,
        InitialSyncCoordinator InitialSyncCoordinator,
        RealtimeEventIngestionService RealtimeEventIngestionService,
        SyncStatusReadService SyncStatusReadService) : IDisposable
    {
        public void Dispose()
        {
        }
    }

    private sealed class PassthroughSessionSecretProtector : ISessionSecretProtector
    {
        public string Protect(string plaintext) => $"wrapped::{plaintext}";

        public SecretUnprotectResult TryUnprotect(string protectedPayload) =>
            protectedPayload.StartsWith("wrapped::", StringComparison.Ordinal)
                ? SecretUnprotectResult.Success(protectedPayload["wrapped::".Length..])
                : SecretUnprotectResult.Failure("Unexpected payload prefix.");
    }
}
