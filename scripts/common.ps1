<#
.SYNOPSIS
    Shared helpers for run_builder.ps1, run_player.ps1 and stop.ps1.

.DESCRIPTION
    Dot-sourced by the launcher scripts at the repository root. Written for Windows PowerShell 5.1,
    so no ternary, null-coalescing or null-conditional operators.
#>

Set-StrictMode -Version Latest

# --- configuration ---------------------------------------------------------------------------

$script:RepoRoot = Split-Path -Parent $PSScriptRoot
$script:UiRoot = Join-Path $script:RepoRoot 'ui'
$script:RunDir = Join-Path $script:RepoRoot '.run'
$script:ApiPidFile = Join-Path $script:RunDir 'api.pid'

$script:ApiPort = 5199
$script:ApiUrl = "http://localhost:$script:ApiPort"
$script:ApiHealthUrl = "$script:ApiUrl/api/health"
$script:ApiProject = Join-Path $script:RepoRoot 'src\Api.Host'
$script:ApiConfiguration = 'Debug'
$script:ApiAssembly = 'SudokuLib.Api.Host.dll'

# How long a host asked to stop gets before it is killed. The host's own shutdown allows its
# background work thirty seconds to notice the cancellation, so this is a little more than that.
$script:ApiStopTimeoutSeconds = 35

# The published deployment, which is what the plain launchers point at. It has the whole store on it
# - the 3.1M players-forum corpus included - where a local database has whatever was imported into
# it, so this is how you work on UI code against real data.
#
# These are hostnames rather than AndromedaPI:8081 because the Pi's port is bound to loopback now:
# cloudflared dials it there and the tunnel is the only way in. Nothing on the LAN can reach it, and
# that is the point rather than an inconvenience to route around.
$script:PlayerUrl = 'https://sudoku.pascalsimon.cc'
$script:BuilderUrl = 'https://sudoku-builder.pascalsimon.cc'

# The builder's hostname is behind a Cloudflare Access application, so a dev server proxying to it
# has to prove who it is on every call. A browser does that with the cookie Access gave it; a proxy
# has no cookie, and gets a redirect to a login page instead of an API. An Access service token is
# the answer - two headers, no browser - and these are where the script looks for one.
#
# Not set is the normal state. run_builder.ps1 says what to do about it rather than failing oddly.
$script:AccessClientId = $env:MULTISUDOKU_ACCESS_CLIENT_ID
$script:AccessClientSecret = $env:MULTISUDOKU_ACCESS_CLIENT_SECRET

# The two UIs. The ports must match server.port in each app's vite.config.ts, which sets
# strictPort so a clash fails loudly rather than silently moving.
$script:UiApps = @{
    'builder' = @{ Package = 'ui-builder'; Port = 5173; Title = 'MultiSudoku Builder' }
    'player'  = @{ Package = 'ui-app';     Port = 5174; Title = 'MultiSudoku Player' }
}

# --- small utilities -------------------------------------------------------------------------

