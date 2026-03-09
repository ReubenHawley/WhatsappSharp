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
        var sut = new StartupLifecycleCoordinator(
            lifecycleStateStore,
            new StubAuthAdapter(isConnected: false, hasPersistedSession: false),
            TimeProvider.System,
            NullLogger<StartupLifecycleCoordinator>.Instance);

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
        var sut = new StartupLifecycleCoordinator(
            lifecycleStateStore,
            new StubAuthAdapter(isConnected: false, hasPersistedSession: true),
            TimeProvider.System,
            NullLogger<StartupLifecycleCoordinator>.Instance);

        var result = await sut.StartAsync(CancellationToken.None);

        Assert.Equal(LifecycleState.RestoringSession, result);
        Assert.Equal(LifecycleState.RestoringSession, lifecycleStateStore.CurrentState);
        Assert.Collection(
            lifecycleStateStore.Transitions,
            transition => Assert.Equal(LifecycleState.Starting, transition.CurrentState),
            transition => Assert.Equal(LifecycleState.RestoringSession, transition.CurrentState));
    }

    [Fact]
    public async Task StartAsync_WhenLifecycleAlreadyStarted_Throws()
    {
        var lifecycleStateStore = new InMemoryLifecycleStateStore();
        lifecycleStateStore.TransitionTo(LifecycleState.Starting, DateTimeOffset.UtcNow, "Already started");

        var sut = new StartupLifecycleCoordinator(
            lifecycleStateStore,
            new StubAuthAdapter(isConnected: false, hasPersistedSession: false),
            TimeProvider.System,
            NullLogger<StartupLifecycleCoordinator>.Instance);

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

    private sealed class StubAuthAdapter(bool isConnected, bool hasPersistedSession) : IWhatsappAuthAdapter
    {
        public bool IsConnected { get; private set; } = isConnected;

        public ValueTask ConnectAsync(CancellationToken cancellationToken)
        {
            IsConnected = true;
            return ValueTask.CompletedTask;
        }

        public ValueTask DisconnectAsync(CancellationToken cancellationToken)
        {
            IsConnected = false;
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> HasPersistedSessionAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(hasPersistedSession);

        public ValueTask<PairingCodePayload> RequestPairingCodeAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new PairingCodePayload("pairing", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(1)));

        public ValueTask<LinkedDeviceSession> WaitForPairingLinkAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
