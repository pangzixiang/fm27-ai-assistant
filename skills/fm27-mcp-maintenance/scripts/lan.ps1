param(
    [Parameter(Mandatory = $true)][ValidateSet('Status', 'Enable', 'Disable')][string]$Action,
    [Parameter(Mandatory = $true)][string]$FM27Dir,
    [string]$ListenAddress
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
    return [pscustomobject]@{ lanEnabled = $false; listenAddress = '' }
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
    if ($config.lanEnabled) {
        Write-Host "MCP URL: http://$($config.listenAddress):$port/mcp"
        Write-Host 'Access scope: the selected private IPv4 subnet.'
    }
}

function Set-LanFirewall($config, [string[]]$RemoteAddresses = @('LocalSubnet')) {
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
            RemoteAddress = $RemoteAddresses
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
        lanEnabled = $Action -eq 'Enable'
        listenAddress = [string]$before.listenAddress
    }

    if ($config.lanEnabled) {
        if (-not (Test-Path -LiteralPath $program -PathType Leaf)) { throw 'Install the FM27 MCP first.' }
        $config.listenAddress = Require-PrivateAddress $ListenAddress
        $adapter = Get-NetIPAddress -IPAddress $config.listenAddress -AddressFamily IPv4
        if ((Get-NetConnectionProfile -InterfaceIndex $adapter.InterfaceIndex).NetworkCategory -ne 'Private') {
            throw 'The selected game-computer address must belong to a Windows Private network.'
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
        try {
            $previousAddresses = if ($before.clients) {
                @($before.clients | ForEach-Object { Require-PrivateAddress $_.address })
            } else { @('LocalSubnet') }
            Set-LanFirewall $before $previousAddresses
        }
        catch { Write-Warning 'Could not restore the previous FM27 firewall rule. Review LAN status before starting FM27.' }
        throw
    } finally { [IO.File]::Delete($temporary) }

    Show-LanConfig $config
    Write-Host 'Changes take effect at the next normal Steam launch of FM27.'
} finally { $lock.Dispose() }