function Write-Step {
    param([string]$Message)
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Write-Info {
    param([string]$Message)
    Write-Host "    $Message" -ForegroundColor DarkGray
}

function Write-Problem {
    param([string]$Message)
    Write-Host "!!  $Message" -ForegroundColor Red
}

<#
.SYNOPSIS
    The process id listening on a TCP port, or $null when nothing is.
#>
function Get-ListenerPid {
    param([Parameter(Mandatory)][int]$Port)

    try {
        $connections = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction Stop
    }
    catch {
        return $null
    }

    foreach ($connection in $connections) {
        if ($connection.OwningProcess) {
            return [int]$connection.OwningProcess
        }
    }
    return $null
}

<#
.SYNOPSIS
    Whether anything is listening on a port.
#>
function Test-PortInUse {
    param([Parameter(Mandatory)][int]$Port)
    return $null -ne (Get-ListenerPid -Port $Port)
}

<#
.SYNOPSIS
    Kills a process and everything it spawned, children first.

.DESCRIPTION
    Start-Api launches the built assembly directly, so the recorded pid is the host itself. But a
    host started by hand with `dotnet run` is a child of the dotnet process that launched it, and
    killing only that parent leaves the server holding the port — so the whole tree goes either
    way.
#>
function Stop-ProcessTree {
    param([Parameter(Mandatory)][int]$Id)

    $children = @()
    try {
        $children = @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$Id" -ErrorAction Stop)
    }
    catch {
        # WMI unavailable; fall through and kill just this process
    }

    foreach ($child in $children) {
        Stop-ProcessTree -Id ([int]$child.ProcessId)
    }

    try {
        Stop-Process -Id $Id -Force -ErrorAction Stop
    }
    catch {
        # already gone, or not ours to kill
    }
}

<#
.SYNOPSIS
    Whether anything is accepting connections on a port yet. Fails fast when nothing is.

.DESCRIPTION
    A cheap TCP probe, used to decide when it is worth trying an HTTP request at all.

    Invoke-WebRequest is the wrong tool for asking "is it up yet": against a port nothing is
    listening on it does not fail fast, it waits out its whole -TimeoutSec. Polling with it made
    waiting for a host that is ready in well under a second take several, because the first poll
    was already in flight when the host came up and had to time out first.

    Connects to 127.0.0.1 rather than localhost on purpose. localhost resolves to ::1 first on
    Windows, and probing an address the host did not bind is exactly the slow path being avoided.
#>
function Test-PortAccepting {
    param(
        [Parameter(Mandatory)][int]$Port,
        [int]$TimeoutMilliseconds = 200
    )

    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $attempt = $client.BeginConnect('127.0.0.1', $Port, $null, $null)
        if (-not $attempt.AsyncWaitHandle.WaitOne($TimeoutMilliseconds)) {
            return $false
        }
        $client.EndConnect($attempt)
        return $true
    }
    catch {
        return $false
    }
    finally {
        $client.Close()
    }
}

<#
.SYNOPSIS
    Polls a URL until it answers or the timeout expires. Returns $true if it answered.

.DESCRIPTION
    Two stages, because the cheap question and the real one have very different costs. A TCP probe
    says whether anything is listening yet and fails in milliseconds when nothing is; only once
    something is does this pay for an HTTP request, which by then is about to succeed.

    A port can be held a moment before the server will serve anything, so the HTTP check still has
    to be able to fail and be retried.
#>
function Wait-ForHttp {
    param(
        [Parameter(Mandatory)][string]$Url,
        [int]$TimeoutSeconds = 120
    )

    $port = ([uri]$Url).Port
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)

    while ((Get-Date) -lt $deadline) {
        if (Test-PortAccepting -Port $port) {
            try {
                $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 3 -ErrorAction Stop
                if ($response.StatusCode -eq 200) {
                    return $true
                }
            }
            catch {
                # listening, but not serving yet
            }
        }
        Start-Sleep -Milliseconds 100
    }
    return $false
}

<#
.SYNOPSIS
    Fails with a clear message when a required command is not on PATH.
#>
function Assert-Command {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Hint
    )

    if (-not (Get-Command $Name -ErrorAction SilentlyContinue)) {
        Write-Problem "'$Name' was not found on PATH."
        Write-Info $Hint
        throw "$Name is required."
    }
}

# --- the API host ----------------------------------------------------------------------------

<#
.SYNOPSIS
    Whether the API is up and answering.
#>
function Test-ApiRunning {
    # the common answer is "no", and asking over HTTP costs the full -TimeoutSec to find that out
    # - so the cheap question comes first. See Test-PortAccepting.
    if (-not (Test-PortAccepting -Port $script:ApiPort)) {
        return $false
    }

    try {
        $response = Invoke-WebRequest -Uri $script:ApiHealthUrl -UseBasicParsing -TimeoutSec 3 -ErrorAction Stop
        return $response.StatusCode -eq 200
    }
    catch {
        return $false
    }
}

