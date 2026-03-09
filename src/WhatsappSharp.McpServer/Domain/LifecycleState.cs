namespace WhatsappSharp.McpServer.Domain;

public enum LifecycleState
{
    Uninitialized = 0,
    Starting = 1,
    RestoringSession = 2,
    PairingRequired = 3,
    QrCodeAvailable = 4,
    SyncingInitialData = 5,
    Ready = 6,
    ReauthRequired = 7,
    Faulted = 8
}

public sealed record LifecycleTransition(
    LifecycleState PreviousState,
    LifecycleState CurrentState,
    DateTimeOffset TransitionedAtUtc,
    string Reason);
