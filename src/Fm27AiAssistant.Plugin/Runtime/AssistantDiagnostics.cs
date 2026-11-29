using System.Diagnostics;
using System.Text;
using System.Reflection;
using Fm27AiAssistant.Core.Config;

namespace Fm27AiAssistant.Plugin.Runtime;

internal static class AssistantDiagnostics
{
    private const int MaxFileBytes = 256 * 1024;
    private const int ArchivedFiles = 2;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, long> LastErrors = new();
    private static readonly string SessionId = Guid.NewGuid().ToString("N")[..8];

    internal static string DirectoryPath => Path.Combine(ConfigStore.DefaultDataDirectory(), "logs");
    private static string LogPath => Path.Combine(DirectoryPath, "assistant.log");

    internal static void Start(string gameVersion, string unityVersion)
    {
        // A durable session-start without an orderly end leaves the last completed event available after a crash.
        var assembly = typeof(Plugin).Assembly;
        var build = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? Plugin.Version;
        Record("session.start", $"plugin={Plugin.Version} build={build} module={assembly.ManifestModule.ModuleVersionId} fm={gameVersion} unity={unityVersion} pid={Environment.ProcessId}");
        Record("session.crash-paths", @"%TEMP%\Sports Interactive\Football Manager 27\Crashes | Documents\Sports Interactive\Football Manager 27\crash dumps | %USERPROFILE%\AppData\LocalLow\Sports Interactive\Football Manager 27\Player.log | FM27/BepInEx/LogOutput.log");
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    internal static void Stop()
    {
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        Record("session.end");
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        if (args.ExceptionObject is Exception exception)
            Failure("runtime.unhandled", exception, throttle: false);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args) =>
        Failure("runtime.unobserved-task", args.Exception);

    internal static void Failure(string operation, Exception exception, bool throttle = true)
    {
        try
        {
            // Exception messages, stack file paths and data can contain credentials or prompts.
            var source = new StackTrace(exception, fNeedFileInfo: false).GetFrames()
                .Take(5)
                .Select(frame => frame.GetMethod())
                .Where(method => method is not null)
                .Select(method => $"{method!.DeclaringType?.FullName}.{method.Name}");
            lock (Gate)
            {
                var now = Environment.TickCount64;
                if (throttle && LastErrors.TryGetValue(operation, out var last) && now - last < 30_000) return;
                LastErrors[operation] = now;
                Record(operation, $"exception={exception.GetType().FullName} hresult=0x{exception.HResult:X8} frames={string.Join(" > ", source)}");
            }
        }
        catch
        {
            // Diagnostics must never interrupt FM27, including during an unhandled exception.
        }
    }

    // Call sites pass only constants, booleans, counts, enum names and build identifiers.
    internal static void Record(string operation, string metadata = "")
    {
        try
        {
            var line = Encoding.UTF8.GetBytes($"{DateTimeOffset.UtcNow:O} [{SessionId}] {operation} {metadata}{Environment.NewLine}");
            lock (Gate)
            {
                Directory.CreateDirectory(DirectoryPath);
                var path = LogPath;
                if (File.Exists(path) && new FileInfo(path).Length + line.Length > MaxFileBytes)
                {
                    for (var i = ArchivedFiles; i > 1; i--)
                    {
                        var older = $"{path}.{i - 1}";
                        if (File.Exists(older)) File.Move(older, $"{path}.{i}", overwrite: true);
                    }
                    File.Move(path, $"{path}.1", overwrite: true);
                }
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                stream.Write(line);
                stream.Flush(flushToDisk: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A read-only or full disk should not block gameplay.
        }
    }
}
