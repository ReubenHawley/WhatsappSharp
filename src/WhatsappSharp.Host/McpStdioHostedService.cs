using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WhatsappSharp.McpServer.Application;

namespace WhatsappSharp.Host;

public sealed class McpStdioHostedService(
    WhatsappMcpToolService toolService,
    IHostApplicationLifetime hostApplicationLifetime,
    ILogger<McpStdioHostedService> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var inputStream = Console.OpenStandardInput();
        using var outputStream = Console.OpenStandardOutput();
        using var reader = new StreamReader(inputStream);
        await using var writer = new StreamWriter(outputStream) { AutoFlush = true };

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(stoppingToken);

                if (line is null)
                {
                    break;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                using var document = JsonDocument.Parse(line);
                var response = await HandleMessageAsync(document.RootElement, stoppingToken);

                if (response is not null)
                {
                    await writer.WriteLineAsync(JsonSerializer.Serialize(response, SerializerOptions));
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "MCP stdio host failed.");
        }
        finally
        {
            hostApplicationLifetime.StopApplication();
        }
    }

    private async ValueTask<object?> HandleMessageAsync(JsonElement message, CancellationToken cancellationToken)
    {
        if (message.ValueKind == JsonValueKind.Array)
        {
            var responses = new List<object>();

            foreach (var item in message.EnumerateArray())
            {
                var response = await HandleSingleMessageAsync(item, cancellationToken);

                if (response is not null)
                {
                    responses.Add(response);
                }
            }

            return responses.Count == 0 ? null : responses;
        }

        return await HandleSingleMessageAsync(message, cancellationToken);
    }

    private async ValueTask<object?> HandleSingleMessageAsync(JsonElement message, CancellationToken cancellationToken)
    {
        if (!message.TryGetProperty("method", out var methodProperty))
        {
            return BuildErrorResponseFromMessage(message, -32600, "Invalid request.");
        }

        var method = methodProperty.GetString();
        var id = message.TryGetProperty("id", out var idProperty) ? idProperty.Clone() : (JsonElement?)null;
        var parameters = message.TryGetProperty("params", out var paramsProperty) ? paramsProperty.Clone() : (JsonElement?)null;

        if (method == "notifications/initialized")
        {
            return null;
        }

        if (id is null)
        {
            return null;
        }

        try
        {
            return method switch
            {
                "initialize" => BuildResultResponse(id.Value, new
                {
                    protocolVersion = "2025-03-26",
                    capabilities = new
                    {
                        tools = new
                        {
                            listChanged = false
                        }
                    },
                    serverInfo = new
                    {
                        name = "WhatsappSharp",
                        version = "0.1.0"
                    }
                }),
                "ping" => BuildResultResponse(id.Value, new { }),
                "tools/list" => BuildResultResponse(id.Value, new
                {
                    tools = toolService.GetToolDefinitions().Select(tool => new
                    {
                        name = tool.Name,
                        description = tool.Description,
                        inputSchema = tool.InputSchema
                    })
                }),
                "tools/call" => await BuildToolCallResponseAsync(id.Value, parameters, cancellationToken),
                _ => BuildErrorResponse(id.Value, -32601, $"Method '{method}' was not found.")
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return BuildErrorResponse(id.Value, -32602, ex.Message);
        }
    }

    private async ValueTask<object> BuildToolCallResponseAsync(JsonElement id, JsonElement? parameters, CancellationToken cancellationToken)
    {
        if (parameters is not { ValueKind: JsonValueKind.Object })
        {
            return BuildErrorResponse(id, -32602, "Tool call params must be an object.");
        }

        if (!parameters.Value.TryGetProperty("name", out var nameProperty))
        {
            return BuildErrorResponse(id, -32602, "Tool call params must include 'name'.");
        }

        var name = nameProperty.GetString();

        if (string.IsNullOrWhiteSpace(name))
        {
            return BuildErrorResponse(id, -32602, "Tool name must be a non-empty string.");
        }

        var arguments = parameters.Value.TryGetProperty("arguments", out var argumentsProperty)
            ? argumentsProperty.Clone()
            : (JsonElement?)null;

        var executionResult = await toolService.ExecuteAsync(name, arguments, cancellationToken);

        return BuildResultResponse(id, new
        {
            content = new[]
            {
                new
                {
                    type = "text",
                    text = executionResult.Text
                }
            },
            isError = executionResult.IsError
        });
    }

    private static object BuildResultResponse(JsonElement id, object result) => new
    {
        jsonrpc = "2.0",
        id,
        result
    };

    private static object BuildErrorResponse(JsonElement id, int code, string message) => new
    {
        jsonrpc = "2.0",
        id,
        error = new
        {
            code,
            message
        }
    };

    private static object BuildErrorResponseFromMessage(JsonElement message, int code, string errorMessage)
    {
        var id = message.TryGetProperty("id", out var idProperty) ? idProperty.Clone() : JsonDocument.Parse("null").RootElement.Clone();
        return BuildErrorResponse(id, code, errorMessage);
    }
}
