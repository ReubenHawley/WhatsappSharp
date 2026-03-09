using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.Application;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddWhatsappSharpMcpServer(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services
            .AddOptions<SessionStorageOptions>()
            .Bind(configuration.GetSection(SessionStorageOptions.SectionName));
        services
            .AddOptions<PairingPresentationOptions>()
            .Bind(configuration.GetSection(PairingPresentationOptions.SectionName));
        services
            .AddOptions<CanonicalStoreOptions>()
            .Bind(configuration.GetSection(CanonicalStoreOptions.SectionName));
        services
            .AddOptions<InitialSyncOptions>()
            .Bind(configuration.GetSection(InitialSyncOptions.SectionName));
        services
            .AddOptions<OutboundPolicyOptions>()
            .Bind(configuration.GetSection(OutboundPolicyOptions.SectionName));
        services
            .AddOptions<MediaCacheOptions>()
            .Bind(configuration.GetSection(MediaCacheOptions.SectionName));

        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton<ILifecycleStateStore, InMemoryLifecycleStateStore>();
        services.AddSingleton<SqliteCanonicalStore>();
        services.AddSingleton<ICanonicalStoreMigrator>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<IDeviceSessionMetadataRepository>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<IChatRepository>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<IContactRepository>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<IGroupRepository>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<IMessageRepository>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<IMediaItemRepository>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<ISyncCheckpointRepository>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<IAuditTrailRepository>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<ILifecycleEventRepository>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<IProcessedEventRepository>(sp => sp.GetRequiredService<SqliteCanonicalStore>());
        services.AddSingleton<ISessionSecretProtector>(_ =>
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("The default session secret protector currently requires Windows DPAPI.");
            }

            return new WindowsDataProtectionSessionSecretProtector();
        });
        services.AddSingleton<FileSessionRepository>();
        services.AddSingleton<ISessionRepository, CompositeSessionRepository>();
        services.AddSingleton<IWhatsappAuthAdapter, InMemoryWhatsappAuthAdapter>();
        services.AddSingleton<IWhatsappMessagingAdapter, InMemoryWhatsappMessagingAdapter>();
        services.AddSingleton<IWhatsappSyncAdapter, InMemoryWhatsappSyncAdapter>();
        services.AddSingleton<IWhatsappEventStreamAdapter, InMemoryWhatsappEventStreamAdapter>();
        services.AddSingleton<IPairingQrPresentationStore, FilePairingQrPresentationStore>();
        services.AddSingleton<IAuditLog, SqliteAuditLog>();
        services.AddSingleton<IChatReadService, ChatReadService>();
        services.AddSingleton<IMessageReadService, MessageReadService>();
        services.AddSingleton<ISyncStatusReadService, SyncStatusReadService>();
        services.AddSingleton<IOutboundRateGuard, SlidingWindowOutboundRateGuard>();
        services.AddSingleton<ISafetyPolicyEvaluator, ConfigurableOutboundSafetyPolicyEvaluator>();
        services.AddSingleton<MessagingCoordinator>();
        services.AddSingleton<PairingCoordinator>();
        services.AddSingleton<InitialSyncCoordinator>();
        services.AddSingleton<RealtimeEventIngestionService>();
        services.AddSingleton<IMediaContentFetcher, HttpMediaContentFetcher>();
        services.AddSingleton<MediaDownloadService>();
        services.AddSingleton<WhatsappMcpToolService>();
        services.AddSingleton<StatusCommandService>();
        services.AddSingleton<LifecycleTransitionService>();
        services.AddSingleton<StartupLifecycleCoordinator>();
        services.AddHostedService<StartupLifecycleHostedService>();

        return services;
    }
}

public sealed class SessionStorageOptions
{
    public const string SectionName = "SessionStorage";

    public string FilePath { get; init; } = Path.Combine("data", "device-session.json");
}

public sealed class PairingPresentationOptions
{
    public const string SectionName = "PairingPresentation";

    public string FilePath { get; init; } = Path.Combine("data", "current-pairing-qr.json");
}

public sealed class CanonicalStoreOptions
{
    public const string SectionName = "CanonicalStore";

    public string FilePath { get; init; } = Path.Combine("data", "whatsappsharp.db");
}

public sealed class InitialSyncOptions
{
    public const string SectionName = "InitialSync";

    public int MessagesPerChatLimit { get; init; } = 50;
}

public sealed class OutboundPolicyOptions
{
    public const string SectionName = "OutboundPolicy";

    public string[] AllowlistChatIds { get; init; } = [];

    public string[] BlocklistChatIds { get; init; } = [];

    public string[] ConfirmationRequiredChatIds { get; init; } = [];

    public int MaxMessagesPerMinute { get; init; } = 30;
}

public sealed class MediaCacheOptions
{
    public const string SectionName = "MediaCache";

    public string CacheDirectoryPath { get; init; } = Path.Combine("data", "media-cache");
}
