using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Fm27AiAssistant.Bootstrap;

internal sealed record BuildDecision(bool Supported, string Message, string? Build = null);

internal static class SteamBuildGate
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Builds =
        new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["26797085"] = new Dictionary<string, string>
            {
                ["fm.exe"] = "F8A46C63CDAAB5710A6520094C93E0766998A9DBB07161BE7923B6AC13E09FE6",
                ["GameAssembly.dll"] = "8B5707A924A6C8CB493CD67BC620BE25A456AE5DC6B6F313F3F1D4F70FDEB552",
                ["fm_Data/il2cpp_data/Metadata/global-metadata.dat"] = "A307BA7844C35D9E9EE2C63AC6DD2D4DAC74FFB730EA903444FC1F0B0BAAC8FD"
            },
            ["27154886"] = new Dictionary<string, string>
            {
                ["fm.exe"] = "0F9E23144B3F79D28641A21090781C80960F9921E078ECC466850778A00C4547",
                ["GameAssembly.dll"] = "451A2B1DE7ECECEE94DB9031C1F607541C967D0876033F8BCAC907071C37A7CB",
                ["fm_Data/il2cpp_data/Metadata/global-metadata.dat"] = "169A6769949FE20CCFD0DC82C22A665A5B9BD7F2BCE74B0B3801475992AF4068"
            },
            ["27314995"] = new Dictionary<string, string>
            {
                ["fm.exe"] = "D843C9ECF27056198A91BEBC6037CC63E7EFF6D0B3CCA77DFF23C81C93F2014F",
                ["GameAssembly.dll"] = "D37ABAE9AC7AFB94024D56F8268D754CA5BE002DA306DC368C976D3C53109F02",
                ["fm_Data/il2cpp_data/Metadata/global-metadata.dat"] = "E3AF42F015C7E189078E5F9918ABB00138D1B6A411150F945B721F0ADD30A78E"
            }
        };

    public static BuildDecision Check(string executable,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? builds = null)
    {
        var game = new FileInfo(executable).Directory;
        if (!string.Equals(Path.GetFileName(executable), "fm.exe", StringComparison.OrdinalIgnoreCase) ||
            game?.Parent?.Parent is not { } steamApps ||
            !game.Parent.Name.Equals("common", StringComparison.OrdinalIgnoreCase))
            return new(false, "FM27 Steam installation could not be identified.");

        var manifest = Path.Combine(steamApps.FullName, "appmanifest_4530370.acf");
        if (!File.Exists(manifest)) return new(false, "FM27 Steam manifest was not found.");
        var contents = ReadManifest(manifest, File.ReadAllText);
        var build = ReadField(contents, "buildid");
        if (ReadField(contents, "appid") != "4530370" ||
            !ReadField(contents, "installdir").Equals(game.Name, StringComparison.OrdinalIgnoreCase))
            return new(false, "FM27 Steam manifest does not identify this installation.");
        if (!(builds ?? Builds).TryGetValue(build, out var fingerprints))
            return new(false, $"FM27 Steam build {build} is awaiting compatibility verification.");

        foreach (var (relativePath, expectedSha256) in fingerprints)
        {
            var path = Path.Combine(game.FullName, relativePath);
            if (!File.Exists(path)) return new(false, $"FM27 build {build} is missing {relativePath}.");
            using var input = File.OpenRead(path);
            using var sha = SHA256.Create();
            var actual = Convert.ToHexString(sha.ComputeHash(input));
            if (!actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
                return new(false, $"FM27 build {build} fingerprint changed for {relativePath}.");
        }

        return new(true, $"FM27 Steam build {build} matched the supported fingerprints.", build);
    }

    // Steam can hold its manifest for a brief write during -applaunch.
    // Retry only sharing/lock violations and still verify the complete file.
    internal static string ReadManifest(string path, Func<string, string> read)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return read(path); }
            catch (IOException ex) when (attempt < 7 && (ex.HResult & 0xffff) is 32 or 33)
            {
                Thread.Sleep(Math.Min(400, 50 << attempt));
            }
        }
    }

    private static string ReadField(string contents, string key) => Regex.Match(contents,
        $"(?m)^\\s*\"{key}\"\\s+\"([^\"]+)\"").Groups[1].Value;
}