<#
.SYNOPSIS
    Whether an API somewhere else is up and answering.

.DESCRIPTION
    The TCP probe that makes the local check cheap is deliberately not used here: it connects to
    127.0.0.1, which is the wrong machine. One HTTP request with a short timeout is the whole test.
#>
function Test-RemoteApi {
    param(
        [Parameter(Mandatory)][string]$HealthUrl,
        [hashtable]$Headers = @{},
        [int]$TimeoutSeconds = 20
    )

    try {
        $response = Invoke-WebRequest -Uri $HealthUrl -Headers $Headers -UseBasicParsing -TimeoutSec $TimeoutSeconds -ErrorAction Stop
    }
    catch {
        return [pscustomobject]@{ Ok = $false; Reason = $_.Exception.Message }
    }

    if ($response.StatusCode -ne 200) {
        return [pscustomobject]@{ Ok = $false; Reason = "answered $($response.StatusCode)" }
    }

    # The content and not only the status, because a request that ended up somewhere else can still
    # answer 200. Invoke-WebRequest follows redirects, and an Access application answers a call it
    # does not recognise with a redirect to a login page - which is a perfectly healthy page about
    # something else entirely. Asking for the health document itself is what tells the two apart.
    if ($response.Content -notmatch '"status"\s*:\s*"ok"') {
        $shape = "$($response.RawContentLength) bytes that are not a health document"
        if ($response.Content -match 'cloudflareaccess|Sign in') {
            $shape = "the Cloudflare Access sign-in page"
        }
        return [pscustomobject]@{ Ok = $false; Reason = "answered 200 with $shape" }
    }

    return [pscustomobject]@{ Ok = $true; Reason = '' }
}

<#
.SYNOPSIS
    Fails with something actionable when the published backend is not answering.

.DESCRIPTION
    There is nothing this script can do about a backend on another machine, so the useful thing is
    to name why it is usually unreachable. /api/health is public and needs no credential, so a
    failure here is the tunnel or the container rather than anything to do with signing in.
#>
function Assert-PublishedApi {
    param(
        [Parameter(Mandatory)][string]$ApiUrl,
        [hashtable]$Headers = @{}
    )

    $probe = Test-RemoteApi -HealthUrl "$ApiUrl/api/health" -Headers $Headers

    if ($probe.Ok) {
        return
    }

    # The reason rather than only the verdict. Swallowing it cost an afternoon once: the check said
    # "not reachable" while curl against the same url with the same headers answered 200, and the
    # difference was not visible from anything this printed.
    Write-Problem "$ApiUrl did not answer with a health document: $($probe.Reason)"
    Write-Info 'See what it is doing: ./pi.sh status'
    Write-Info 'And the tunnel:       ./pi.sh logs'
    Write-Info 'Deploy it:            ./pi.sh deploy'

    if ($Headers.Count -gt 0) {
        Write-Info ''
        Write-Info 'This one went through Cloudflare Access with a service token. If the reason above is'
        Write-Info 'the sign-in page, the token is not getting through: check it is on the application'
        Write-Info 'policy with action Service Auth, and that its Client ID is in'
        Write-Info 'Auth:Access:ServiceTokens on the Pi (./pi.sh env) and has been deployed since.'
    }

    Write-Info 'Or work against a local backend instead: .\run_builder_local.ps1'
    throw "The backend at $ApiUrl is not reachable."
}

<#
.SYNOPSIS
    Fails with something actionable when the builder has no way past Cloudflare Access.

.DESCRIPTION
    The builder's API is admin surface on a hostname an Access application sits in front of. A dev
    server proxying to it is not a browser and has no Access cookie, so without a service token
    every call comes back as a redirect to a login page - which surfaces in the UI as everything
    being mysteriously empty rather than as an error worth reading.
