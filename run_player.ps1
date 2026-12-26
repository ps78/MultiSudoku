<#
.SYNOPSIS
    Runs the phone-sized player UI against the backend on the Pi.

.DESCRIPTION
    Nothing is started locally except the UI. The dev server proxies /api to
    http://AndromedaPI:8081, so the browser stays on one origin and the store behind it is the
    deployed one — the whole 3.1M-puzzle corpus, not whatever this machine happens to have
    imported. The Vite dev server runs in the foreground on http://localhost:5174 and stops with
    Ctrl+C.

    For a backend on this machine instead, use run_player_local.ps1. To deploy, start, stop or
    look at the Pi itself, use pi.sh.

.PARAMETER NoBrowser
    Do not open a browser window once the dev server is ready.

.PARAMETER Anyway
    Start the UI even if the Pi is not answering. Useful when the backend is on its way up.

.PARAMETER Https
    Serve the UI over HTTPS on every network interface, with a self-signed certificate, so that a
    phone on the same network can open it and use its camera (the scan lab, #scan-lab). A camera is
    only given to a secure context, which a LAN address over plain HTTP is not.

.EXAMPLE
    .\run_player.ps1

.EXAMPLE
    .\run_player.ps1 -NoBrowser
#>
[CmdletBinding()]
param(
    [switch]$NoBrowser,
    [switch]$Anyway,
    [switch]$Https
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\common.ps1')

Write-Step "Using the published backend at $script:PlayerUrl"
Write-Info 'The UI is this working copy; the store is the one on the Pi. You will be asked to sign in,'
Write-Info 'the same way as on the published app - the session cookie travels through the proxy.'

if (-not $Anyway) {
    Assert-PublishedApi -ApiUrl $script:PlayerUrl
    Write-Info 'Healthy.'
}

Start-Ui -App 'player' -ApiTarget $script:PlayerUrl -NoBrowser:$NoBrowser -Https:$Https
