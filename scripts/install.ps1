param(
    [string]$FM27Dir = "",
    [switch]$SkipBepInEx
)

$ErrorActionPreference = "Stop"

function Find-FM27Directory {
    $candidates = New-Object System.Collections.Generic.List[string]

    # 1. Parse Steam libraryfolders.vdf from common Steam installs / Registry
    $steamRoots = @(
        (Get-ItemProperty -Path "HKCU:\Software\Valve\Steam" -Name "SteamPath" -ErrorAction SilentlyContinue).SteamPath,
        "C:\Program Files (x86)\Steam",
        "C:\Apps\Steam",
        "D:\Steam",
        "D:\SteamLibrary",
        "E:\SteamLibrary",
        "F:\SteamLibrary"
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique

    foreach ($root in $steamRoots) {
        $normRoot = $root -replace '/', '\'
        $candidates.Add((Join-Path $normRoot "steamapps\common\Football Manager 27"))

        $vdf = Join-Path $normRoot "steamapps\libraryfolders.vdf"
        if (Test-Path $vdf) {
            $content = Get-Content $vdf -Raw -ErrorAction SilentlyContinue
            foreach ($m in [regex]::Matches($content, '"path"\s+"([^"]+)"')) {
                $libPath = $m.Groups[1].Value -replace '\\\\', '\'
                $candidates.Add((Join-Path $libPath "steamapps\common\Football Manager 27"))
            }
        }
    }

    foreach ($dir in ($candidates | Select-Object -Unique)) {
        if (Test-Path (Join-Path $dir "fm.exe")) {
            return $dir
        }
    }

    return ""
}

if ([string]::IsNullOrWhiteSpace($FM27Dir)) {
    $FM27Dir = Find-FM27Directory
}

if ([string]::IsNullOrWhiteSpace($FM27Dir) -or -not (Test-Path (Join-Path $FM27Dir "fm.exe"))) {
    throw "未自动找到 Football Manager 27 安装目录（需包含 fm.exe）。请通过参数指定，例如：`n  powershell -ExecutionPolicy Bypass -File .\install.ps1 -FM27Dir `"D:\SteamLibrary\steamapps\common\Football Manager 27`""
}

$fmRunning = Get-Process -Name "fm" -ErrorAction SilentlyContinue
if ($fmRunning) {
    throw "检测到 Football Manager 27 (fm.exe) 正在运行，请先关闭游戏后再执行安装。"
}

Write-Host "目标 FM27 目录：$FM27Dir" -ForegroundColor Cyan

# Unblock downloaded release files so Windows SmartScreen does not block the DLLs
Get-ChildItem -Path $PSScriptRoot -Recurse -File | Unblock-File -ErrorAction SilentlyContinue

# 1. Install bundled BepInEx 6 (if included in this full release zip and not skipped)
$bundledBepDir = Join-Path $PSScriptRoot "bepinex"
$bepCoreDll = Join-Path $FM27Dir "BepInEx\core\BepInEx.Core.dll"
if (-not $SkipBepInEx -and (Test-Path $bundledBepDir)) {
    if (-not (Test-Path $bepCoreDll)) {
        Write-Host "正在安装 BepInEx 6.0.0-be.791 (IL2CPP win-x64)..." -ForegroundColor Yellow
        Copy-Item -Path (Join-Path $bundledBepDir "*") -Destination $FM27Dir -Recurse -Force
    } else {
        Write-Host "检测到目录已安装 BepInEx，保留现有 BepInEx 核心与 interop。" -ForegroundColor Green
    }

    # Ensure BepInEx.cfg disables popup console window by default
    $cfgDir = Join-Path $FM27Dir "BepInEx\config"
    $cfgPath = Join-Path $cfgDir "BepInEx.cfg"
    if (-not (Test-Path $cfgPath)) {
        New-Item -ItemType Directory -Force -Path $cfgDir | Out-Null
        Set-Content -Path $cfgPath -Encoding UTF8 -Value "[Logging.Console]`nEnabled = false`n`n[Logging.Disk]`nEnabled = true`nWriteUnityLog = false`n"
    }
} elseif (-not (Test-Path $bepCoreDll)) {
    Write-Warning "未检测到 BepInEx 6 IL2CPP，且当前安装包为 plugin-only 版本。请下载 win-x64-full 完整包，或先手动安装 BepInEx 6.0.0-be.791 (IL2CPP win-x64)。"
}

# 2. Deploy FM27 AI Assistant plugin DLLs
$pluginSrc = Join-Path $PSScriptRoot "plugin"
$pluginDll = Join-Path $pluginSrc "Fm27AiAssistant.Plugin.dll"
$coreDll = Join-Path $pluginSrc "Fm27AiAssistant.Core.dll"

if (-not (Test-Path $pluginDll) -or -not (Test-Path $coreDll)) {
    throw "安装包内缺少 plugin\Fm27AiAssistant.Plugin.dll 或 Fm27AiAssistant.Core.dll。"
}

$pluginDest = Join-Path $FM27Dir "BepInEx\plugins\Fm27AiAssistant"
New-Item -ItemType Directory -Force -Path $pluginDest | Out-Null
Copy-Item -Force $pluginDll (Join-Path $pluginDest "Fm27AiAssistant.Plugin.dll")
Copy-Item -Force $coreDll (Join-Path $pluginDest "Fm27AiAssistant.Core.dll")

# Unblock copied files in game folder too
Get-ChildItem -Path $pluginDest -File | Unblock-File -ErrorAction SilentlyContinue
if (Test-Path (Join-Path $FM27Dir "winhttp.dll")) {
    Unblock-File (Join-Path $FM27Dir "winhttp.dll") -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "安装完成！" -ForegroundColor Green
Write-Host "已部署插件至：$pluginDest"
Write-Host ""
Write-Host "下一步：" -ForegroundColor Cyan
Write-Host "  1. 从 Steam 正常启动 Football Manager 27（首次安装 BepInEx 启动耗时约 1-2 分钟以生成 interop，属正常现象）。"
Write-Host "  2. 进入游戏后，点击屏幕最右侧的「AI 助教」贴边拉手，或按 F8 展开面板（拉手可上下拖动）。"
Write-Host "  3. 切换到「模型设置」，填入你的 OpenAI 兼容 / DGX API 地址、模型 ID 与 API Key，点击「保存配置」和「测试连接」。"
Write-Host "  4. 如需临时禁用模组，关闭游戏后运行 .\disable-mod.ps1；恢复运行 .\enable-mod.ps1。"