#>
function Assert-AccessToken {
    if ($script:AccessClientId -and $script:AccessClientSecret) {
        return
    }

    Write-Problem 'No Cloudflare Access service token, so the builder cannot reach its API from here.'
    Write-Info 'This needs three things, once:'
    Write-Info '  1. Zero Trust > Access > Service Auth: create a service token.'
    Write-Info '  2. Add it to the MultiSudoku Builder application policy (Action: Service Auth).'
    Write-Info '  3. Put its Client ID in Auth:Access:ServiceTokens on the Pi and redeploy.'
    Write-Info 'Then set these in the shell you launch from:'
    Write-Info '  $env:MULTISUDOKU_ACCESS_CLIENT_ID = "...access"'
    Write-Info '  $env:MULTISUDOKU_ACCESS_CLIENT_SECRET = "..."'
    Write-Info ''
    Write-Info 'To just use the builder rather than change it, open it in a browser instead:'
    Write-Info "  $script:BuilderUrl"
    Write-Info 'To change it against a local store: .\run_builder_local.ps1'
    throw 'No Access service token.'
}

<#
.SYNOPSIS
    Starts the API host in the background unless it is already running.

.DESCRIPTION
    Health is checked before anything is launched, so running both UI scripts at once, or running
    one while the host is already up in another terminal, starts a single backend rather than
    fighting over the port.

    The solution is built first and the built assembly launched directly, rather than handing both
    jobs to `dotnet run` — see Build-Api for why.

    The host runs hidden with its output redirected to .run/api.*.log. Its process id is recorded
    in .run/api.pid so stop.ps1 can find it even after this shell is gone. Because the assembly is
    launched directly, that pid is the host rather than a wrapper around it.
#>
function Start-Api {
    param([int]$TimeoutSeconds = 120)

    if (Test-ApiRunning) {
        Write-Step "API already running at $script:ApiUrl"
        return
    }

    if (Test-PortInUse -Port $script:ApiPort) {
        # something owns the port but does not answer /api/health - starting a second host would
        # just fail, and killing an unknown process is not this script's call
        throw "Port $script:ApiPort is in use but is not answering $script:ApiHealthUrl. Run stop.ps1, or free the port by hand."
    }

    Assert-Command -Name 'dotnet' -Hint 'Install the .NET 10 SDK from https://dotnet.microsoft.com/download'

    # a first build takes a while; doing it here means the wait is visible and attributed
    $assembly = Build-Api

    Write-Step "Starting the API host on $script:ApiUrl"

    if (-not (Test-Path $script:RunDir)) {
        New-Item -ItemType Directory -Path $script:RunDir | Out-Null
    }

    $outLog = Join-Path $script:RunDir 'api.out.log'
    $errLog = Join-Path $script:RunDir 'api.err.log'

    # The API refuses strangers now, and a UI on this machine is a stranger to it: there is no
    # Cloudflare Access in front of a local host, so without these the builder cannot reach an admin
    # endpoint and the player UI cannot be anybody. Both switches are development-only by
    # construction - the host refuses to start with either of them set outside the Development
    # environment - so passing them here is safe in the only way that matters: it cannot leak into
    # the deployment, which is built from the same source and started by docker compose.
    #
    # On the command line rather than in the environment, so that they are visible in the process
    # list and do not outlive the process in the shell that started it.
    $authArguments = @(
        '--environment', 'Development',
        '--Auth:AdminBypass=true',
        '--Auth:PlayerBypass=true'
    )

    if ($null -eq $assembly) {
        # --no-build because Build-Api has already done it, and -- so that everything after it is
        # the application's rather than `dotnet run`'s
        $arguments = @('run', '--project', $script:ApiProject, '--no-build', '--', '--urls', $script:ApiUrl) + $authArguments
    }
    else {
        $arguments = @($assembly, '--urls', $script:ApiUrl) + $authArguments
    }

    $process = Start-Process -FilePath 'dotnet' `
        -ArgumentList $arguments `
        -WorkingDirectory $script:RepoRoot `
        -WindowStyle Hidden `
        -RedirectStandardOutput $outLog `
        -RedirectStandardError $errLog `
        -PassThru

    Set-Content -Path $script:ApiPidFile -Value $process.Id -Encoding ascii

    if (-not (Wait-ForHttp -Url $script:ApiHealthUrl -TimeoutSeconds $TimeoutSeconds)) {
        Write-Problem "The API host did not come up within $TimeoutSeconds seconds."
        Write-Info "Check $errLog and $outLog"
        throw 'API host failed to start.'
    }

    Write-Info "API ready (pid $($process.Id)), logs in $script:RunDir"
}

