<#
.SYNOPSIS
    Runs the desktop builder UI against the backend on the Pi.

.DESCRIPTION
    Nothing is started locally except the UI. The dev server proxies /api to
    http://AndromedaPI:8081, so the browser stays on one origin and the store behind it is the
    deployed one — the whole 3.1M-puzzle corpus, not whatever this machine happens to have
    imported. The Vite dev server runs in the foreground on http://localhost:5173 and stops with
    Ctrl+C.

    For a backend on this machine instead, use run_builder_local.ps1. To deploy, start, stop or
    look at the Pi itself, use pi.sh.

.PARAMETER NoBrowser
    Do not open a browser window once the dev server is ready.

.PARAMETER Anyway
    Start the UI even if the Pi is not answering. Useful when the backend is on its way up.

.EXAMPLE
    .\run_builder.ps1

.EXAMPLE
    .\run_builder.ps1 -NoBrowser
#>
[CmdletBinding()]
param(
    [switch]$NoBrowser,
    [switch]$Anyway
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'scripts\common.ps1')

Write-Step "Using the published backend at $script:BuilderUrl"
Write-Info 'The UI is this working copy; the store is the one on the Pi. The proxy proves who it is'
Write-Info 'with an Access service token, because it is not a browser and has no Access cookie.'

# Before the health check, because a missing token is the likelier problem and the one with a
# longer answer. The check below asks a public endpoint and would pass without one, leaving the
# failure to show up as a builder where everything is inexplicably empty.
Assert-AccessToken

if (-not $Anyway) {
    Assert-PublishedApi -ApiUrl $script:BuilderUrl -Headers @{
        'CF-Access-Client-Id'     = $script:AccessClientId
        'CF-Access-Client-Secret' = $script:AccessClientSecret
    }
    Write-Info 'Healthy.'
}

Start-Ui -App 'builder' -ApiTarget $script:BuilderUrl -NoBrowser:$NoBrowser
