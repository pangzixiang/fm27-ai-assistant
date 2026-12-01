param(
    [Parameter(Mandatory = $true)][ValidateSet('Status', 'Enable', 'Disable', 'Revoke')][string]$Action,
    [Parameter(Mandatory = $true)][string]$FM27Dir,
    [string]$ListenAddress,
    [string]$ClientAddress,
    [switch]$AllowConfirm
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'fm27-maintenance.ps1')
$FM27Dir = Resolve-FM27MaintenanceDirectory $FM27Dir
$dataDir = Get-FM27McpDirectory
$configPath = Join-Path $dataDir 'mcp.json'
$ruleName = 'FM27AiAssistant-MCP-LAN'
$program = Join-Path $FM27Dir 'BepInEx\fm27-mcp\Fm27AiAssistant.Mcp.exe'
$port = 5728
if ($env:FM27_MCP_PORT -and (-not [int]::TryParse($env:FM27_MCP_PORT, [ref]$port) -or $port -lt 1 -or $port -gt 65535)) {
    throw 'FM27_MCP_PORT must be a port from 1 to 65535.'
}

function Read-LanConfig {
    if (Test-Path -LiteralPath $configPath -PathType Leaf) {
        return (Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json)
    }
    return [pscustomobject]@{ lanEnabled = $false; listenAddress = ''; certificateThumbprint = ''; clients = @() }
}

function Require-PrivateAddress([string]$value) {
    $address = $null
    if (-not [System.Net.IPAddress]::TryParse($value, [ref]$address) -or
        $address.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) {
        throw 'Supply a private IPv4 address.'
    }
    $bytes = $address.GetAddressBytes()
    if ($bytes[0] -ne 10 -and ($bytes[0] -ne 172 -or $bytes[1] -lt 16 -or $bytes[1] -gt 31) -and
        ($bytes[0] -ne 192 -or $bytes[1] -ne 168)) {
        throw 'Supply a private IPv4 address.'
    }
    return $address.ToString()
}

function Show-LanConfig($config) {
    Write-Host "LAN access on next FM27 start: $([bool]$config.lanEnabled)"
    if ($config.lanEnabled) { Write-Host "MCP URL: https://$($config.listenAddress):$port/mcp" }
    foreach ($client in ($config.clients | Where-Object { $_ })) {
        $role = if ($client.canConfirm) { 'read, propose and confirm' } else { 'read and propose' }
        Write-Host "$($client.address) ($role)"
    }
}

function Set-LanFirewall($config) {
    $existing = Get-NetFirewallRule -Name $ruleName -PolicyStore PersistentStore -ErrorAction SilentlyContinue
    if ($config.lanEnabled) {
        $rule = @{
            Name = $ruleName
            PolicyStore = 'PersistentStore'
            Direction = 'Inbound'
            Action = 'Allow'
            Enabled = 'True'
            Profile = 'Private'
            LocalAddress = Require-PrivateAddress $config.listenAddress
            RemoteAddress = @($config.clients | ForEach-Object { Require-PrivateAddress $_.address })
            LocalPort = $port
            Protocol = 'TCP'
            Program = $program
            EdgeTraversalPolicy = 'Block'
        }
        if ($existing) { Set-NetFirewallRule @rule | Out-Null }
        else { New-NetFirewallRule @rule -DisplayName 'FM27 MCP LAN' | Out-Null }
    } elseif ($existing) {
        Remove-NetFirewallRule -Name $ruleName -PolicyStore PersistentStore
    }
}

function Get-LanTokenHash([string]$token) {
    $hasher = [System.Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($hasher.ComputeHash([Text.Encoding]::UTF8.GetBytes($token))).Replace('-', '') }
    finally { $hasher.Dispose() }
}

if ($Action -eq 'Status') {
    Show-LanConfig (Read-LanConfig)
    return
}
Assert-FM27Closed
$identity = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Changing the FM27 LAN firewall rule requires elevated PowerShell under the Windows account that starts FM27.'
}