<#
.SYNOPSIS
    Builds the API host. Returns the path to the built assembly, or $null if it cannot be found.

.DESCRIPTION
    Building here rather than letting `dotnet run` do it buys two things.

    It is faster: `dotnet run` re-checks the build on every launch and then adds its own process to
    the chain, which together cost about 1.3 seconds more than building once and starting the
    assembly. And it is honest about where the time goes — a build that is going to take a few
    seconds says so, instead of looking like a hung launcher.

    The assembly is found by looking where the SDK puts it rather than by asking MSBuild, because
    `dotnet msbuild -getProperty:TargetPath` is another process launch and would cost more than
    starting the assembly saves. If it is not where it is expected — a changed target framework,
    say — the caller falls back to `dotnet run`, which is slower but always right.
#>
function Build-Api {
    Write-Step 'Building the API host'

    $clock = [System.Diagnostics.Stopwatch]::StartNew()

    # Out-Host, not the pipeline: whatever the build prints belongs on the console, and anything
    # left in the output stream would come back as part of this function's return value
    & dotnet build $script:ApiProject --configuration $script:ApiConfiguration --nologo --verbosity quiet | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "The API host did not build. Run 'dotnet build $script:ApiProject' to see why."
    }

    Write-Info ('Built in {0:N1}s' -f $clock.Elapsed.TotalSeconds)

    $pattern = Join-Path $script:ApiProject "bin\$script:ApiConfiguration\*\$script:ApiAssembly"
    $built = @(Get-ChildItem -Path $pattern -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending)

    if ($built.Count -eq 0) {
        Write-Info 'Built assembly is not where it was expected; falling back to dotnet run.'
        return $null
    }

    return $built[0].FullName
}

<#
.SYNOPSIS
    Stops the API host. Returns $true if something was stopped.

.DESCRIPTION
    Looks in two places, because the host may have been started by these scripts or by hand with
    `dotnet run`: the recorded pid, and whatever currently holds the port.

    Each is asked to stop before anything is killed — see Stop-ApiProcess for why that matters to
    the store.
#>
function Stop-Api {
    $stoppedAnything = $false

    if (Test-Path $script:ApiPidFile) {
        $recorded = (Get-Content $script:ApiPidFile -ErrorAction SilentlyContinue | Select-Object -First 1)
        if ($recorded -match '^\d+$') {
            $recordedId = [int]$recorded
            if (Get-Process -Id $recordedId -ErrorAction SilentlyContinue) {
                Write-Info "Stopping recorded API process $recordedId"
                Stop-ApiProcess -Id $recordedId
                $stoppedAnything = $true
            }
        }
        Remove-Item $script:ApiPidFile -ErrorAction SilentlyContinue
    }

    # whatever holds the port now, whether or not this script started it
    $listener = Get-ListenerPid -Port $script:ApiPort
    if ($null -ne $listener) {
        Write-Info "Stopping process $listener listening on port $script:ApiPort"
        Stop-ApiProcess -Id $listener
        $stoppedAnything = $true
    }

    return $stoppedAnything
}

<#
.SYNOPSIS
    Stops one API host process: asks it to shut down, and kills it only if it will not.

