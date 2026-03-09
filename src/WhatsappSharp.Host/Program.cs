using WhatsappSharp.McpServer.Application;
using WhatsappSharp.Host;

var builder = Host.CreateApplicationBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddProvider(new StderrLoggerProvider());

builder.Services.AddWhatsappSharpMcpServer(builder.Configuration);
builder.Services.AddHostedService<McpStdioHostedService>();

using var host = builder.Build();
await host.RunAsync();
