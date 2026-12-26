<#
.SYNOPSIS
    Runs the phone-sized player UI against a backend on this machine, starting the API host if it is not
    already up.

.DESCRIPTION
    The API host runs in the background on http://localhost:5199 against the local database and
    keeps running after this script exits; stop it with stop_local.ps1. The Vite dev server runs in
    the foreground on http://localhost:5174 and stops with Ctrl+C.

    This is the one to use while changing the backend. run_player.ps1 points the same UI at the
    Pi instead.

.PARAMETER NoBrowser
    Do not open a browser window once the dev server is ready.

.PARAMETER SkipBackend
    Do not touch the API host. Useful when it is already running under a debugger.

.PARAMETER Https
    Serve the UI over HTTPS on every network interface, with a self-signed certificate, so that a
    phone on the same network can open it and use its camera (the scan lab, #scan-lab). A camera is
    only given to a secure context, which a LAN address over plain HTTP is not.

.EXAMPLE
    .\run_player_local.ps1

.EXAMPLE
    .\run_player_local.ps1 -SkipBackend
#>
[CmdletBinding()]
param(
    [switch]$NoBrowser,
    [switch]$SkipBackend,
    [switch]$Https
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\common.ps1')

if (-not $SkipBackend) {
    Start-Api
}

Start-Ui -App 'player' -ApiTarget $script:ApiUrl -NoBrowser:$NoBrowser -Https:$Https