.DESCRIPTION
    Killing the host used to be the whole of it, and that cost the store more than it looks. SQLite
    keeps its latest writes in a write-ahead log beside the database and folds them into the file
    when the last connection closes — which a killed process never does. The writes are not lost:
    the next open reads the log back, so everything on this machine goes on seeing them. What does
    not see them is anything that copies the database file on its own, and `./pi.sh push-db` is
    exactly that.

    So the host gets a Ctrl+C first, through scripts\send-ctrl-c.ps1, and shuts down the way it
    would in a terminal: the web server stops, background work is cancelled, the connections are
    closed and the log goes into the file. Killing is what happens only when it has no console to
    signal or has not gone within $script:ApiStopTimeoutSeconds seconds, and then it says so.
#>
function Stop-ApiProcess {
    param([Parameter(Mandatory)][int]$Id)

    $process = Get-Process -Id $Id -ErrorAction SilentlyContinue
    if ($null -eq $process) {
        return
    }

    $helper = Join-Path $PSScriptRoot 'send-ctrl-c.ps1'

    # In a process of its own, hidden: the helper has to leave its console to join the host's, and
    # the console this function runs in is somebody's terminal.
    $signal = Start-Process -FilePath 'powershell.exe' `
        -ArgumentList @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', "`"$helper`"", '-Id', $Id) `
        -WindowStyle Hidden `
        -Wait `
        -PassThru

    if ($signal.ExitCode -eq 0) {
        if ($process.WaitForExit($script:ApiStopTimeoutSeconds * 1000)) {
            Write-Info 'Shut down cleanly; the store is whole in its file.'
            return
        }

        Write-Problem "It did not stop within $script:ApiStopTimeoutSeconds seconds of being asked. Killing it."
    }
    else {
        Write-Problem "It could not be asked to stop (it has no console to signal). Killing it."
    }

    Write-Info 'Its latest writes stay in the -wal beside the store. Everything here reads them, and'
    Write-Info "./pi.sh push-db folds them into the file before sending it."

    Stop-ProcessTree -Id $Id
}

# --- the web UIs -----------------------------------------------------------------------------

<#
.SYNOPSIS
    Installs the pnpm workspace's dependencies if they are not there yet.
#>
function Install-UiDependencies {
    Assert-Command -Name 'pnpm' -Hint 'Install it with: npm install -g pnpm@10'

    if (Test-Path (Join-Path $script:UiRoot 'node_modules')) {
        return
    }

    Write-Step 'Installing frontend dependencies (first run only)'
    Push-Location $script:UiRoot
    try {
        pnpm install
        if ($LASTEXITCODE -ne 0) {
            throw "pnpm install failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }
}

# --- the solver the player runs in the browser -------------------------------------------------

$script:EngineProject = Join-Path $script:RepoRoot 'src\Wasm\SudokuLib.Wasm.csproj'
$script:EngineTarget = Join-Path $script:UiRoot 'apps\ui-app\public\engine'
$script:EngineStamp = Join-Path $script:EngineTarget 'source.txt'

<#
.SYNOPSIS
    A fingerprint of everything the browser's engine is compiled from.

.DESCRIPTION
    The engine is src/Core, src/Engine and the src/Wasm shell, plus the settings every project
    shares. Hashed from the files rather than asked of git, so an uncommitted change counts: a dev
    server should run what is on disk.
#>
function Get-EngineSourceHash {
    $roots = @('src\Core', 'src\Engine', 'src\Wasm') | ForEach-Object { Join-Path $script:RepoRoot $_ }

    $files = @(Get-ChildItem -Path $roots -Recurse -File -Include '*.cs', '*.csproj' |
        Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
        Sort-Object FullName)
    $files += Get-Item (Join-Path $script:RepoRoot 'Directory.Build.props')

    $lines = $files | ForEach-Object {
        $relative = $_.FullName.Substring($script:RepoRoot.Length)
        "$relative $((Get-FileHash -Algorithm SHA256 $_.FullName).Hash)"
    }

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes(($lines -join "`n")))
    }
    finally {
        $sha.Dispose()
    }

    return ([System.BitConverter]::ToString($bytes) -replace '-', '').Substring(0, 16).ToLowerInvariant()
}

