using System.Diagnostics;
using System.Text.Json;

namespace WhatsappSharp.McpServer.IntegrationTests;

public sealed class McpHostIntegrationTests : IDisposable
{
    private readonly string _tempDirectoryPath = Path.Combine(Path.GetTempPath(), "WhatsappSharp.McpHost.Tests", Guid.NewGuid().ToString("N"));
    private Process? _process;

    [Fact]
    public async Task McpHost_Initializes_ListsTools_AndCallsCoreTools()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        _process = StartHostProcess();

        var initializeResponse = await SendRequestAsync(
            new
            {
                jsonrpc = "2.0",
                id = 1,
                method = "initialize",
                @params = new
                {
                    protocolVersion = "2025-03-26",
                    capabilities = new { },
                    clientInfo = new { name = "integration-test", version = "1.0.0" }
                }
            },
            CancellationToken.None);

        Assert.Equal("2025-03-26", initializeResponse.GetProperty("result").GetProperty("protocolVersion").GetString());

        await SendNotificationAsync(new { jsonrpc = "2.0", method = "notifications/initialized" }, CancellationToken.None);

        var toolsListResponse = await SendRequestAsync(
            new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "tools/list"
            },
            CancellationToken.None);

        var toolNames = toolsListResponse
            .GetProperty("result")
            .GetProperty("tools")
            .EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString())
            .ToArray();

        Assert.Contains("whatsapp.status.get", toolNames);
        Assert.Contains("whatsapp.auth.get_pairing_qr", toolNames);
        Assert.Contains("whatsapp.sync.get_status", toolNames);
        Assert.Contains("whatsapp.chats.list", toolNames);
        Assert.Contains("whatsapp.messages.list", toolNames);
        Assert.Contains("whatsapp.messages.send_text", toolNames);

        var statusResponse = await SendRequestAsync(
            new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "tools/call",
                @params = new
                {
                    name = "whatsapp.status.get",
                    arguments = new { }
                }
            },
            CancellationToken.None);

        var statusPayload = ParseToolPayload(statusResponse);
        Assert.Equal("QrCodeAvailable", statusPayload.GetProperty("lifecycleState").GetString());

        var qrResponse = await SendRequestAsync(
            new
            {
                jsonrpc = "2.0",
                id = 4,
                method = "tools/call",
                @params = new
                {
                    name = "whatsapp.auth.get_pairing_qr",
                    arguments = new { }
                }
            },
            CancellationToken.None);

        var qrPayload = ParseToolPayload(qrResponse);
        Assert.StartsWith("pairing-", qrPayload.GetProperty("payload").GetString(), StringComparison.Ordinal);
        Assert.True(File.Exists(qrPayload.GetProperty("localPresentationPath").GetString()));
    }

    public void Dispose()
    {
        if (_process is not null && !_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            _process.WaitForExit(5000);
        }

        if (Directory.Exists(_tempDirectoryPath))
        {
            Directory.Delete(_tempDirectoryPath, recursive: true);
        }
    }

    private async Task<JsonElement> SendRequestAsync(object payload, CancellationToken cancellationToken)
    {
        await SendLineAsync(payload, cancellationToken);
        var line = await ReadStdoutLineAsync(cancellationToken);
        using var document = JsonDocument.Parse(line);
        return document.RootElement.Clone();
    }

    private Task SendNotificationAsync(object payload, CancellationToken cancellationToken) =>
        SendLineAsync(payload, cancellationToken);

    private async Task SendLineAsync(object payload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload);
        await _process!.StandardInput.WriteLineAsync(json.AsMemory(), cancellationToken);
        await _process.StandardInput.FlushAsync();
    }

    private async Task<string> ReadStdoutLineAsync(CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(TimeSpan.FromSeconds(10));
        var line = await _process!.StandardOutput.ReadLineAsync(timeoutSource.Token);

        if (line is null)
        {
            var stderr = await _process.StandardError.ReadToEndAsync(timeoutSource.Token);
            throw new InvalidOperationException($"MCP host exited before returning a response. Stderr: {stderr}");
        }

        return line;
    }

    private Process StartHostProcess()
    {
        var hostDllPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "WhatsappSharp.Host", "bin", "Debug", "net10.0", "WhatsappSharp.Host.dll"));

        if (!File.Exists(hostDllPath))
        {
            throw new InvalidOperationException($"Host DLL was not found at '{hostDllPath}'.");
        }

        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = $"\"{hostDllPath}\"",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        process.StartInfo.Environment["SessionStorage__FilePath"] = Path.Combine(_tempDirectoryPath, "device-session.json");
        process.StartInfo.Environment["PairingPresentation__FilePath"] = Path.Combine(_tempDirectoryPath, "current-pairing-qr.json");
        process.StartInfo.Environment["CanonicalStore__FilePath"] = Path.Combine(_tempDirectoryPath, "whatsappsharp.db");
        process.StartInfo.Environment["MediaCache__CacheDirectoryPath"] = Path.Combine(_tempDirectoryPath, "media-cache");
        process.Start();
        return process;
    }

    private static JsonElement ParseToolPayload(JsonElement response)
    {
        var text = response
            .GetProperty("result")
            .GetProperty("content")[0]
            .GetProperty("text")
            .GetString();

        using var document = JsonDocument.Parse(text!);
        return document.RootElement.Clone();
    }
}
