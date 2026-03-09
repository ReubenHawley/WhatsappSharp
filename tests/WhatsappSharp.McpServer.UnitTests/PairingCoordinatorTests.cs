using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.UnitTests;

public sealed class PairingCoordinatorTests : IDisposable
{
    private readonly string _tempDirectoryPath = Path.Combine(Path.GetTempPath(), "WhatsappSharp.PairingTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task GetPairingCodeAsync_WhenUnpaired_GeneratesAndPersistsPresentation()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var lifecycleStore = CreateLifecycleStore(LifecycleState.PairingRequired);
        var lifecycleEvents = new InMemoryLifecycleEventRepository();
        var repository = new InMemorySessionRepository();
        var authAdapter = new InMemoryWhatsappAuthAdapter(repository, TimeProvider.System);
        var presentationStore = CreatePresentationStore();
        var sut = CreateCoordinator(authAdapter, lifecycleStore, lifecycleEvents, repository, presentationStore);

        var payload = await sut.GetPairingCodeAsync(CancellationToken.None);

        Assert.Equal(LifecycleState.QrCodeAvailable, lifecycleStore.CurrentState);
        Assert.Equal(payload, presentationStore.Current);
        Assert.True(File.Exists(GetPresentationFilePath()));
    }

    [Fact]
    public async Task GetPairingCodeAsync_WhenQrExpired_RefreshesPayload()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var lifecycleStore = CreateLifecycleStore(LifecycleState.QrCodeAvailable);
        var lifecycleEvents = new InMemoryLifecycleEventRepository();
        var repository = new InMemorySessionRepository();
        var authAdapter = new InMemoryWhatsappAuthAdapter(repository, TimeProvider.System);
        var presentationStore = CreatePresentationStore();
        await presentationStore.PresentAsync(
            new PairingCodePayload("expired", DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddMinutes(-1)),
            CancellationToken.None);
        var sut = CreateCoordinator(authAdapter, lifecycleStore, lifecycleEvents, repository, presentationStore);

        var refreshedPayload = await sut.GetPairingCodeAsync(CancellationToken.None);

        Assert.NotEqual("expired", refreshedPayload.Payload);
        Assert.Equal(refreshedPayload, presentationStore.Current);
    }

    [Fact]
    public async Task CompletePairingAsync_PersistsSessionClearsQrAndTransitionsToSyncing()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var lifecycleStore = CreateLifecycleStore(LifecycleState.PairingRequired);
        var lifecycleEvents = new InMemoryLifecycleEventRepository();
        var repository = new InMemorySessionRepository();
        var authAdapter = new InMemoryWhatsappAuthAdapter(repository, TimeProvider.System);
        var presentationStore = CreatePresentationStore();
        var sut = CreateCoordinator(authAdapter, lifecycleStore, lifecycleEvents, repository, presentationStore);
        await sut.GetPairingCodeAsync(CancellationToken.None);

        authAdapter.CompletePairing(
            new LinkedDeviceSession(
                "linked-device",
                "encrypted-session-material-source",
                DateTimeOffset.Parse("2026-03-06T11:10:00+00:00")));

        var nextState = await sut.CompletePairingAsync(CancellationToken.None);
        var storedSession = await repository.LoadAsync(CancellationToken.None);

        Assert.Equal(LifecycleState.SyncingInitialData, nextState);
        Assert.Equal(LifecycleState.SyncingInitialData, lifecycleStore.CurrentState);
        Assert.Null(presentationStore.Current);
        Assert.False(File.Exists(GetPresentationFilePath()));
        Assert.NotNull(storedSession.Session);
        Assert.Equal("linked-device", storedSession.Session.SessionId);
        Assert.Equal(DeviceSessionStatus.Authenticated, storedSession.Session.Status);
    }

    [Fact]
    public async Task GetCurrentPairingCode_AfterSuccessfulPairing_IsNoLongerAvailable()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var lifecycleStore = CreateLifecycleStore(LifecycleState.PairingRequired);
        var lifecycleEvents = new InMemoryLifecycleEventRepository();
        var repository = new InMemorySessionRepository();
        var authAdapter = new InMemoryWhatsappAuthAdapter(repository, TimeProvider.System);
        var presentationStore = CreatePresentationStore();
        var sut = CreateCoordinator(authAdapter, lifecycleStore, lifecycleEvents, repository, presentationStore);
        await sut.GetPairingCodeAsync(CancellationToken.None);
        authAdapter.CompletePairing(new LinkedDeviceSession("linked-device", "session-material", DateTimeOffset.UtcNow));
        await sut.CompletePairingAsync(CancellationToken.None);

        var exception = Assert.Throws<InvalidOperationException>(() => sut.GetCurrentPairingCode());

        Assert.Equal("Pairing QR codes are only available while pairing. Current lifecycle state is SyncingInitialData.", exception.Message);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectoryPath))
        {
            Directory.Delete(_tempDirectoryPath, recursive: true);
        }
    }

    private FilePairingQrPresentationStore CreatePresentationStore() =>
        new(Options.Create(new PairingPresentationOptions { FilePath = GetPresentationFilePath() }));

    private static PairingCoordinator CreateCoordinator(
        InMemoryWhatsappAuthAdapter authAdapter,
        InMemoryLifecycleStateStore lifecycleStore,
        InMemoryLifecycleEventRepository lifecycleEvents,
        ISessionRepository repository,
        FilePairingQrPresentationStore presentationStore) =>
        new(
            authAdapter,
            lifecycleStore,
            new LifecycleTransitionService(
                lifecycleStore,
                lifecycleEvents,
                TimeProvider.System,
                NullLogger<LifecycleTransitionService>.Instance),
            repository,
            presentationStore,
            TimeProvider.System,
            NullLogger<PairingCoordinator>.Instance);

    private InMemoryLifecycleStateStore CreateLifecycleStore(LifecycleState initialState)
    {
        var lifecycleStore = new InMemoryLifecycleStateStore();

        if (initialState != LifecycleState.Uninitialized)
        {
            lifecycleStore.TransitionTo(initialState, DateTimeOffset.UtcNow, "Test setup");
        }

        return lifecycleStore;
    }

    private string GetPresentationFilePath() => Path.Combine(_tempDirectoryPath, "pairing-qr.json");

    private sealed class InMemorySessionRepository : ISessionRepository
    {
        private DeviceSession? _session;

        public ValueTask SaveAsync(DeviceSession session, CancellationToken cancellationToken)
        {
            _session = session;
            return ValueTask.CompletedTask;
        }

        public ValueTask<SessionLoadResult> LoadAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(_session is null ? SessionLoadResult.NotFound() : SessionLoadResult.Found(_session));

        public ValueTask DeleteAsync(CancellationToken cancellationToken)
        {
            _session = null;
            return ValueTask.CompletedTask;
        }
    }
}
