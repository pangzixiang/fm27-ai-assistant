using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Fm27AiAssistant.Bootstrap;

internal sealed record BuildDecision(bool Supported, string Message);

internal static class SteamBuildGate
{
    public const string SupportedBuild = "26797085";

    public static IReadOnlyDictionary<string, string> SupportedFiles { get; } = new Dictionary<string, string>
    {
        ["fm.exe"] = "F8A46C63CDAAB5710A6520094C93E0766998A9DBB07161BE7923B6AC13E09FE6",
        ["GameAssembly.dll"] = "8B5707A924A6C8CB493CD67BC620BE25A456AE5DC6B6F313F3F1D4F70FDEB552",
        ["fm_Data/il2cpp_data/Metadata/global-metadata.dat"] = "A307BA7844C35D9E9EE2C63AC6DD2D4DAC74FFB730EA903444FC1F0B0BAAC8FD"
    };

    public static BuildDecision Check(string executable, string supportedBuild, IReadOnlyDictionary<string, string> fingerprints)
    {
        var game = new FileInfo(executable).Directory;
        if (!string.Equals(Path.GetFileName(executable), "fm.exe", StringComparison.OrdinalIgnoreCase) ||
            game?.Parent?.Parent is not { } steamApps ||
            !game.Parent.Name.Equals("common", StringComparison.OrdinalIgnoreCase))
            return new(false, "FM27 Steam installation could not be identified.");

        var manifest = Path.Combine(steamApps.FullName, "appmanifest_4530370.acf");
        if (!File.Exists(manifest)) return new(false, "FM27 Steam manifest was not found.");
        var contents = File.ReadAllText(manifest);
        var build = ReadField(contents, "buildid");
        if (ReadField(contents, "appid") != "4530370" ||
            !ReadField(contents, "installdir").Equals(game.Name, StringComparison.OrdinalIgnoreCase))
            return new(false, "FM27 Steam manifest does not identify this installation.");
        if (build != supportedBuild)
            return new(false, $"FM27 Steam build {build} is awaiting compatibility verification (expected {supportedBuild}).");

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

        return new(true, $"FM27 Steam build {build} matched the supported fingerprints.");
    }

    private static string ReadField(string contents, string key) => Regex.Match(contents,
        $"(?m)^\\s*\"{key}\"\\s+\"([^\"]+)\"").Groups[1].Value;
}
