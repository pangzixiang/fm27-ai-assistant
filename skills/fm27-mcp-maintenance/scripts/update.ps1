param(
    [Parameter(Mandatory = $true)][string]$FM27Dir,
    [Parameter(Mandatory = $true)][string]$PackageZip,
    [Parameter(Mandatory = $true)][string]$ChecksumFile
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'fm27-maintenance.ps1')
$FM27Dir = Resolve-FM27MaintenanceDirectory $FM27Dir
$package = Get-Item -LiteralPath $PackageZip
$packageName = [regex]::Match($package.Name, '^FM27AiAssistant-v(\d+\.\d+\.\d+)-win-x64-full\.zip$')
if ($package.PSIsContainer -or -not $packageName.Success) {
    throw 'Use the FM27AiAssistant Windows x64 full release ZIP.'
}
$releaseVersion = [version]$packageName.Groups[1].Value
$installedVersion = Get-FM27InstalledVersion $FM27Dir
if ($null -eq $installedVersion) { throw 'FM27 MCP is missing. Use the installation prompt in INSTALL.md.' }
if ($releaseVersion -lt $installedVersion) { throw "The package $releaseVersion is older than installed version $installedVersion." }
if ($releaseVersion -eq $installedVersion) {
    Write-Host "FM27 MCP $installedVersion is already installed."
    return
}

$checksums = Get-Content -LiteralPath $ChecksumFile -Raw
$line = '(?im)^([a-f0-9]{64})[ \t]+\*?' + [regex]::Escape($package.Name) + '[ \t]*\r?$'
$entries = [regex]::Matches($checksums, $line)
if ($entries.Count -ne 1 -or (Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash -ne $entries[0].Groups[1].Value) {
    throw "SHA-256 verification failed for $($package.Name)."
}
Assert-FM27Closed

$prefix = Join-Path (Resolve-Path -LiteralPath $env:TEMP).ProviderPath 'fm27-mcp-update-'
$staging = $prefix + [Guid]::NewGuid().ToString('N')
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    Expand-Archive -LiteralPath $package.FullName -DestinationPath $staging
    $versionFile = Join-Path $staging 'version.txt'
    if (-not (Test-Path -LiteralPath $versionFile -PathType Leaf) -or
        [version]([System.IO.File]::ReadAllText($versionFile).Trim()) -ne $releaseVersion) {
        throw 'The package does not contain the matching FM27 MCP version.'
    }
    foreach ($file in @('install.ps1') + @((Get-FM27ProjectFiles).Values)) {
        if (-not (Test-Path -LiteralPath (Join-Path $staging $file) -PathType Leaf)) {
            throw "Incomplete FM27 MCP package: $file"
        }
    }
    & (Join-Path $staging 'install.ps1') -FM27Dir $FM27Dir -ExpectedInstalledVersion $installedVersion
    if ((Get-FM27InstalledVersion $FM27Dir) -ne $releaseVersion) {
        throw "The installed files do not report version $releaseVersion."
    }
    Write-Host "Updated FM27 MCP to $releaseVersion."
} finally {
    $resolved = (Resolve-Path -LiteralPath $staging).ProviderPath
    if ($resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction SilentlyContinue
    }
}
