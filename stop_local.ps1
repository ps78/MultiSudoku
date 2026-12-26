<#
.SYNOPSIS
    Stops the API host started by run_builder_local.ps1 or run_player_local.ps1.

.DESCRIPTION
    Finds the host in two ways, so it works whether it was started by those scripts or by hand with
    `dotnet run`: the process id recorded in .run/api.pid, and whatever currently listens on port
    5199. Each is sent Ctrl+C first and given time to shut down, so that SQLite folds its write-ahead
    log into the database file; only a host that will not stop is killed, along with its child
    processes, because `dotnet run` holds the port in a child rather than in itself.

    The UI dev servers run in the foreground and stop with Ctrl+C, so they are left alone unless
    -IncludeUi is given. stop.ps1 is the one that stops only those.

.PARAMETER IncludeUi
    Also stop the Vite dev servers on ports 5173 and 5174.

.EXAMPLE
    .\stop_local.ps1

.EXAMPLE
    .\stop_local.ps1 -IncludeUi
#>
[CmdletBinding()]
param(
    [switch]$IncludeUi
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\common.ps1')

Write-Step 'Stopping the API host'

if (Stop-Api) {
    # give the OS a moment to release the socket before reporting success
    Start-Sleep -Milliseconds 500
    if (Test-PortInUse -Port $script:ApiPort) {
        Write-Problem "Port $script:ApiPort is still in use."
    }
    else {
        Write-Info 'API host stopped.'
    }
}
else {
    Write-Info 'API host was not running.'
}

if ($IncludeUi) {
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
}
