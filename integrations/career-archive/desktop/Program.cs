using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;

// Runs in the signed-in user's interactive session. No listener and no shell.
var config = JsonSerializer.Deserialize<Config>(
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "desktop.json")))!;
var endpoint = new Uri(config.Endpoint);
if (endpoint.Scheme != Uri.UriSchemeHttps || endpoint.AbsolutePath != "/fm27-desktop" ||
    config.Token.Length < 32 || !Path.IsPathFullyQualified(config.SteamRoot))
    throw new InvalidDataException("Invalid FM27 desktop configuration");
var address = IPAddress.Parse(config.LanAddress);
var game = Path.Combine(config.SteamRoot, @"steamapps\common\Football Manager 27\fm.exe");
var steam = Path.Combine(config.SteamRoot, "steam.exe");
var session = Process.GetCurrentProcess().SessionId;
using var singleton = new Mutex(false, @"Local\FM27-Career-Desktop", out bool first);
if (!first || session == 0) return;
using var client = new HttpClient(new SocketsHttpHandler {
    UseProxy = false, AllowAutoRedirect = false,
    // Connect over the LAN but retain the site's normal hostname and TLS verification.
    ConnectCallback = async (_, token) => {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try {
            await socket.ConnectAsync(address, endpoint.Port, token);
            return new NetworkStream(socket, ownsSocket: true);
        } catch {
            socket.Dispose();
            throw;
        }
    }
}) {Timeout = TimeSpan.FromSeconds(6)};
client.DefaultRequestHeaders.Authorization = new("Bearer", config.Token);

string Inspect(string? closeTarget = null) {
    var processes = Process.GetProcessesByName("fm");
    try {
        if (processes.Length == 0) return File.Exists(steam) && File.Exists(game) ? "off" : "busy";
        if (processes.Length != 1) return "busy";
        var fm = processes[0];
        if (fm.SessionId != session ||
            !string.Equals(fm.MainModule?.FileName, game, StringComparison.OrdinalIgnoreCase))
            return "busy";
        var id = $"{fm.Id}-{fm.StartTime.ToUniversalTime().Ticks}";
        if (closeTarget == id && fm.MainWindowHandle != IntPtr.Zero && fm.Responding)
            fm.CloseMainWindow();
        return id;
    } finally {
        foreach (var p in processes) p.Dispose();
    }
}

while (true) {
    var delay = 4;
    try {
        var instance = Inspect();
        var started = Stopwatch.GetTimestamp();
        using var response = await client.PostAsJsonAsync(endpoint, new {instance});
        response.EnsureSuccessStatusCode();
        var offer = await response.Content.ReadFromJsonAsync<Offer>();
        if (offer?.Target == instance && Stopwatch.GetElapsedTime(started).TotalSeconds < 5) {
            if (offer.Action == "start" && instance == "off" && Inspect() == "off")
                Process.Start(new ProcessStartInfo(steam, "-applaunch 4530370") {
                    UseShellExecute = false, WorkingDirectory = config.SteamRoot
                })?.Dispose();
            else if (offer.Action == "exit" && instance is not ("off" or "busy"))
                Inspect(instance);
            if (offer.Action != null) delay = 1;
        }
    } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
        or IOException or InvalidOperationException or System.ComponentModel.Win32Exception or JsonException) {
        // Never retry a consumed instruction. Next heartbeat reports the real process.
        delay = 8;
    }
    await Task.Delay(TimeSpan.FromSeconds(delay));
}

record Config(string Endpoint, string LanAddress, string SteamRoot, string Token);
record Offer(string Target, string? Action);
