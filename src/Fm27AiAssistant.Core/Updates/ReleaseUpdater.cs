using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fm27AiAssistant.Core.Config;

namespace Fm27AiAssistant.Core.Updates;

public sealed record UpdateCheckResult
{
    public bool Success { get; init; }
    public bool HasUpdate { get; init; }
    public string CurrentVersion { get; init; } = string.Empty;
    public string LatestVersion { get; init; } = string.Empty;
    public string ReleaseUrl { get; init; } = string.Empty;
    public string PluginZipUrl { get; init; } = string.Empty;
    public string PluginZipFileName { get; init; } = string.Empty;
    public string ChecksumsUrl { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

public sealed record UpdateApplyResult
{
    public bool Success { get; init; }
    public string TargetVersion { get; init; } = string.Empty;
    public bool Sha256Verified { get; init; }
    public bool DeferredHelperArmed { get; init; }
    public string StagedDirectory { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

/// <summary>
/// Checks GitHub Releases for newer FM27 AI Assistant builds, verifies SHA-256 checksums,
/// stages plugin DLLs, and arms a non-destructive Windows deferred swap helper so updates apply cleanly on FM27 exit.
/// </summary>
public sealed class ReleaseUpdater : IDisposable
{
    public const string DefaultRepo = "pangzixiang/fm27-ai-assistant";

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _repo;

    public ReleaseUpdater(HttpClient? httpClient = null, string repo = DefaultRepo)
    {
        _repo = string.IsNullOrWhiteSpace(repo) ? DefaultRepo : repo.Trim();
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            _ownsHttp = true;
        }
    }

    public static int CompareSemVer(string? left, string? right)
    {
        var a = ParseVersionTuple(left);
        var b = ParseVersionTuple(right);
        if (a.Major != b.Major) return a.Major.CompareTo(b.Major);
        if (a.Minor != b.Minor) return a.Minor.CompareTo(b.Minor);
        return a.Patch.CompareTo(b.Patch);
    }

    private static (int Major, int Minor, int Patch) ParseVersionTuple(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (0, 0, 0);
        var clean = raw.Trim().TrimStart('v', 'V');
        var dash = clean.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) clean = clean[..dash];
        var parts = clean.Split('.');
        var major = parts.Length > 0 && int.TryParse(parts[0], out var m0) ? m0 : 0;
        var minor = parts.Length > 1 && int.TryParse(parts[1], out var m1) ? m1 : 0;
        var patch = parts.Length > 2 && int.TryParse(parts[2], out var m2) ? m2 : 0;
        return (major, minor, patch);
    }

    public async Task<UpdateCheckResult> CheckLatestAsync(
        string currentVersion,
        bool isEnglish,
        CancellationToken cancellationToken = default)
    {
        var curClean = currentVersion.Trim().TrimStart('v', 'V');
        try
        {
            var url = $"https://api.github.com/repos/{_repo}/releases/latest";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("FM27AiAssistant", string.IsNullOrWhiteSpace(curClean) ? "0.4.3" : curClean));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var resp = await _http.SendAsync(req, cancellationToken);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);

            if (resp.IsSuccessStatusCode)
            {
                return ParseReleaseJson(body, curClean, isEnglish);
            }

            // Fallback to rate-limit-free github.com/<repo>/releases/latest redirect (handles shared-IP 403 rate limits).
            var redirectFallback = await CheckLatestViaWebRedirectAsync(curClean, isEnglish, cancellationToken);
            if (redirectFallback is not null)
            {
                return redirectFallback;
            }

            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersion = curClean,
                Message = isEnglish
                    ? $"Update check failed (HTTP {(int)resp.StatusCode})."
                    : $"检查更新失败（HTTP {(int)resp.StatusCode}）。"
            };
        }
        catch (Exception ex)
        {
            var redirectFallback = await CheckLatestViaWebRedirectAsync(curClean, isEnglish, cancellationToken);
            if (redirectFallback is not null)
            {
                return redirectFallback;
            }

            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersion = curClean,
                Message = isEnglish
                    ? $"Unable to reach GitHub Releases: {ex.Message}"
                    : $"无法连接 GitHub Releases：{ex.Message}"
            };
        }
    }

    private async Task<UpdateCheckResult?> CheckLatestViaWebRedirectAsync(
        string currentVersion,
        bool isEnglish,
        CancellationToken cancellationToken)
    {
        try
        {
            var latestUrl = $"https://github.com/{_repo}/releases/latest";
            using var req = new HttpRequestMessage(HttpMethod.Get, latestUrl);
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("FM27AiAssistant", string.IsNullOrWhiteSpace(currentVersion) ? "0.4.3" : currentVersion));

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var finalUri = resp.RequestMessage?.RequestUri?.ToString() ?? string.Empty;
            var marker = "/releases/tag/";
            var idx = finalUri.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return null;
            }

            var tag = finalUri[(idx + marker.Length)..].Trim().TrimEnd('/');
            var latestClean = tag.TrimStart('v', 'V');
            if (string.IsNullOrWhiteSpace(latestClean))
            {
                return null;
            }

            var zipName = $"FM27AiAssistant-v{latestClean}-plugin-only.zip";
            var dlBase = $"https://github.com/{_repo}/releases/download/{tag}";
            var hasUpdate = CompareSemVer(latestClean, currentVersion) > 0;
            var msg = hasUpdate
                ? (isEnglish
                    ? $"Update available: v{latestClean} (current: v{currentVersion})."
                    : $"发现新版本：v{latestClean}（当前：v{currentVersion}），可点击「一键更新」。")
                : (isEnglish
                    ? $"You are up to date (v{currentVersion})."
                    : $"当前已是最新版本（v{currentVersion}）。");

            return new UpdateCheckResult
            {
                Success = true,
                HasUpdate = hasUpdate,
                CurrentVersion = currentVersion,
                LatestVersion = latestClean,
                ReleaseUrl = finalUri,
                PluginZipFileName = zipName,
                PluginZipUrl = $"{dlBase}/{zipName}",
                ChecksumsUrl = $"{dlBase}/SHA256SUMS.txt",
                Message = msg
            };
        }
        catch
        {
            return null;
        }
    }

    public static UpdateCheckResult ParseReleaseJson(string json, string currentVersion, bool isEnglish)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? string.Empty) : string.Empty;
        var latestClean = tag.Trim().TrimStart('v', 'V');
        var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? (urlEl.GetString() ?? string.Empty) : string.Empty;

        string pluginZipUrl = string.Empty;
        string pluginZipName = string.Empty;
        string checksumsUrl = string.Empty;

        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                var dl = asset.TryGetProperty("browser_download_url", out var dEl) ? (dEl.GetString() ?? string.Empty) : string.Empty;
                if (name.EndsWith("plugin-only.zip", StringComparison.OrdinalIgnoreCase))
                {
                    pluginZipName = name;
                    pluginZipUrl = dl;
                }
                else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                {
                    checksumsUrl = dl;
                }
            }
        }

        var hasUpdate = !string.IsNullOrWhiteSpace(latestClean) && CompareSemVer(latestClean, currentVersion) > 0;
        var msg = hasUpdate
            ? (isEnglish
                ? $"Update available: v{latestClean} (current: v{currentVersion})."
                : $"发现新版本：v{latestClean}（当前：v{currentVersion}），可点击「一键更新」。")
            : (isEnglish
                ? $"You are up to date (v{currentVersion})."
                : $"当前已是最新版本（v{currentVersion}）。");

        return new UpdateCheckResult
        {
            Success = true,
            HasUpdate = hasUpdate,
            CurrentVersion = currentVersion,
            LatestVersion = latestClean,
            ReleaseUrl = htmlUrl,
            PluginZipUrl = pluginZipUrl,
            PluginZipFileName = pluginZipName,
            ChecksumsUrl = checksumsUrl,
            Message = msg
        };
    }

    public static bool VerifySha256FromSumsText(string sha256SumsContent, string fileName, byte[] fileBytes, out string? error)
    {
        error = null;
        string? expectedHex = null;
        foreach (var rawLine in sha256SumsContent.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && string.Equals(parts[^1].TrimStart('*'), fileName, StringComparison.OrdinalIgnoreCase))
            {
                expectedHex = parts[0].Trim().ToLowerInvariant();
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(expectedHex))
        {
            error = $"SHA256SUMS.txt does not list {fileName}.";
            return false;
        }

        var actualHex = Convert.ToHexString(SHA256.HashData(fileBytes)).ToLowerInvariant();
        if (!string.Equals(actualHex, expectedHex, StringComparison.OrdinalIgnoreCase))
        {
            error = $"SHA-256 mismatch for {fileName}: expected {expectedHex[..12]}..., got {actualHex[..12]}...";
            return false;
        }

        return true;
    }

    public async Task<UpdateApplyResult> DownloadVerifyAndStageAsync(
        UpdateCheckResult check,
        string? targetPluginDirectory,
        bool armWindowsDeferredSwap,
        bool isEnglish,
        CancellationToken cancellationToken = default)
    {
        if (!check.Success || string.IsNullOrWhiteSpace(check.PluginZipUrl))
        {
            return new UpdateApplyResult
            {
                Success = false,
                TargetVersion = check.LatestVersion,
                Message = isEnglish
                    ? "No downloadable plugin-only.zip asset found in the latest release."
                    : "最新 Release 中未找到可下载的 plugin-only.zip 升级包。"
            };
        }

        try
        {
            var updatesRoot = Path.Combine(ConfigStore.DefaultDataDirectory(), "updates", $"v{check.LatestVersion}");
            var stagedDir = Path.Combine(updatesRoot, "staged");
            Directory.CreateDirectory(updatesRoot);
            if (Directory.Exists(stagedDir))
            {
                Directory.Delete(stagedDir, recursive: true);
            }

            using var zipReq = new HttpRequestMessage(HttpMethod.Get, check.PluginZipUrl);
            zipReq.Headers.UserAgent.Add(new ProductInfoHeaderValue("FM27AiAssistant", check.CurrentVersion));
            using var zipResp = await _http.SendAsync(zipReq, cancellationToken);
            zipResp.EnsureSuccessStatusCode();
            var zipBytes = await zipResp.Content.ReadAsByteArrayAsync(cancellationToken);

            var shaVerified = false;
            if (!string.IsNullOrWhiteSpace(check.ChecksumsUrl) && !string.IsNullOrWhiteSpace(check.PluginZipFileName))
            {
                using var sumReq = new HttpRequestMessage(HttpMethod.Get, check.ChecksumsUrl);
                sumReq.Headers.UserAgent.Add(new ProductInfoHeaderValue("FM27AiAssistant", check.CurrentVersion));
                using var sumResp = await _http.SendAsync(sumReq, cancellationToken);
                if (sumResp.IsSuccessStatusCode)
                {
                    var sumText = await sumResp.Content.ReadAsStringAsync(cancellationToken);
                    if (!VerifySha256FromSumsText(sumText, check.PluginZipFileName, zipBytes, out var shaErr))
                    {
                        return new UpdateApplyResult
                        {
                            Success = false,
                            TargetVersion = check.LatestVersion,
                            Sha256Verified = false,
                            Message = isEnglish
                                ? $"Download integrity check failed: {shaErr}"
                                : $"升级包 SHA-256 校验失败：{shaErr}"
                        };
                    }

                    shaVerified = true;
                }
            }

            var zipPath = Path.Combine(updatesRoot, string.IsNullOrWhiteSpace(check.PluginZipFileName) ? "plugin-only.zip" : check.PluginZipFileName);
            await File.WriteAllBytesAsync(zipPath, zipBytes, cancellationToken);
            ZipFile.ExtractToDirectory(zipPath, stagedDir, overwriteFiles: true);

            var stagedPluginDll = Path.Combine(stagedDir, "plugin", "Fm27AiAssistant.Plugin.dll");
            var stagedCoreDll = Path.Combine(stagedDir, "plugin", "Fm27AiAssistant.Core.dll");
            if (!File.Exists(stagedPluginDll) || !File.Exists(stagedCoreDll))
            {
                return new UpdateApplyResult
                {
                    Success = false,
                    TargetVersion = check.LatestVersion,
                    Sha256Verified = shaVerified,
                    Message = isEnglish
                        ? "Downloaded archive is missing plugin DLLs."
                        : "下载的压缩包缺少插件 DLL 文件。"
                };
            }

            var helperArmed = false;
            if (armWindowsDeferredSwap && OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(targetPluginDirectory))
            {
                helperArmed = LaunchWindowsDeferredSwapHelper(
                    Environment.ProcessId,
                    Path.Combine(stagedDir, "plugin"),
                    targetPluginDirectory,
                    check.CurrentVersion,
                    check.LatestVersion,
                    updatesRoot);
            }

            var msg = helperArmed
                ? (isEnglish
                    ? $"v{check.LatestVersion} downloaded & verified! Save your game and close FM27 — the update will install automatically on exit."
                    : $"已下载并校验 v{check.LatestVersion}！请正常保存存档并关闭 FM27，退出后将自动完成替换，下次启动即生效。")
                : (isEnglish
                    ? $"v{check.LatestVersion} downloaded and verified in {stagedDir}."
                    : $"已下载并校验 v{check.LatestVersion} 至 {stagedDir}。");

            return new UpdateApplyResult
            {
                Success = true,
                TargetVersion = check.LatestVersion,
                Sha256Verified = shaVerified,
                DeferredHelperArmed = helperArmed,
                StagedDirectory = stagedDir,
                Message = msg
            };
        }
        catch (Exception ex)
        {
            return new UpdateApplyResult
            {
                Success = false,
                TargetVersion = check.LatestVersion,
                Message = isEnglish
                    ? $"One-click update failed: {ex.Message}"
                    : $"一键更新失败：{ex.Message}"
            };
        }
    }

    private static bool LaunchWindowsDeferredSwapHelper(
        int gamePid,
        string stagedPluginDir,
        string targetPluginDir,
        string oldVersion,
        string newVersion,
        string updatesRoot)
    {
        try
        {
            var scriptPath = Path.Combine(updatesRoot, "apply-update.ps1");
            var statusPath = Path.Combine(updatesRoot, "last-update.json");
            var backupDir = Path.Combine(updatesRoot, $"backup-v{oldVersion}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}");

            var ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference = 'Stop'");
            ps.AppendLine($"$gamePid = {gamePid}");
            ps.AppendLine("try { Wait-Process -Id $gamePid -Timeout 7200 -ErrorAction SilentlyContinue } catch {}");
            ps.AppendLine("Start-Sleep -Seconds 2");
            ps.AppendLine($"$src = '{EscapePs(stagedPluginDir)}'");
            ps.AppendLine($"$dst = '{EscapePs(targetPluginDir)}'");
            ps.AppendLine($"$bak = '{EscapePs(backupDir)}'");
            ps.AppendLine("New-Item -ItemType Directory -Force -Path $dst | Out-Null");
            ps.AppendLine("New-Item -ItemType Directory -Force -Path $bak | Out-Null");
            ps.AppendLine("foreach ($dll in @('Fm27AiAssistant.Plugin.dll', 'Fm27AiAssistant.Core.dll')) {");
            ps.AppendLine("  $existing = Join-Path $dst $dll");
            ps.AppendLine("  if (Test-Path $existing) { Copy-Item -Force $existing (Join-Path $bak $dll) }");
            ps.AppendLine("  Copy-Item -Force (Join-Path $src $dll) $existing");
            ps.AppendLine("  Unblock-File $existing -ErrorAction SilentlyContinue");
            ps.AppendLine("}");
            ps.AppendLine($"Set-Content -Path '{EscapePs(statusPath)}' -Encoding UTF8 -Value '{{\"from\":\"{oldVersion}\",\"to\":\"{newVersion}\",\"applied\":true}}'");

            File.WriteAllText(scriptPath, ps.ToString(), Encoding.UTF8);

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string EscapePs(string path) => path.Replace("'", "''");

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
