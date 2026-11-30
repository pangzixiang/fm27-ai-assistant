using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Fm27AiAssistant.Bootstrap;

namespace Doorstop;

/// <summary>Checks the installed Steam build before invoking the bundled BepInEx entry point.</summary>
internal static class Entrypoint
{
    public static void Start()
    {
        try
        {
            using var game = Process.GetCurrentProcess();
            var executable = game.MainModule?.FileName ?? throw new InvalidOperationException("FM27 executable path is unavailable.");
            var decision = SteamBuildGate.Check(executable, SteamBuildGate.SupportedBuild, SteamBuildGate.SupportedFiles);
            Report(decision.Message);
            if (!decision.Supported) return;

            var folder = Path.GetDirectoryName(typeof(Entrypoint).Assembly.Location)!;
            var loaderPath = Path.Combine(folder, "BepInEx.Unity.IL2CPP.dll");
            using (var input = File.OpenRead(loaderPath))
            using (var hash = SHA256.Create())
            {
                var actual = Convert.ToHexString(hash.ComputeHash(input));
                if (actual != "2060949CA0DB6FDBF47F4A9C5D9AEB3535292EFA79C05C438661F406A40B30AC")
                    throw new InvalidDataException("The bundled BepInEx IL2CPP preloader is not the supported build.");
            }
            var bepinex = Assembly.LoadFrom(loaderPath);
            var entry = bepinex.GetType("Doorstop.Entrypoint", throwOnError: true)!;
            var start = entry.GetMethod("Start", BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMethodException(entry.FullName, "Start");
            AppDomain.CurrentDomain.SetData("Fm27AiAssistant.VerifiedSteamBuild", SteamBuildGate.SupportedBuild);
            start.Invoke(null, null);
        }
        catch (Exception ex)
        {
            Report($"FM27 interface startup stopped: {ex.GetBaseException().Message}");
        }
    }

    private static void Report(string message)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FM27AiAssistant");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "bootstrap.log"), $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (Exception) { }
    }
}
