<#
.SYNOPSIS
    Builds the solver the player runs in the browser, into ui/apps/ui-app/public/engine.

.DESCRIPTION
    The player launchers do this by themselves (an interpreted build, when the sources have changed),
    and pi.sh deploy does it with -Aot. Run it by hand to get the ahead-of-time build into a dev
    server, or to rebuild regardless.

.PARAMETER Aot
    Compile ahead of time: what a deploy ships, several minutes to build, and needs the wasm-tools
    workload (dotnet workload install wasm-tools, elevated).

.PARAMETER Force
    Build even when what is there was built from the same sources.

.EXAMPLE
    .\scripts\build-engine.ps1 -Aot
#>
[CmdletBinding()]
param(
    [switch]$Aot,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')

Assert-Command -Name 'dotnet' -Hint 'Install the .NET SDK.'
Publish-Engine -Aot:$Aot -Force:$Force
