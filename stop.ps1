<#
.SYNOPSIS
    Stops the UI dev servers started by run_builder.ps1 or run_player.ps1.

.DESCRIPTION
    Those launchers start nothing else on this machine — the backend they use is the one on the Pi
    — so the dev servers on ports 5173 and 5174 are all there is to stop here. They run in the
    foreground and stop with Ctrl+C too; this is for the ones left behind by a closed terminal.

    The backend on the Pi is deliberately not touched: stopping a service other people may be
    using is not something a local UI script should do as a side effect. Use `./pi.sh down` for
    that.

    To stop a backend running on this machine, use stop_local.ps1.

.EXAMPLE
    .\stop.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\common.ps1')

Write-Step 'Stopping the UI dev servers'

$stoppedAny = $false

foreach ($name in $script:UiApps.Keys) {
    $config = $script:UiApps[$name]
    $listener = Get-ListenerPid -Port $config.Port
    if ($null -ne $listener) {
        Write-Info "Stopping $($config.Title) (pid $listener, port $($config.Port))"
        Stop-ProcessTree -Id $listener
        $stoppedAny = $true
    }
}

if (-not $stoppedAny) {
    Write-Info 'No UI dev server was running.'
}

if (Test-PortInUse -Port $script:ApiPort) {
    Write-Info "An API host is still running on port $script:ApiPort. Stop it with stop_local.ps1."
}

Write-Info "The backend on the Pi is untouched. Use './pi.sh down' to stop it."
