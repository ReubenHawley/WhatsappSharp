using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class StatusCommandService(
    ILifecycleStateStore lifecycleStateStore,
    ILifecycleEventRepository lifecycleEventRepository,
    ISyncStatusReadService syncStatusReadService,
    ISessionRepository sessionRepository,
    IOptions<PairingPresentationOptions> pairingPresentationOptions)
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async ValueTask<string> RenderHumanReadableAsync(CancellationToken cancellationToken)
    {
        var lifecycleEvents = await lifecycleEventRepository.ListLifecycleEventsAsync(cancellationToken);
        var lastLifecycleEvent = lifecycleEvents.LastOrDefault();
        var effectiveLifecycleState = lifecycleStateStore.CurrentState != LifecycleState.Uninitialized
            ? lifecycleStateStore.CurrentState
            : lastLifecycleEvent?.CurrentState ?? LifecycleState.Uninitialized;
        var sessionLoadResult = await sessionRepository.LoadAsync(cancellationToken);
        var syncStatus = await syncStatusReadService.GetStatusAsync(cancellationToken);
        var pairingPayload = await LoadPairingPayloadAsync(cancellationToken);

        var summary = new StringBuilder();
        summary.AppendLine("WhatsappSharp Demo Status");
        summary.AppendLine($"Lifecycle: {effectiveLifecycleState}");

        if (lastLifecycleEvent is null)
        {
            summary.AppendLine("Last transition: none recorded");
        }
        else
        {
            summary.AppendLine(
                $"Last transition: {lastLifecycleEvent.PreviousState} -> {lastLifecycleEvent.CurrentState} at {lastLifecycleEvent.OccurredAtUtc:O}");
            summary.AppendLine($"Lifecycle reason: {lastLifecycleEvent.Reason}");
        }

        summary.AppendLine(RenderSessionSummary(sessionLoadResult));
        summary.AppendLine(RenderPairingSummary(pairingPayload));
        summary.AppendLine($"Sync state: {syncStatus.State}");
        summary.AppendLine($"Sync updated: {FormatTimestamp(syncStatus.LastUpdatedAtUtc)}");
        summary.AppendLine(
            $"Sync counts: chats={GetItemCount(syncStatus, "initial.chats")} contacts={GetItemCount(syncStatus, "initial.contacts")} participants={GetItemCount(syncStatus, "initial.group-participants")} messages={GetItemCount(syncStatus, "initial.messages")}");

        return summary.ToString().TrimEnd();
    }

    private static string RenderSessionSummary(SessionLoadResult sessionLoadResult)
    {
        if (sessionLoadResult.IsInvalid)
        {
            return $"Session: invalid ({sessionLoadResult.FailureReason ?? "unknown reason"})";
        }

        if (sessionLoadResult.Session is null)
        {
            return "Session: none";
        }

        return
            $"Session: {sessionLoadResult.Session.Status} (sessionId={sessionLoadResult.Session.SessionId}, authenticated={FormatTimestamp(sessionLoadResult.Session.AuthenticatedAtUtc)}, restored={FormatTimestamp(sessionLoadResult.Session.RestoredAtUtc)})";
    }

    private static string RenderPairingSummary(PairingCodePayload? pairingPayload) =>
        pairingPayload is null
            ? "Pairing QR: none"
            : $"Pairing QR: available until {pairingPayload.ExpiresAtUtc:O}";

    private static int GetItemCount(SyncStatusSnapshot syncStatus, string scope) =>
        syncStatus.Checkpoints.FirstOrDefault(checkpoint => string.Equals(checkpoint.Scope, scope, StringComparison.Ordinal))?.ItemCount ?? 0;

    private static string FormatTimestamp(DateTimeOffset? value) => value?.ToString("O") ?? "n/a";

    private async ValueTask<PairingCodePayload?> LoadPairingPayloadAsync(CancellationToken cancellationToken)
    {
        var filePath = ResolvePath(pairingPresentationOptions.Value.FilePath);

        if (!File.Exists(filePath))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(filePath);
            return await JsonSerializer.DeserializeAsync<PairingCodePayload>(stream, SerializerOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ResolvePath(string configuredPath) =>
        Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredPath));
}
