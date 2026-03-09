using WhatsappSharp.McpServer.Application;
using WhatsappSharp.Host;

var showStatus = args.Any(argument => string.Equals(argument, "--status", StringComparison.OrdinalIgnoreCase));
var builder = Host.CreateApplicationBuilder(
    args.Where(argument => !string.Equals(argument, "--status", StringComparison.OrdinalIgnoreCase)).ToArray());

builder.Logging.ClearProviders();
builder.Logging.AddProvider(new StderrLoggerProvider());

builder.Services.AddWhatsappSharpMcpServer(builder.Configuration);

if (!showStatus)
{
    builder.Services.AddHostedService<McpStdioHostedService>();
}

using var host = builder.Build();

if (showStatus)
{
    await host.Services.GetRequiredService<ICanonicalStoreMigrator>().InitializeAsync(CancellationToken.None);
    var status = await host.Services.GetRequiredService<StatusCommandService>().RenderHumanReadableAsync(CancellationToken.None);
    await Console.Out.WriteLineAsync(status);
    return;
}

await host.RunAsync();
