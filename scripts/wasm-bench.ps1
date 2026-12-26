<#
.SYNOPSIS
    Publishes the engine as WebAssembly and serves its benchmark page to this machine and the LAN.

.DESCRIPTION
    Publishes src/Wasm into .run/wasm/interp (or .run/wasm/aot with -Aot), puts the native timings
    beside it so the page can show both, and serves .run/wasm on port 5180 until Ctrl+C. Open the
    LAN address it prints on a phone on the same network.

    Both builds can sit side by side: publish one, then the other with -NoServe, then serve. The
    page at the root links to whichever are there.

    The native timings come from 'multisudoku engine-bench --json' on this machine, which takes
    about a minute. They are made once and reused; -Native makes them again.

.PARAMETER Aot
    Compile the engine to WebAssembly ahead of time instead of interpreting it. Needs the
    wasm-tools workload, installed from an elevated prompt:
        dotnet workload install wasm-tools

.PARAMETER Native
    Run the native benchmark again even if its results are already there.

.PARAMETER NoServe
    Publish and stop, without starting the server.

.PARAMETER Port
    Port to serve on. Default 5180.

.EXAMPLE
    .\scripts\wasm-bench.ps1

.EXAMPLE
    .\scripts\wasm-bench.ps1 -Aot
#>
[CmdletBinding()]
param(
    [switch]$Aot,
    [switch]$Native,
    [switch]$NoServe,
    [int]$Port = 5180
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')

Assert-Command -Name 'dotnet' -Hint 'Install the .NET SDK.'
Assert-Command -Name 'node' -Hint 'Install Node, which the UI needs anyway.'

$wasmRoot = Join-Path $script:RunDir 'wasm'
$variant = 'interp'
if ($Aot) { $variant = 'aot' }
$target = Join-Path $wasmRoot $variant
$project = Join-Path $script:RepoRoot 'src\Wasm\SudokuLib.Wasm.csproj'
$benchData = Join-Path $script:RepoRoot 'src\Wasm\wwwroot\bench-data.json'
$nativeResults = Join-Path $wasmRoot 'native.json'

New-Item -ItemType Directory -Force $wasmRoot | Out-Null

# --- the native baseline, on the same file the page reads --------------------------------------

if ($Native -or -not (Test-Path $nativeResults)) {
    Write-Step 'Timing the engine natively (about a minute)'
    $cli = Join-Path $script:RepoRoot 'src\Cli\SudokuLib.Cli.csproj'
    & dotnet build $cli -c Release -v q -nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'The CLI did not build.' }

    $exe = Join-Path $script:RepoRoot 'src\Cli\bin\Release\net11.0\multisudoku.exe'
    & $exe engine-bench --data $benchData --json $nativeResults | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'The native benchmark failed.' }
}

# --- the WebAssembly build -----------------------------------------------------------------------

Write-Step "Publishing the $variant build"
# into a folder of its own rather than bin\, so that what is copied is this publish and nothing older
$publishDir = Join-Path $script:RunDir 'wasm-publish'
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
$publishArgs = @('publish', $project, '-c', 'Release', '-v', 'q', '-nologo', '-o', $publishDir)
if ($Aot) {
    # AOT recompiles the runtime as well as the engine, so it takes minutes rather than seconds
    Write-Info 'Ahead-of-time compilation takes several minutes.'
    $publishArgs += '-p:RunAOTCompilation=true'
}
& dotnet @publishArgs | Out-Host
if ($LASTEXITCODE -ne 0) {
    if ($Aot) { Write-Info 'If it says a workload is missing: dotnet workload install wasm-tools (elevated).' }
    throw 'The WebAssembly build did not publish.'
}

$published = Join-Path $publishDir 'wwwroot'
if (Test-Path $target) { Remove-Item -Recurse -Force $target }
Copy-Item -Recurse $published $target
Copy-Item $nativeResults (Join-Path $target 'native.json')
Write-Info "Published to $target"

# a root page that links to whichever builds have been published
$links = @('interp', 'aot') |
    Where-Object { Test-Path (Join-Path $wasmRoot $_) } |
    ForEach-Object { "<li><a href=""$_/"">$_</a></li>" }
$index = @"
<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Engine builds</title>
<style>body{font:16px system-ui,sans-serif;padding:16px}</style>
<h1>Engine builds</h1><ul>$($links -join '')</ul>
"@
Set-Content -Path (Join-Path $wasmRoot 'index.html') -Value $index -Encoding UTF8

if ($NoServe) { return }

# --- serve ---------------------------------------------------------------------------------------

# Every build lands in the same folder, so a server left running from an earlier publish is
# already serving this one: say so rather than failing to start a second.
if (Test-PortAccepting -Port $Port) {
    Write-Step "Something is already listening on port $Port"
    Write-Info "If it is an earlier wasm-bench, it serves this build already: http://localhost:$Port/$variant/"
    Write-Info 'Otherwise stop it, or choose another port with -Port.'
    return
}

Write-Step "Serving on port $Port"
Write-Info 'Windows may ask whether node may accept connections on private networks; allow it for a phone to reach this.'
& node (Join-Path $PSScriptRoot 'wasm-serve.mjs') $wasmRoot $Port
