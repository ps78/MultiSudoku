<#
.SYNOPSIS
    Sends Ctrl+C to the console a process runs in, so that it can shut down the way it would if
    somebody pressed it. Exit code 0 when the signal was sent.

.DESCRIPTION
    Windows has no SIGTERM. What a console application listens for instead is a console control
    event, and the only way to raise one is from inside the console it belongs to. So this detaches
    from its own console, attaches to the target's, stops listening for the event itself, and raises
    it for everything on that console.

    It is a script of its own rather than a function in common.ps1 because the detaching is not
    something the calling shell can do to itself: that shell's console is the terminal somebody is
    typing into. Start-Api runs the host hidden in a console of its own, so the event reaches the
    host and whatever it started, and nothing else.

    Exit codes: 0 sent, 2 could not attach (the process has no console, or is gone), 3 the event
    could not be raised.

.PARAMETER Id
    The process whose console should receive the event.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][int]$Id
)

Add-Type -Namespace SudokuLibScripts -Name ConsoleControl -MemberDefinition @'
[DllImport("kernel32.dll", SetLastError = true)]
public static extern bool FreeConsole();

[DllImport("kernel32.dll", SetLastError = true)]
public static extern bool AttachConsole(uint processId);

[DllImport("kernel32.dll", SetLastError = true)]
public static extern bool SetConsoleCtrlHandler(System.IntPtr handler, bool add);

[DllImport("kernel32.dll", SetLastError = true)]
public static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);
'@

[void][SudokuLibScripts.ConsoleControl]::FreeConsole()

if (-not [SudokuLibScripts.ConsoleControl]::AttachConsole([uint32]$Id)) {
    exit 2
}

# a null handler with add = true means "ignore Ctrl+C": this process is on the console it is about
# to signal, and has to outlive the signal long enough to report that it sent it
[void][SudokuLibScripts.ConsoleControl]::SetConsoleCtrlHandler([System.IntPtr]::Zero, $true)

# CTRL_C_EVENT to process group 0, which is every process attached to this console
if (-not [SudokuLibScripts.ConsoleControl]::GenerateConsoleCtrlEvent(0, 0)) {
    exit 3
}

exit 0
