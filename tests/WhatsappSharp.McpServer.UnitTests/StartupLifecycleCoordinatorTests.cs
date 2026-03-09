using Microsoft.Extensions.Logging.Abstractions;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.UnitTests;

public sealed class StartupLifecycleCoordinatorTests
{
    [Fact]
    public async Task StartAsync_WhenNoPersistedSession_TransitionsToPairingRequired()
    {
        var lifecycleStateStore = new InMemoryLifecycleStateStore();
        var lifecycleEvents = new InMemoryLifecycleEventRepository();
        var sut = new StartupLifecycleCoordinator(
            lifecycleStateStore,
            new LifecycleTransitionService(
                lifecycleStateStore,
                lifecycleEvents,
                TimeProvider.System,
                NullLogger<LifecycleTransitionService>.Instance),
            new StubSessionRepository(SessionLoadResult.NotFound()),
            TimeProvider.System);

        var result = await sut.StartAsync(CancellationToken.None);

        Assert.Equal(LifecycleState.PairingRequired, result);
        Assert.Equal(LifecycleState.PairingRequired, lifecycleStateStore.CurrentState);
        Assert.Collection(
            lifecycleStateStore.Transitions,
            transition =>
            {
                Assert.Equal(LifecycleState.Uninitialized, transition.PreviousState);
                Assert.Equal(LifecycleState.Starting, transition.CurrentState);
            },
            transition =>
            {
                Assert.Equal(LifecycleState.Starting, transition.PreviousState);
                Assert.Equal(LifecycleState.PairingRequired, transition.CurrentState);
            });
    }

    [Fact]
    public async Task StartAsync_WhenPersistedSessionExists_TransitionsToRestoringSession()
    {
        var lifecycleStateStore = new InMemoryLifecycleStateStore();
        var lifecycleEvents = new InMemoryLifecycleEventRepository();
        var sessionRepository = new StubSessionRepository(
            SessionLoadResult.Found(
                new DeviceSession(
                    "device-1",
                    "session-material",
                    DateTimeOffset.Parse("2026-03-06T10:00:00+00:00"),
                    null,
                    DateTimeOffset.Parse("2026-03-06T10:01:00+00:00"),
                    DeviceSessionStatus.Authenticated)));
        var sut = new StartupLifecycleCoordinator(
            lifecycleStateStore,
            new LifecycleTransitionService(
                lifecycleStateStore,
                lifecycleEvents,
                TimeProvider.System,
                NullLogger<LifecycleTransitionService>.Instance),
            sessionRepository,
            TimeProvider.System);

        var result = await sut.StartAsync(CancellationToken.None);

        Assert.Equal(LifecycleState.RestoringSession, result);
        Assert.Equal(LifecycleState.RestoringSession, lifecycleStateStore.CurrentState);
        Assert.NotNull(sessionRepository.SavedSession);
        Assert.Equal(DeviceSessionStatus.Restored, sessionRepository.SavedSession.Status);
        Assert.NotNull(sessionRepository.SavedSession.RestoredAtUtc);
        Assert.Collection(
            lifecycleStateStore.Transitions,
            transition => Assert.Equal(LifecycleState.Starting, transition.CurrentState),
            transition => Assert.Equal(LifecycleState.RestoringSession, transition.CurrentState));
    }

    [Fact]
    public async Task StartAsync_WhenStoredSessionIsInvalid_TransitionsToReauthRequired()
    {
        var lifecycleStateStore = new InMemoryLifecycleStateStore();
        var lifecycleEvents = new InMemoryLifecycleEventRepository();
        var sut = new StartupLifecycleCoordinator(
            lifecycleStateStore,
            new LifecycleTransitionService(
                lifecycleStateStore,
                lifecycleEvents,
                TimeProvider.System,
                NullLogger<LifecycleTransitionService>.Instance),
            new StubSessionRepository(SessionLoadResult.Invalid("Stored session payload could not be decrypted.")),
            TimeProvider.System);

        var result = await sut.StartAsync(CancellationToken.None);

        Assert.Equal(LifecycleState.ReauthRequired, result);
        Assert.Equal(LifecycleState.ReauthRequired, lifecycleStateStore.CurrentState);
        Assert.Collection(
            lifecycleEvents.Entries,
            entry => Assert.Equal(LifecycleState.Starting, entry.CurrentState),
            entry => Assert.Equal(LifecycleState.ReauthRequired, entry.CurrentState));
    }

    [Fact]
    public async Task StartAsync_WhenLifecycleAlreadyStarted_Throws()
    {
        var lifecycleStateStore = new InMemoryLifecycleStateStore();
        lifecycleStateStore.TransitionTo(LifecycleState.Starting, DateTimeOffset.UtcNow, "Already started");
        var lifecycleEvents = new InMemoryLifecycleEventRepository();

        var sut = new StartupLifecycleCoordinator(
            lifecycleStateStore,
            new LifecycleTransitionService(
                lifecycleStateStore,
                lifecycleEvents,
                TimeProvider.System,
                NullLogger<LifecycleTransitionService>.Instance),
            new StubSessionRepository(SessionLoadResult.NotFound()),
            TimeProvider.System);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.StartAsync(CancellationToken.None).AsTask());

        Assert.Equal("Startup can only run from Uninitialized, but current state is Starting.", exception.Message);
    }

    [Fact]
    public void LifecycleState_ContainsIssueOneStates()
    {
        var expectedStates = new[]
        {
            "Uninitialized",
            "Starting",
            "RestoringSession",
            "PairingRequired",
            "QrCodeAvailable",
            "SyncingInitialData",
            "Ready",
            "ReauthRequired",
            "Faulted"
        };

        Assert.Equal(expectedStates, Enum.GetNames<LifecycleState>());
    }

    private sealed class StubSessionRepository(SessionLoadResult loadResult) : ISessionRepository
    {
        public DeviceSession? SavedSession { get; private set; }

        public ValueTask SaveAsync(DeviceSession session, CancellationToken cancellationToken)
        {
            SavedSession = session;
            return new ValueTask();
        }

        public ValueTask<SessionLoadResult> LoadAsync(CancellationToken cancellationToken) => ValueTask.FromResult(loadResult);

        public ValueTask DeleteAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
