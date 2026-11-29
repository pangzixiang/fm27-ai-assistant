using System.Net;
using System.Net.Sockets;
using System.Text;
using Fm27AiAssistant.Core.Config;
using Fm27AiAssistant.Core.Llm;
using Xunit;

namespace Fm27AiAssistant.Core.Tests;

public sealed class V041AcceptanceTests
{
    [Fact]
    public async Task LongBearerKey_RoundTripsAndReachesTheServerIntact()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        var key = "fm27-fixture." + new string('K', 16_384) + ".end";
        var path = Path.Combine(Path.GetTempPath(), $"fm27-config-{Guid.NewGuid():N}.json");
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        try
        {
            var store = new ConfigStore(path);
            var config = new AssistantConfig
            {
                ApiKey = key,
                Model = "test-model",
                BaseUrl = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/v1"
            };
            Assert.Empty(config.Validate());
            store.Save(config);
            var loaded = store.Load();
            Assert.True(key == loaded.ApiKey);
            using var llm = new OpenAiCompatibleLlmClient();
            var healthCheck = llm.CheckConnectionAsync(loaded, token);

            using var connection = await server.AcceptTcpClientAsync(token);
            await using var stream = connection.GetStream();
            using var input = new StreamReader(stream, leaveOpen: true);
            Assert.StartsWith("GET /v1/models ", await input.ReadLineAsync(token));
            string? auth = null;
            while ((await input.ReadLineAsync(token)) is { Length: > 0 } header)
                if (header.StartsWith("Authorization: ", StringComparison.OrdinalIgnoreCase))
                    auth = header["Authorization: ".Length..];
            Assert.True(auth == $"Bearer {key}");

            var body = "{\"data\":[{\"id\":\"test-model\"}]}";
            var response = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);
            var result = await healthCheck;
            Assert.True(result.Reachable);
            Assert.Equal(new[] { "test-model" }, result.Models);
        }
        finally
        {
            server.Stop();
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("key\r\nwith newline")]
    [InlineData("key with space")]
    [InlineData("key\u001bvalue")]
    public void InvalidBearerKey_IsRejectedBeforeTransport(string key)
    {
        var config = new AssistantConfig { ApiKey = key };
        Assert.Contains(config.Validate(), message => message.StartsWith("API Key", StringComparison.Ordinal));
    }
}
