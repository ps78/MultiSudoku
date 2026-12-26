<#
.SYNOPSIS
    Runs the desktop builder UI against a backend on this machine, starting the API host if it is not
    already up.

.DESCRIPTION
    The API host runs in the background on http://localhost:5199 against the local database and
    keeps running after this script exits; stop it with stop_local.ps1. The Vite dev server runs in
    the foreground on http://localhost:5173 and stops with Ctrl+C.

    This is the one to use while changing the backend. run_builder.ps1 points the same UI at the
    Pi instead.

.PARAMETER NoBrowser
    Do not open a browser window once the dev server is ready.

.PARAMETER SkipBackend
    Do not touch the API host. Useful when it is already running under a debugger.

.EXAMPLE
    .\run_builder_local.ps1

.EXAMPLE
    .\run_builder_local.ps1 -SkipBackend
#>
[CmdletBinding()]
param(
    [switch]$NoBrowser,
    [switch]$SkipBackend
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\common.ps1')

if (-not $SkipBackend) {
    Start-Api
}

Start-Ui -App 'builder' -ApiTarget $script:ApiUrl -NoBrowser:$NoBrowser
