using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Fm27AiAssistant.Bootstrap;
using Fm27AiAssistant.Core.Actions;
using Fm27AiAssistant.Core.Bridge;
using Fm27AiAssistant.Core.Models;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class McpBridgeAcceptanceTests
{
    [Fact]
    public void BootstrapStopsUnknownBuildsAndChangedFilesBeforeLoadingTheBridge()
    {
        var temporary = Directory.CreateTempSubdirectory("fm27-bootstrap-");
        try
        {
            var steamApps = Directory.CreateDirectory(Path.Combine(temporary.FullName, "steamapps"));
            var game = Directory.CreateDirectory(Path.Combine(steamApps.FullName, "common", "Football Manager 27"));
            var executable = Path.Combine(game.FullName, "fm.exe");
            var metadata = Path.Combine(game.FullName, "GameAssembly.dll");
            File.WriteAllText(executable, "fixture only");
            File.WriteAllText(metadata, "verified fixture");
            var files = new Dictionary<string, string> { ["GameAssembly.dll"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(metadata))) };
            var manifest = Path.Combine(steamApps.FullName, "appmanifest_4530370.acf");
            const string body = "\"AppState\"\n{\n\t\"appid\"\t\"4530370\"\n\t\"installdir\"\t\"Football Manager 27\"\n\t\"buildid\"\t\"{0}\"\n}";
            File.WriteAllText(manifest, body.Replace("{0}", "26797085"));
            Assert.True(SteamBuildGate.Check(executable, "26797085", files).Supported);

            File.WriteAllText(manifest, body.Replace("{0}", "26797086"));
            var unknown = SteamBuildGate.Check(executable, "26797085", files);
            Assert.False(unknown.Supported);
            Assert.Contains("26797086", unknown.Message);

            File.WriteAllText(manifest, body.Replace("{0}", "26797085"));
            File.AppendAllText(metadata, "changed");
            Assert.False(SteamBuildGate.Check(executable, "26797085", files).Supported);
        }
        finally { temporary.Delete(recursive: true); }
    }

    [Fact]
    public async Task McpUsesOnePreviewOneSubmissionAndExitsOnPluginShutdown()
    {
        using var owner = Process.GetCurrentProcess();
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-test-");
        var port = UnusedPort();
        var game = new FakeGame();
        try
        {
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            var token = await fixture.WaitForStartupAsync();
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            using var anonymous = await http.PostAsync("mcp", new StringContent("{}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            var client = new JsonRpcClient(http, token);
            await client.InitializeAsync();
            var list = await client.CallAsync("tools/list", new { });
            var names = list.GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ToArray();
            Assert.Equal(19, names.Length);
            Assert.Contains("get_player_detail", names);
            Assert.Contains("confirm_proposal", names);
            Assert.DoesNotContain("get_save_memory", names);

            var status = await client.ToolAsync("get_status", new { });
            Assert.Equal("Fixture FC", status.GetProperty("clubName").GetString());
            var facts = await client.ToolAsync("get_player_detail", new { query = "7" });
            Assert.Equal(120, facts.GetProperty("data").GetProperty("currentAbility").GetInt32());

            var invalid = await client.ToolAsync("propose_live_tweak", new { tweak_id = "EaseOffPressing", turn_off = "false", rationale = "Test" });
            Assert.False(invalid.GetProperty("ok").GetBoolean());
            var preview = await client.ToolAsync("propose_live_tweak", new { tweak_id = "EaseOffPressing", rationale = "Test" });
            Assert.Equal("PendingConfirmation", Status(preview));
            Assert.Equal(0, game.Submissions);
            var proposalId = preview.GetProperty("proposalId").GetString();

            game.ChangeScore(1);
            var stale = await client.ToolAsync("confirm_proposal", new { proposal_id = proposalId, preview_version = 1 });
            Assert.Equal("Stale", Status(stale));
            Assert.Equal(0, game.Submissions);

            preview = await client.ToolAsync("propose_live_tweak", new { tweak_id = "EaseOffPressing", rationale = "Test" });
            proposalId = preview.GetProperty("proposalId").GetString();
            var args = new { proposal_id = proposalId, preview_version = 1 };
            Assert.Equal("PendingInGame", Status(await client.ToolAsync("confirm_proposal", args)));
            Assert.Equal(1, game.Submissions);

            var reconnected = new JsonRpcClient(http, token);
            await reconnected.InitializeAsync();
            Assert.Equal("PendingInGame", Status(await reconnected.ToolAsync("confirm_proposal", args)));
            Assert.Equal(1, game.Submissions);

            game.ActivateTweak();
            var confirmed = await reconnected.ToolAsync("get_proposal_status", new { proposal_id = proposalId });
            Assert.Equal("Applied", Status(confirmed));
            Assert.True(confirmed.GetProperty("steps")[0].GetProperty("submittedToGame").GetBoolean());
            Assert.Equal(1, game.Submissions);

            await fixture.StopBridgeAsync();
            Assert.Equal(0, fixture.Companion.ExitCode);
            AssertPortReleased(port);

            using var reopened = new CompanionFixture(owner, game, directory.FullName, port);
            Assert.Equal(token, await reopened.WaitForStartupAsync());
            var newSession = new JsonRpcClient(http, token);
            await newSession.InitializeAsync();
            Assert.Equal("Fixture FC", (await newSession.ToolAsync("get_status", new { })).GetProperty("clubName").GetString());
            await reopened.StopBridgeAsync();
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task McpExitsOnOwnerProcessDeathWhileTheBridgePipeIsStillOpen()
    {
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-crash-");
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("ping.exe", "-t 127.0.0.1")
            : new ProcessStartInfo("sleep", "30");
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = true;
        using var owner = Process.Start(start)!;
        try
        {
            var port = UnusedPort();
            using var fixture = new CompanionFixture(owner, new FakeGame(), directory.FullName, port);
            await fixture.WaitForStartupAsync();

            // Only the fixture process dies. The pipe remains open, so this exercises the process watcher.
            owner.Kill();
            await owner.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await fixture.Companion.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            Assert.Equal(0, fixture.Companion.ExitCode);
            AssertPortReleased(port);
        }
        finally
        {
            if (!owner.HasExited) owner.Kill();
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LanMcpAuthenticatesDevicesAndEnforcesConfirmationPermission(bool canConfirm)
    {
        var address = NetworkInterface.GetAllNetworkInterfaces().Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
            .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
            .Select(unicast => unicast.Address)
            .First(ip => ip.AddressFamily == AddressFamily.InterNetwork &&
                         ip.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _]);
        var directory = Directory.CreateTempSubdirectory("fm27-mcp-lan-");
        using var owner = Process.GetCurrentProcess();
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=FM27 MCP fixture", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(address);
        request.CertificateExtensions.Add(san.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        store.Add(certificate);
        try
        {
            var remoteToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "mcp.json"), JsonSerializer.Serialize(new
            {
                lanEnabled = true,
                listenAddress = address.ToString(),
                certificateThumbprint = certificate.Thumbprint,
                clients = new[] { new { address = address.ToString(), canConfirm,
                    tokenSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(remoteToken))) } }
            }));
            var port = UnusedPort();
            var game = new FakeGame();
            using var fixture = new CompanionFixture(owner, game, directory.FullName, port);
            var localToken = await fixture.WaitForStartupAsync();
            var chain = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust };
            chain.CustomTrustStore.Add(certificate);
            using var remoteHttp = new HttpClient(new SocketsHttpHandler
            {
                UseProxy = false,
                SslOptions = new SslClientAuthenticationOptions { CertificateChainPolicy = chain }
            }) { BaseAddress = new Uri($"https://{address}:{port}/") };
            using var localHttp = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var local = new JsonRpcClient(localHttp, localToken);
            var remote = new JsonRpcClient(remoteHttp, remoteToken);

            using var localCredentialOnLan = new HttpRequestMessage(HttpMethod.Post, "mcp");
            localCredentialOnLan.Headers.Add("Authorization", "Bearer " + localToken);
            using var unauthorized = await remoteHttp.SendAsync(localCredentialOnLan);
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
            using var invalidOrigin = new HttpRequestMessage(HttpMethod.Post, "mcp");
            invalidOrigin.Headers.Add("Origin", "https://invalid.example");
            using var blocked = await remoteHttp.SendAsync(invalidOrigin);
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);

            await local.InitializeAsync();
            await remote.InitializeAsync();
            using var otherSession = new HttpRequestMessage(HttpMethod.Post, "mcp")
            {
                Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json")
            };
            otherSession.Headers.Add("Accept", "application/json, text/event-stream");
            otherSession.Headers.Add("Authorization", "Bearer " + remoteToken);
            otherSession.Headers.Add("MCP-Protocol-Version", "2025-11-25");
            otherSession.Headers.Add("Mcp-Session-Id", local.SessionId);
            using var foreign = await remoteHttp.SendAsync(otherSession);
            Assert.False(foreign.IsSuccessStatusCode);

            var status = await remote.ToolAsync("get_status", new { });
            Assert.Equal("Fixture FC", status.GetProperty("clubName").GetString());
            Assert.Equal(canConfirm, status.GetProperty("canConfirmProposals").GetBoolean());
            var list = await remote.CallAsync("tools/list", new { });
            Assert.Equal(canConfirm, list.GetProperty("tools").EnumerateArray()
                .Any(tool => tool.GetProperty("name").GetString() == "confirm_proposal"));
            var draft = await remote.ToolAsync("propose_live_tweak", new { tweak_id = "EaseOffPressing", rationale = "Fixture" });
            var args = new { proposal_id = draft.GetProperty("proposalId").GetString(), preview_version = 1 };
            if (!canConfirm)
            {
                var denied = await remote.CallAsync("tools/call", new { name = "confirm_proposal", arguments = args }, includeEnvelope: true);
                Assert.True(denied.TryGetProperty("error", out _) || denied.GetProperty("result").GetProperty("isError").GetBoolean());
                Assert.Equal(0, game.Submissions);
            }
            var allowed = canConfirm ? remote : local;
            Assert.Equal("PendingInGame", Status(await allowed.ToolAsync("confirm_proposal", args)));
            Assert.Equal(1, game.Submissions);
            await fixture.StopBridgeAsync();
            Assert.Equal(0, fixture.Companion.ExitCode);

            var listener = new TcpListener(address, port);
            listener.Start();
            try
            {
                using var fallback = new CompanionFixture(owner, game, directory.FullName, port);
                Assert.Equal(localToken, await fallback.WaitForStartupAsync());
                await fallback.StopBridgeAsync();
                Assert.Equal(0, fallback.Companion.ExitCode);
                Assert.Contains("LAN MCP disabled", File.ReadAllText(Path.Combine(directory.FullName, "mcp.log")));
            }
            finally { listener.Stop(); }
        }
        finally
        {
            store.Remove(certificate);
            directory.Delete(recursive: true);
        }
    }

    private static string? Status(JsonElement response) => response.GetProperty("status").GetString();

    private static int UnusedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void AssertPortReleased(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        listener.Stop();
    }

    private sealed class CompanionFixture : IDisposable
    {
        private readonly GamePipeServer _server;
        private readonly string _directory;
        private readonly int _port;
        public Process Companion { get; }

        public CompanionFixture(Process owner, FakeGame game, string directory, int port)
        {
            _directory = directory;
            _port = port;
            var pipeName = $"fm27-ai-{owner.Id}-{Guid.NewGuid():N}";
            _server = new GamePipeServer(pipeName, game);
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Fm27AiAssistant.slnx"))) folder = folder.Parent;
            Assert.NotNull(folder);
            var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
            var assembly = Path.Combine(folder.FullName, "src", "Fm27AiAssistant.Mcp", "bin", configuration, "net10.0", "Fm27AiAssistant.Mcp.dll");
            Assert.True(File.Exists(assembly), assembly);

            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { assembly, pipeName, owner.Id.ToString(CultureInfo.InvariantCulture),
                         owner.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture) })
                start.ArgumentList.Add(argument);
            start.Environment["FM27_MCP_DATA_DIRECTORY"] = directory;
            start.Environment["FM27_MCP_PORT"] = port.ToString(CultureInfo.InvariantCulture);
            Companion = Process.Start(start)!;
        }

        public async Task<string> WaitForStartupAsync()
        {
            var until = Stopwatch.StartNew();
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
            while (!Companion.HasExited && until.Elapsed < TimeSpan.FromSeconds(12))
            {
                try
                {
                    using var response = await client.PostAsync($"http://127.0.0.1:{_port}/mcp", new StringContent("{}"));
                    if (response.StatusCode == HttpStatusCode.Unauthorized)
                        return (await File.ReadAllTextAsync(Path.Combine(_directory, "mcp-token.txt"))).Trim();
                }
                catch (HttpRequestException) { }
                await Task.Delay(75);
            }
            var log = Path.Combine(_directory, "mcp.log");
            throw new InvalidOperationException(File.Exists(log) ? File.ReadAllText(log) : "MCP did not bind its loopback endpoint.");
        }

        public async Task StopBridgeAsync()
        {
            _server.Dispose();
            await Companion.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            await _server.Completion.WaitAsync(TimeSpan.FromSeconds(3));
        }

        public void Dispose()
        {
            _server.Dispose();
            if (!Companion.WaitForExit(3_000))
            {
                Companion.Kill();
                Companion.WaitForExit(3_000);
            }
            Companion.Dispose();
        }
    }

    private sealed class JsonRpcClient(HttpClient http, string token)
    {
        private int _sequence;
        private string? _sessionId;
        public string SessionId => _sessionId ?? throw new InvalidOperationException("No fixture MCP session.");

        public async Task InitializeAsync()
        {
            var info = await CallAsync("initialize", new { protocolVersion = "2025-11-25", capabilities = new { },
                clientInfo = new { name = "FM27 offline fixture", version = "1" } });
            Assert.Equal("2025-11-25", info.GetProperty("protocolVersion").GetString());
            using var initialization = Request(new { jsonrpc = "2.0", method = "notifications/initialized" });
            using var accepted = await http.SendAsync(initialization);
            accepted.EnsureSuccessStatusCode();
        }

        public async Task<JsonElement> ToolAsync(string name, object args) =>
            (await CallAsync("tools/call", new { name, arguments = args })).GetProperty("structuredContent");

        public async Task<JsonElement> CallAsync(string method, object args, bool includeEnvelope = false)
        {
            using var request = Request(new { jsonrpc = "2.0", id = ++_sequence, method, @params = args });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            if (response.Headers.TryGetValues("Mcp-Session-Id", out var sessions)) _sessionId = sessions.Single();
            if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
            {
                using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
                while (await reader.ReadLineAsync(timeout.Token) is { } line)
                {
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    using var message = JsonDocument.Parse(line[5..]);
                    if (message.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.GetInt32() == _sequence)
                        return (includeEnvelope ? message.RootElement : message.RootElement.GetProperty("result")).Clone();
                }
                throw new InvalidOperationException($"MCP did not respond to {method}.");
            }
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            return (includeEnvelope ? json.RootElement : json.RootElement.GetProperty("result")).Clone();
        }

        private HttpRequestMessage Request(object body)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "mcp")
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("Accept", "application/json, text/event-stream");
            request.Headers.Add("Authorization", "Bearer " + token);
            request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
            if (_sessionId is not null) request.Headers.Add("Mcp-Session-Id", _sessionId);
            return request;
        }
    }

    private sealed class FakeGame : IGameGateway
    {
        private GameSnapshot _snapshot = new()
        {
            Save = new() { ClubId = "1", ClubName = "Fixture FC", SaveFileName = "fixture.fm", GameVersion = "27.1.1" },
            CurrentDate = "2026-12-01",
            Match = new()
            {
                MatchId = "fixture-match", IsDuringMatch = true, Period = "FirstHalf", Minute = 31,
                AvailableTeamTweaks = [new MatchTweakOption { TweakId = "EaseOffPressing", DisplayName = "Ease Off Pressing" }]
            }
        };
        private int _submissions;
        public int Submissions => Volatile.Read(ref _submissions);

        public void ChangeScore(int score) => _snapshot = _snapshot with { Match = _snapshot.Match with { HomeScore = score } };

        public void ActivateTweak() => _snapshot = _snapshot with
        {
            Match = _snapshot.Match with { ActiveTeamTweaks = ["EaseOffPressing"], PendingTeamTweaks = [] }
        };

        public Task<GameSnapshot> CaptureSnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult(_snapshot);

        public Task<PlayerSnapshot?> QueryPlayerDetailAsync(string nameOrId, CancellationToken cancellationToken = default) =>
            Task.FromResult<PlayerSnapshot?>(new() { PlayerId = 7, Name = "Test Player", CurrentAbility = 120, PotentialAbility = 140 });

        public Task<GameActionApplyResult> ExecuteStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _submissions);
            _snapshot = _snapshot with { Match = _snapshot.Match with
            {
                PendingTeamTweaks = [new PendingTweakOperation { TweakId = "EaseOffPressing", Operation = "Apply" }]
            } };
            return Task.FromResult(new GameActionApplyResult { Submitted = true, ObservedStatus = VerificationStatus.PendingInGame });
        }

        public Task<GameActionApplyResult> ReadbackStepAsync(ActionStep step, GameSnapshot currentSnapshot,
            CancellationToken cancellationToken = default) => Task.FromResult(new GameActionApplyResult
        {
            ObservedStatus = _snapshot.Match.ActiveTeamTweaks.Contains("EaseOffPressing")
                ? VerificationStatus.Applied : VerificationStatus.PendingInGame
        });
    }
}
