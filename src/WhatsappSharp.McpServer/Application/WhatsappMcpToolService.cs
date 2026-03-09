using System.Text.Json;
using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class WhatsappMcpToolService(
    ILifecycleStateStore lifecycleStateStore,
    IWhatsappAuthAdapter authAdapter,
    PairingCoordinator pairingCoordinator,
    ISyncStatusReadService syncStatusReadService,
    IChatReadService chatReadService,
    IMessageReadService messageReadService,
    MessagingCoordinator messagingCoordinator,
    IMessageRepository messageRepository,
    TimeProvider timeProvider,
    IOptions<PairingPresentationOptions> pairingPresentationOptions)
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<McpToolDefinition> GetToolDefinitions() =>
        [
            new(
                "whatsapp.status.get",
                "Get lifecycle, connection, and sync status for the local WhatsApp demo host.",
                new
                {
                    type = "object",
                    properties = new Dictionary<string, object?>(),
                    additionalProperties = false
                }),
            new(
                "whatsapp.auth.get_pairing_qr",
                "Get or refresh the current pairing QR payload while the host is in a pairing state.",
                new
                {
                    type = "object",
                    properties = new Dictionary<string, object?>(),
                    additionalProperties = false
                }),
            new(
                "whatsapp.sync.get_status",
                "Get the current sync checkpoint summary from the local canonical store.",
                new
                {
                    type = "object",
                    properties = new Dictionary<string, object?>(),
                    additionalProperties = false
                }),
            new(
                "whatsapp.chats.list",
                "List chats from the local canonical store.",
                new
                {
                    type = "object",
                    properties = new Dictionary<string, object?>
                    {
                        ["limit"] = new { type = "integer", minimum = 1, maximum = 200 }
                    },
                    additionalProperties = false
                }),
            new(
                "whatsapp.messages.list",
                "List messages for a chat from the local canonical store.",
                new
                {
                    type = "object",
                    required = new[] { "chatId" },
                    properties = new Dictionary<string, object?>
                    {
                        ["chatId"] = new { type = "string" },
                        ["limit"] = new { type = "integer", minimum = 1, maximum = 500 }
                    },
                    additionalProperties = false
                }),
            new(
                "whatsapp.messages.send_text",
                "Send a text message through the policy, audit, and messaging path.",
                new
                {
                    type = "object",
                    required = new[] { "chatId", "body" },
                    properties = new Dictionary<string, object?>
                    {
                        ["chatId"] = new { type = "string" },
                        ["body"] = new { type = "string" },
                        ["confirmed"] = new { type = "boolean" }
                    },
                    additionalProperties = false
                })
        ];

    public async ValueTask<McpToolExecutionResult> ExecuteAsync(string toolName, JsonElement? arguments, CancellationToken cancellationToken)
    {
        try
        {
            return toolName switch
            {
                "whatsapp.status.get" => Success(new
                {
                    lifecycleState = lifecycleStateStore.CurrentState.ToString(),
                    isConnected = authAdapter.IsConnected,
                    pairingQrAvailable = pairingCoordinatorTryGetCurrentPairingCode(),
                    sync = await syncStatusReadService.GetStatusAsync(cancellationToken)
                }),
                "whatsapp.auth.get_pairing_qr" => await GetPairingQrAsync(cancellationToken),
                "whatsapp.sync.get_status" => Success(await syncStatusReadService.GetStatusAsync(cancellationToken)),
                "whatsapp.chats.list" => Success(await chatReadService.ListChatsAsync(ReadInt(arguments, "limit", 50), cancellationToken)),
                "whatsapp.messages.list" => Success(await messageReadService.ListMessagesAsync(ReadRequiredString(arguments, "chatId"), ReadInt(arguments, "limit", 100), cancellationToken)),
                "whatsapp.messages.send_text" => await SendTextMessageAsync(arguments, cancellationToken),
                _ => Error($"Tool '{toolName}' is not implemented.")
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            return Error(ex.Message);
        }
    }

    private async ValueTask<McpToolExecutionResult> GetPairingQrAsync(CancellationToken cancellationToken)
    {
        if (lifecycleStateStore.CurrentState is not LifecycleState.PairingRequired and not LifecycleState.QrCodeAvailable)
        {
            return Error($"Pairing QR is only available while pairing. Current lifecycle state is {lifecycleStateStore.CurrentState}.");
        }

        var qr = await pairingCoordinator.GetPairingCodeAsync(cancellationToken);
        return Success(new
        {
            qr.Payload,
            qr.IssuedAtUtc,
            qr.ExpiresAtUtc,
            localPresentationPath = ResolvePairingPresentationPath()
        });
    }

    private async ValueTask<McpToolExecutionResult> SendTextMessageAsync(JsonElement? arguments, CancellationToken cancellationToken)
    {
        var request = new SendMessageRequest(
            ReadRequiredString(arguments, "chatId"),
            ReadRequiredString(arguments, "body"),
            ReadBool(arguments, "confirmed", false));

        var result = await messagingCoordinator.SendTextMessageAsync(request, cancellationToken);

        await messageRepository.UpsertAsync(
            new MessageRecord(
                request.ChatId,
                result.ProviderMessageId,
                request.Body,
                result.SentAtUtc,
                true,
                result.ProviderMessageId,
                null,
                timeProvider.GetUtcNow()),
            cancellationToken);

        return Success(new
        {
            result.ProviderMessageId,
            result.SentAtUtc
        });
    }

    private bool pairingCoordinatorTryGetCurrentPairingCode()
    {
        try
        {
            pairingCoordinator.GetCurrentPairingCode();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private string ResolvePairingPresentationPath()
    {
        var configuredPath = pairingPresentationOptions.Value.FilePath;
        return Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredPath));
    }

    private static int ReadInt(JsonElement? arguments, string propertyName, int defaultValue)
    {
        if (arguments is not { ValueKind: JsonValueKind.Object } || !arguments.Value.TryGetProperty(propertyName, out var property))
        {
            return defaultValue;
        }

        return property.GetInt32();
    }

    private static bool ReadBool(JsonElement? arguments, string propertyName, bool defaultValue)
    {
        if (arguments is not { ValueKind: JsonValueKind.Object } || !arguments.Value.TryGetProperty(propertyName, out var property))
        {
            return defaultValue;
        }

        return property.ValueKind == JsonValueKind.True || (property.ValueKind != JsonValueKind.False && defaultValue);
    }

    private static string ReadRequiredString(JsonElement? arguments, string propertyName)
    {
        if (arguments is not { ValueKind: JsonValueKind.Object } || !arguments.Value.TryGetProperty(propertyName, out var property))
        {
            throw new ArgumentException($"Missing required argument '{propertyName}'.");
        }

        var value = property.GetString();

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"Argument '{propertyName}' must be a non-empty string.");
        }

        return value;
    }

    private static McpToolExecutionResult Success(object payload) =>
        new(false, JsonSerializer.Serialize(payload, SerializerOptions));

    private static McpToolExecutionResult Error(string message) => new(true, message);
}

public sealed record McpToolDefinition(
    string Name,
    string Description,
    object InputSchema);

public sealed record McpToolExecutionResult(
    bool IsError,
    string Text);