$lock = Open-FM27MaintenanceLock $FM27Dir
try {
    $before = Read-LanConfig
    $config = [pscustomobject]@{
        lanEnabled = [bool]$before.lanEnabled
        listenAddress = [string]$before.listenAddress
        certificateThumbprint = [string]$before.certificateThumbprint
        clients = @($before.clients | Where-Object { $_ })
    }

    switch ($Action) {
        'Disable' { $config.lanEnabled = $false }
        'Revoke' {
            $ClientAddress = Require-PrivateAddress $ClientAddress
            $config.clients = @($config.clients | Where-Object { $_.address -ne $ClientAddress })
            if ($config.clients.Count -eq 0) { $config.lanEnabled = $false }
        }
        'Enable' {
            if (-not (Test-Path -LiteralPath $program -PathType Leaf)) { throw 'Install the FM27 MCP first.' }
            $ListenAddress = Require-PrivateAddress $ListenAddress
            $ClientAddress = Require-PrivateAddress $ClientAddress
            $adapter = Get-NetIPAddress -IPAddress $ListenAddress -AddressFamily IPv4
            if ((Get-NetConnectionProfile -InterfaceIndex $adapter.InterfaceIndex).NetworkCategory -ne 'Private') {
                throw 'The selected game-computer address must belong to a Windows Private network.'
            }

            $certificate = $null
            if ($config.listenAddress -eq $ListenAddress -and $config.certificateThumbprint -match '^[a-fA-F0-9]{40}$') {
                $certificate = Get-Item -LiteralPath "Cert:\CurrentUser\My\$($config.certificateThumbprint)" -ErrorAction SilentlyContinue
            }
            if (-not $certificate -or -not $certificate.HasPrivateKey -or $certificate.NotAfter -le (Get-Date)) {
                $certificateOptions = @{
                    Type = 'Custom'
                    Subject = "CN=FM27 MCP $ListenAddress"
                    CertStoreLocation = 'Cert:\CurrentUser\My'
                    KeyAlgorithm = 'RSA'
                    KeyLength = 2048
                    HashAlgorithm = 'SHA256'
                    KeyUsage = @('DigitalSignature', 'KeyEncipherment')
                    KeyExportPolicy = 'NonExportable'
                    NotAfter = (Get-Date).AddYears(1)
                    TextExtension = @("2.5.29.17={text}IPAddress=$ListenAddress", '2.5.29.37={text}1.3.6.1.5.5.7.3.1')
                }
                $certificate = New-SelfSignedCertificate @certificateOptions
            }
            if ($config.listenAddress -ne $ListenAddress) { $config.clients = @() }
            $config.listenAddress = $ListenAddress
            $config.certificateThumbprint = $certificate.Thumbprint
            $config.lanEnabled = $true

            New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
            $tokenPath = Join-Path $dataDir "lan-client-$ClientAddress.txt"
            $client = $config.clients | Where-Object { $_.address -eq $ClientAddress } | Select-Object -First 1
            $token = if (Test-Path -LiteralPath $tokenPath -PathType Leaf) { [IO.File]::ReadAllText($tokenPath).Trim() }
            if (-not $client -or $token -notmatch '^[0-9A-Fa-f]{64}$' -or (Get-LanTokenHash $token) -ne $client.tokenSha256) {
                $bytes = New-Object byte[] 32
                $random = [Security.Cryptography.RandomNumberGenerator]::Create()
                try { $random.GetBytes($bytes) } finally { $random.Dispose() }
                $token = [BitConverter]::ToString($bytes).Replace('-', '')
                [IO.File]::WriteAllText($tokenPath, $token)
            }
            $config.clients = @($config.clients | Where-Object { $_.address -ne $ClientAddress }) + @(
                [pscustomobject]@{ address = $ClientAddress; tokenSha256 = Get-LanTokenHash $token; canConfirm = $AllowConfirm.IsPresent }
            )

            $publicCert = Join-Path $dataDir "lan-server-$($certificate.Thumbprint).cer"
            $base64 = [Convert]::ToBase64String($certificate.RawData, [Base64FormattingOptions]::InsertLineBreaks)
            [IO.File]::WriteAllLines($publicCert, @('-----BEGIN CERTIFICATE-----', $base64, '-----END CERTIFICATE-----'))
        }
    }

    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
    $temporary = Join-Path $dataDir ('mcp-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    [IO.File]::WriteAllText($temporary, ($config | ConvertTo-Json -Depth 4))
    try {
        Assert-FM27Closed
        Set-LanFirewall $config
        if (Test-Path -LiteralPath $configPath -PathType Leaf) {
            [IO.File]::Replace($temporary, $configPath, ($configPath + '.bak'))
        } else {
            [IO.File]::Move($temporary, $configPath)
        }
    } catch {
        try { Set-LanFirewall $before }
        catch { Write-Warning 'Could not restore the previous FM27 firewall rule. Review LAN status before starting FM27.' }
        throw
    } finally { [IO.File]::Delete($temporary) }

    Show-LanConfig $config
    if ($Action -eq 'Enable') {
        Write-Host "Client token file: $tokenPath"
        Write-Host "Public certificate: $publicCert"
        Write-Host "Certificate file SHA-256: $((Get-FileHash -LiteralPath $publicCert -Algorithm SHA256).Hash)"
    }
    Write-Host 'Changes take effect at the next normal Steam launch of FM27.'
} finally { $lock.Dispose() }
