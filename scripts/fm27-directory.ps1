# Shared by the Windows install, update, deployment and loader scripts.
function Test-FM27Directory {
    param([string]$Directory)

    if ([string]::IsNullOrWhiteSpace($Directory)) { return $false }
    try { $root = [System.IO.Path]::GetPathRoot($Directory) }
    catch [System.ArgumentException] { return $false }
    if ($root -match '^[A-Za-z]:' -and -not (Get-PSDrive -Name $root[0] -ErrorAction SilentlyContinue)) {
        return $false
    }

    return (Test-Path -LiteralPath (Join-Path $Directory 'fm.exe') -PathType Leaf -ErrorAction SilentlyContinue)
}

function Find-FM27Directory {
    $steamRoots = @(
        (Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -Name SteamPath -ErrorAction SilentlyContinue).SteamPath
        (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam' -Name InstallPath -ErrorAction SilentlyContinue).InstallPath
        (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Valve\Steam' -Name InstallPath -ErrorAction SilentlyContinue).InstallPath
        if (${env:ProgramFiles(x86)}) { [System.IO.Path]::Combine(${env:ProgramFiles(x86)}, 'Steam') }
        if ($env:ProgramFiles) { [System.IO.Path]::Combine($env:ProgramFiles, 'Steam') }
        foreach ($drive in (Get-PSDrive -PSProvider FileSystem)) {
            if ($drive.Name -notmatch '^[A-Za-z]$') { continue }
            foreach ($folder in @('Steam', 'Apps\Steam', 'SteamLibrary')) {
                Join-Path $drive.Root $folder
            }
        }
    )

    $libraries = New-Object 'System.Collections.Generic.List[string]'
    foreach ($steamRoot in $steamRoots | Where-Object { $_ } | Select-Object -Unique) {
        $root = $steamRoot.Replace('/', '\')
        if (-not (Test-Path -LiteralPath $root -PathType Container -ErrorAction SilentlyContinue)) { continue }
        $libraries.Add($root)

        $vdf = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (-not (Test-Path -LiteralPath $vdf -PathType Leaf)) { continue }
        $content = Get-Content -LiteralPath $vdf -Raw -ErrorAction SilentlyContinue
        foreach ($match in [regex]::Matches([string]$content, '"path"\s+"([^"]+)"')) {
            $libraries.Add($match.Groups[1].Value.Replace('\\', '\').Replace('/', '\'))
        }
    }

    foreach ($library in $libraries | Select-Object -Unique) {
        if (-not (Test-Path -LiteralPath $library -PathType Container -ErrorAction SilentlyContinue)) { continue }
        $apps = Join-Path $library 'steamapps'
        $manifest = Join-Path $apps 'appmanifest_4530370.acf'
        $installDirs = @(
            if (Test-Path -LiteralPath $manifest -PathType Leaf) {
                $content = Get-Content -LiteralPath $manifest -Raw -ErrorAction SilentlyContinue
                $match = [regex]::Match([string]$content, '"installdir"\s+"([^"\\/:]+)"')
                if ($match.Success) { $match.Groups[1].Value }
            }
            'Football Manager 27'
        )

        foreach ($name in $installDirs | Select-Object -Unique) {
            $candidate = Join-Path $apps "common\$name"
            if (Test-FM27Directory $candidate) { return $candidate }
        }
    }
}

function Resolve-FM27Directory {
    param([string]$Directory)

    if ([string]::IsNullOrWhiteSpace($Directory)) {
        $Directory = Find-FM27Directory
    }
    if (-not (Test-FM27Directory $Directory)) {
        $location = if ($Directory) { " ($Directory)" } else { '' }
        throw "Football Manager 27 directory$location was not found or does not contain fm.exe. Pass -FM27Dir with your game folder, for example -FM27Dir `"C:\Games\Football Manager 27`"."
    }
    return (Resolve-Path -LiteralPath $Directory).ProviderPath
}