<#
.SYNOPSIS
    Puts the solver, compiled to WebAssembly, where the player app serves it from.

.DESCRIPTION
    Publishes src/Wasm and copies its _framework into ui/apps/ui-app/public/engine, which Vite serves
    as it is in development and copies into the build. Git-ignored: it is build output, megabytes of
    it, and made again from the sources.

    Skipped when what is there was built from the sources on disk now - source.txt beside it records
    the fingerprint and the kind of build. An ahead-of-time build satisfies a request for either kind;
    an interpreted one only a request for an interpreted one.

    -Aot is what a deploy ships: 1.3-4.8x native on a phone rather than 4-20x, at the cost of minutes
    of compiling and the wasm-tools workload (dotnet workload install wasm-tools, elevated). Without
    it the build takes seconds, which is what a dev server wants. Either way the app works without
    one at all - it asks the server - so a failure here is reported, not fatal, unless -Aot.
#>
function Publish-Engine {
    param(
        [switch]$Aot,
        [switch]$Force
    )

    $hash = Get-EngineSourceHash
    $kind = 'interpreted'
    if ($Aot) { $kind = 'aot' }

    if (-not $Force -and (Test-Path $script:EngineStamp)) {
        $stamp = (Get-Content $script:EngineStamp -Raw).Trim().Split(' ')
        $sameSource = $stamp.Count -eq 2 -and $stamp[1] -eq $hash
        $goodEnough = $stamp[0] -eq 'aot' -or $stamp[0] -eq $kind

        if ($sameSource -and $goodEnough) {
            Write-Info "The browser's solver is up to date ($($stamp[0]) build of $hash)."
            return
        }
    }

    Write-Step "Building the browser's solver ($kind)"
    if ($Aot) { Write-Info 'Ahead-of-time compilation takes several minutes.' }

    $publishDir = Join-Path $script:RunDir 'engine-publish'
    if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }

    $publishArgs = @('publish', $script:EngineProject, '-c', 'Release', '-v', 'q', '-nologo', '-o', $publishDir)
    if ($Aot) { $publishArgs += '-p:RunAOTCompilation=true' }

    & dotnet @publishArgs | Out-Host
    if ($LASTEXITCODE -ne 0) {
        if ($Aot) { Write-Info 'If it says a workload is missing: dotnet workload install wasm-tools (elevated).' }
        throw "The browser's solver did not build."
    }

    if (Test-Path $script:EngineTarget) { Remove-Item -Recurse -Force $script:EngineTarget }
    New-Item -ItemType Directory -Force $script:EngineTarget | Out-Null
    Copy-Item -Recurse (Join-Path $publishDir 'wwwroot\_framework') (Join-Path $script:EngineTarget '_framework')
    Set-Content -Path $script:EngineStamp -Value "$kind $hash" -Encoding ASCII

    Write-Info "Published to $script:EngineTarget"
}

<#
.SYNOPSIS
    Opens a URL in the default browser once it starts answering, without blocking the caller.
#>
function Start-BrowserWhenReady {
    param(
        [Parameter(Mandatory)][string]$Url,
        [int]$TimeoutSeconds = 60
    )

    Start-Job -ArgumentList $Url, $TimeoutSeconds -ScriptBlock {
        param($Url, $TimeoutSeconds)

        $deadline = (Get-Date).AddSeconds($TimeoutSeconds)

        # The HTTPS dev server's certificate is self-signed, and Windows PowerShell's web client will
        # not talk to it whatever it is told about validation. Vite only listens once it is ready,
        # so for that one a connection being accepted is the answer.
        if ($Url.StartsWith('https:')) {
            $uri = [Uri]$Url
            while ((Get-Date) -lt $deadline) {
                $client = New-Object System.Net.Sockets.TcpClient
                try {
                    if ($client.ConnectAsync($uri.Host, $uri.Port).Wait(500) -and $client.Connected) {
                        Start-Process $Url
                        return
                    }
                }
                catch {
                    # not listening yet
                }
                finally {
                    $client.Dispose()
                }
                Start-Sleep -Milliseconds 500
            }
            return
        }

        while ((Get-Date) -lt $deadline) {
            try {
                $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 2 -ErrorAction Stop
                if ($response.StatusCode -eq 200) {
                    Start-Process $Url
                    return
                }
            }
            catch {
                Start-Sleep -Milliseconds 500
            }
        }
    } | Out-Null
}

