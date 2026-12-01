using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using Fm27AiAssistant.Core.Bridge;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Mcp;
using Microsoft.AspNetCore.HttpOverrides;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;

if (args.Length != 3 || !int.TryParse(args[1], out var ownerPid) || ownerPid <= 0 ||
    !long.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var ownerStartedAt) || ownerStartedAt <= 0 ||
    !args[0].StartsWith($"fm27-ai-{ownerPid}-", StringComparison.Ordinal) ||
    !Guid.TryParseExact(args[0][($"fm27-ai-{ownerPid}-".Length)..], "N", out _))
{
    Console.Error.WriteLine("The FM27 interface plugin starts this companion for a single game process.");
    return 2;
}

var dataDirectory = Environment.GetEnvironmentVariable("FM27_MCP_DATA_DIRECTORY") ?? ConfigStore.DefaultDataDirectory();
var configuredPort = Environment.GetEnvironmentVariable("FM27_MCP_PORT");
var port = configuredPort is null ? 5728 : int.TryParse(configuredPort, out var value) && value is > 0 and <= 65535
    ? value : 0;
if (port == 0)
{
    Report("Invalid FM27_MCP_PORT; the companion did not bind an endpoint.");
    return 2;
}

try
{
    using var owner = Process.GetProcessById(ownerPid);
    using var stopping = new CancellationTokenSource();
    var ownerExited = owner.WaitForExitAsync(stopping.Token);
    if (ownerExited.IsCompleted)
        throw new InvalidOperationException("The FM27 instance that started the companion has already exited.");
    // Windows FILETIME is exact. Linux uses a boot-time estimate with process tick granularity in the offline fixture.
    var drift = Math.Abs(owner.StartTime.ToUniversalTime().Ticks - ownerStartedAt);
    if (drift > (OperatingSystem.IsWindows() ? 0 : TimeSpan.TicksPerSecond))
        throw new InvalidOperationException("The companion found a different owner process instance.");

    var gateway = new GamePipeGateway(args[0]);
    var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var lifetimeEnded = gateway.WatchLifetimeAsync(ready, stopping.Token);
    try
    {
        var startup = await Task.WhenAny(ready.Task, ownerExited, lifetimeEnded).WaitAsync(TimeSpan.FromSeconds(10));
        if (startup != ready.Task && !ready.Task.IsCompletedSuccessfully)
            throw new InvalidOperationException("The FM27 plugin closed before MCP startup.");
        await ready.Task;
        if (ownerExited.IsCompleted || lifetimeEnded.IsCompleted) return 0;

        var session = new GameToolSession(gateway, stopping.Token);
        var lan = ReadLanConfiguration();
        WebApplication app;
        try
        {
            app = await StartHostAsync(session, lan, stopping.Token);
            if (lan is not null) Report($"LAN MCP listening at http://{lan.Address}:{port}/mcp");
        }
        catch (IOException ex) when (lan is not null && !stopping.IsCancellationRequested)
        {
            Report($"LAN MCP disabled: {ex.GetBaseException().Message}");
            app = await StartHostAsync(session, null, stopping.Token);
        }
        await using var host = app;
        var running = app.WaitForShutdownAsync(stopping.Token);
        Report($"MCP listening for FM27 PID {ownerPid} at http://127.0.0.1:{port}/mcp");
        var finished = await Task.WhenAny(running, ownerExited, lifetimeEnded);
        if (finished == running) await running;
        else
        {
            Report(finished == ownerExited ? "FM27 process exited." : "FM27 plugin requested shutdown.");
            await stopping.CancelAsync();
            await running;
        }
        return 0;
    }
    finally
    {
        await stopping.CancelAsync();
    }
}
catch (OperationCanceledException)
{
    return 0;
}
catch (Exception ex)
{
    Report($"MCP companion stopped: {ex.GetBaseException().Message}");
    return 1;
}

McpLanEndpoint? ReadLanConfiguration()
{
    try { return McpLanEndpoint.Load(dataDirectory); }
    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                               JsonException or NetworkInformationException)
    {
        Report($"LAN MCP disabled: {ex.GetBaseException().Message}");
        return null;
    }
}

async Task<WebApplication> StartHostAsync(GameToolSession session, McpLanEndpoint? lan, CancellationToken cancellationToken)
{
    var builder = WebApplication.CreateBuilder(Array.Empty<string>());
    builder.Logging.SetMinimumLevel(LogLevel.Warning);
    builder.Services.PostConfigure<ForwardedHeadersOptions>(options => options.ForwardedHeaders = ForwardedHeaders.None);
    builder.WebHost.ConfigureKestrel(options =>
    {
        options.Listen(IPAddress.Loopback, port);
        if (lan is not null) options.Listen(lan.Address, port);
        options.Limits.MaxRequestBodySize = 128 * 1024;
    });
    builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(3));
    foreach (var definition in FmMcpTool.Definitions)
    {
        builder.Services.AddSingleton<McpServerTool>(new FmMcpTool(definition, session));
    }
    builder.Services.AddMcpServer().WithHttpTransport(options =>
        options.SessionMode = HttpServerSessionMode.StatefulForInitializeClients);
    var app = builder.Build();
    app.Use(new McpNetworkAccess(lan).AuthorizeAsync);
    app.MapMcp("/mcp");
    try
    {
        await app.StartAsync(cancellationToken);
        return app;
    }
    catch
    {
        await app.DisposeAsync();
        throw;
    }
}

void Report(string message)
{
    try
    {
        Directory.CreateDirectory(dataDirectory);
        File.AppendAllText(Path.Combine(dataDirectory, "mcp.log"), $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(message);
    }
}
