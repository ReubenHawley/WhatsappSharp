using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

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

    [Fact]
    public async Task StatusCommand_PrintsHumanReadableSummary()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("This status command integration test expects the Windows DPAPI session protector.");
        }

        Directory.CreateDirectory(_tempDirectoryPath);

        var store = new SqliteCanonicalStore(
            Options.Create(new CanonicalStoreOptions { FilePath = Path.Combine(_tempDirectoryPath, "whatsappsharp.db") }));
        await store.InitializeAsync(CancellationToken.None);
        await store.AppendAsync(
            new LifecycleEventRecord(0, LifecycleState.SyncingInitialData, LifecycleState.Ready, DateTimeOffset.Parse("2026-03-09T09:05:00+00:00"), "Initial sync completed successfully."),
            CancellationToken.None);
        await store.UpsertAsync(
            new SyncCheckpointRecord("initial.chats", "count:2", "Completed", 2, DateTimeOffset.Parse("2026-03-09T09:04:00+00:00")),
            CancellationToken.None);
        await store.UpsertAsync(
            new SyncCheckpointRecord("initial.contacts", "count:2", "Completed", 2, DateTimeOffset.Parse("2026-03-09T09:04:10+00:00")),
            CancellationToken.None);
        await store.UpsertAsync(
            new SyncCheckpointRecord("initial.group-participants", "count:2", "Completed", 2, DateTimeOffset.Parse("2026-03-09T09:04:20+00:00")),
            CancellationToken.None);
        await store.UpsertAsync(
            new SyncCheckpointRecord("initial.messages", "count:3", "Completed", 3, DateTimeOffset.Parse("2026-03-09T09:04:30+00:00")),
            CancellationToken.None);
        await store.UpsertAsync(
            new SyncCheckpointRecord("initial.overall", "complete", "Completed", 3, DateTimeOffset.Parse("2026-03-09T09:05:00+00:00")),
            CancellationToken.None);

        var sessionRepository = new FileSessionRepository(
            Options.Create(new SessionStorageOptions { FilePath = Path.Combine(_tempDirectoryPath, "device-session.json") }),
            new WindowsDataProtectionSessionSecretProtector());
        await sessionRepository.SaveAsync(
            new DeviceSession(
                "device-1",
                "session-material",
                DateTimeOffset.Parse("2026-03-09T09:00:00+00:00"),
                DateTimeOffset.Parse("2026-03-09T09:01:00+00:00"),
                DateTimeOffset.Parse("2026-03-09T09:00:30+00:00"),
                DeviceSessionStatus.Restored),
            CancellationToken.None);

        var output = await RunStatusCommandAsync();

        Assert.Contains("WhatsappSharp Demo Status", output, StringComparison.Ordinal);
        Assert.Contains("Lifecycle: Ready", output, StringComparison.Ordinal);
        Assert.Contains("Session: Restored", output, StringComparison.Ordinal);
        Assert.Contains("Sync state: Completed", output, StringComparison.Ordinal);
        Assert.Contains("Sync counts: chats=2 contacts=2 participants=2 messages=3", output, StringComparison.Ordinal);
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

    private async Task<string> RunStatusCommandAsync()
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = $"\"{GetHostDllPath()}\" --status",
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
        var stdout = await process.StandardOutput.ReadToEndAsync();
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(CancellationToken.None);

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Status command failed with exit code {process.ExitCode}. Stderr: {stderr}");
        }

        return stdout;
    }

    private Process StartHostProcess()
    {
        var hostDllPath = GetHostDllPath();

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

    private static string GetHostDllPath() => Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory,
        "..", "..", "..", "..", "..",
        "src", "WhatsappSharp.Host", "bin", "Debug", "net10.0", "WhatsappSharp.Host.dll"));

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