<#
.SYNOPSIS
    Runs one UI's Vite dev server in the foreground.

.DESCRIPTION
    Foreground on purpose: the dev server owns the console, prints its own reload output, and stops
    with Ctrl+C the way anyone would expect. The backend is the thing that runs detached.
#>
function Start-Ui {
    param(
        [Parameter(Mandatory)][ValidateSet('builder', 'player')][string]$App,
        [string]$ApiTarget = $script:ApiUrl,
        [switch]$NoBrowser,
        [switch]$Https
    )

    $config = $script:UiApps[$App]
    $scheme = if ($Https) { 'https' } else { 'http' }
    $url = "${scheme}://localhost:$($config.Port)"

    if (Test-PortInUse -Port $config.Port) {
        # vite is configured with strictPort, so a second instance would only fail. Whichever
        # backend that one was started against is the one it is still proxying to — the target is
        # read when the dev server boots — so say so rather than imply this call changed it.
        Write-Step "$($config.Title) is already running at $url"
        Write-Info "It keeps the API it was started with, which may not be $ApiTarget. Stop it first to change that."
        if (-not $NoBrowser) {
            Start-Process $url
        }
        return
    }

    Install-UiDependencies

    # The player solves in the browser once its engine has loaded, and asks the API until then, so
    # a failed build is a slower app rather than a broken one and is not allowed to stop the launch.
    if ($App -eq 'player') {
        try {
            Publish-Engine
        }
        catch {
            Write-Problem "$_ The player will ask the API for every solve."
        }
    }

    if (-not $NoBrowser) {
        Start-BrowserWhenReady -Url $url
    }

    Write-Step "Starting $($config.Title) at $url"
    Write-Info "API: $ApiTarget"
    if ($Https) {
        # A phone needs the camera, and a page only gets one in a secure context - which a LAN
        # address over plain HTTP is not. So this serves HTTPS on every interface with a
        # self-signed certificate; Vite prints the network addresses once it is up.
        Write-Info 'HTTPS on every interface, for a phone on this network. Open the Network address Vite prints,'
        Write-Info 'accept the certificate warning once, and go to #scan-lab. If the phone cannot connect, the'
        Write-Info 'Windows firewall is the usual reason: allow Node.js on private networks.'
    }
    Write-Info 'Press Ctrl+C to stop it.'

    # The dev server proxies /api to whatever this names, so the page stays on one origin and the
    # same UI serves a local backend or the published one. Read by both vite.config.ts files.
    $env:MULTISUDOKU_API_TARGET = $ApiTarget
    if ($Https) { $env:MULTISUDOKU_HTTPS = '1' } else { Remove-Item Env:\MULTISUDOKU_HTTPS -ErrorAction SilentlyContinue }

    # Passed through rather than set here: they are already in this process's environment when the
    # caller exported them, and the builder's vite config puts them on every proxied request. Absent
    # is normal - only a dev server aimed at the Access-protected hostname needs them.
    if ($script:AccessClientId) { $env:MULTISUDOKU_ACCESS_CLIENT_ID = $script:AccessClientId }
    if ($script:AccessClientSecret) { $env:MULTISUDOKU_ACCESS_CLIENT_SECRET = $script:AccessClientSecret }

    Push-Location $script:UiRoot
    try {
        pnpm --filter $config.Package dev
    }
    finally {
        Pop-Location
        Remove-Item Env:\MULTISUDOKU_API_TARGET -ErrorAction SilentlyContinue
        Remove-Item Env:\MULTISUDOKU_HTTPS -ErrorAction SilentlyContinue
    }
}
