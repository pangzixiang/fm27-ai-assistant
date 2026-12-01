param(
    [Parameter(Mandatory = $true)][ValidateSet('Status', 'Enable', 'Disable')][string]$Action,
    [Parameter(Mandatory = $true)][string]$FM27Dir
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'fm27-maintenance.ps1')
$FM27Dir = Resolve-FM27MaintenanceDirectory $FM27Dir
$ruleName = 'FM27AiAssistant-MCP'
$legacyRuleName = 'FM27AiAssistant-MCP-LAN'
$program = Join-Path $FM27Dir 'BepInEx\fm27-mcp\Fm27AiAssistant.Mcp.exe'
$port = 5728
if ($env:FM27_MCP_PORT -and (-not [int]::TryParse($env:FM27_MCP_PORT, [ref]$port) -or $port -lt 1 -or $port -gt 65535)) {
    throw 'FM27_MCP_PORT must be a port from 1 to 65535.'
}

function Get-Rule([string]$Name) {
    Get-NetFirewallRule -Name $Name -PolicyStore PersistentStore -ErrorAction SilentlyContinue
}

function Show-Rule([string]$Name) {
    $rule = Get-Rule $Name
    if ($rule) {
        Write-Host "Firewall rule ${Name}: $($rule.Enabled) / $($rule.Profile)"
        $rule | Get-NetFirewallPortFilter | Select-Object Protocol, LocalPort | Format-Table -AutoSize
        $rule | Get-NetFirewallAddressFilter | Select-Object LocalAddress, RemoteAddress | Format-Table -AutoSize
        $rule | Get-NetFirewallApplicationFilter | Select-Object Program | Format-Table -AutoSize
    } else {
        Write-Host "Firewall rule ${Name}: not present"
    }
}

if ($Action -eq 'Status') {
    Write-Host 'The MCP listens on all IPv4 interfaces (0.0.0.0) whenever FM27 is running.'
    Show-Rule $ruleName
    if (Get-Rule $legacyRuleName) { Show-Rule $legacyRuleName }
    return
}

$identity = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Changing the FM27 MCP firewall rule requires elevated PowerShell under the Windows account that starts FM27.'
}

$legacy = Get-Rule $legacyRuleName
if ($legacy) { Remove-NetFirewallRule -Name $legacyRuleName -PolicyStore PersistentStore }
$existing = Get-Rule $ruleName
if ($existing) { Remove-NetFirewallRule -Name $ruleName -PolicyStore PersistentStore }

if ($Action -eq 'Enable') {
    if (-not (Test-Path -LiteralPath $program -PathType Leaf)) { throw 'Install the FM27 MCP first.' }
    New-NetFirewallRule -Name $ruleName -DisplayName 'FM27 MCP' -PolicyStore PersistentStore `
        -Direction Inbound -Action Allow -Enabled True -Profile Any -Protocol TCP -LocalPort $port `
        -Program $program -RemoteAddress Any -EdgeTraversalPolicy Block | Out-Null
    Write-Host "MCP listens on all IPv4 interfaces; firewall rule ${ruleName} allows TCP ${port} from any address."
} else {
    Write-Host 'The FM27 MCP firewall rule was removed.'
}
