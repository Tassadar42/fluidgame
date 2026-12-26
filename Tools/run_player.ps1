# Runs the built player for a test without touching the user's screen: the window lives on its own hidden
# Windows desktop, so it never takes the focus and never covers other windows. Screenshots work as usual.
# Usage:
#   .\Tools\run_player.ps1 "-autotest 60 -fast -minetest -showui -shotdir C:\repo\FluidGame\shots\mine" -Timeout 120
#   From Bash use -Command, not -File: -File takes a text that starts with '-' for a parameter name.
#     powershell -NoProfile -ExecutionPolicy Bypass -Command "& Tools/run_player.ps1 '-autotest 60 ...' -Timeout 120"
#   -Show  opens a normal window (it takes the focus): only when somebody has to look at it or play
#   -Exe   another build; the default is Build\FluidSandbox.exe
# Waits for the player to quit and kills it after -Timeout seconds. If this script is stopped, the player dies too.
param([Parameter(Mandatory = $true, Position = 0)][string]$PlayerArgs, [string]$Exe = "", [int]$Timeout = 300, [switch]$Show)

if (!$Exe) { $Exe = Join-Path (Split-Path $PSScriptRoot -Parent) "Build\FluidSandbox.exe" }
if (!(Test-Path $Exe)) { "no player at $Exe : run Tools\build_and_test.ps1 -NoTest first"; exit 1 }
$Exe = (Resolve-Path $Exe).Path

if ($Show) {
    $p = Start-Process -FilePath $Exe -ArgumentList $PlayerArgs -PassThru
    if (!$p.WaitForExit($Timeout * 1000)) { $p.Kill(); "player killed (timeout)"; exit 1 }
    exit 0
}

# Start-Process cannot choose a desktop, CreateProcess can. SW_SHOWNOACTIVATE and a minimized start are not enough:
# Unity activates its window by itself.
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

public static class HiddenDesktop
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo
    {
        public int cb; public string reserved, desktop, title;
        public int x, y, w, h, cw, ch, fill, flags; public short show, cb2;
        public IntPtr reserved2, input, output, error;
    }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo { public IntPtr process, thread; public int pid, tid; }
    [StructLayout(LayoutKind.Sequential)]
    struct JobLimits      // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public long processTime, jobTime; public uint flags; public UIntPtr minSet, maxSet; public uint active;
        public UIntPtr affinity; public uint priority, scheduling;
        public ulong io0, io1, io2, io3, io4, io5; public UIntPtr processMemory, jobMemory, peakProcess, peakJob;
    }
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string app, StringBuilder line, IntPtr pa, IntPtr ta, bool inherit, uint flags,
        IntPtr env, string dir, ref StartupInfo si, out ProcessInfo pi);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateJobObjectW(IntPtr security, string name);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, ref JobLimits info, int size);
    [DllImport("kernel32", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32")] static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32")] static extern bool TerminateProcess(IntPtr process, uint code);

    static void Check(bool ok) { if (!ok) throw new Win32Exception(); }

    static ProcessInfo pi;

    public static int Start(string exe, string args)
    {
        const string Name = "FluidGameTest";      // opened if it exists: copies side by side share it
        Check(CreateDesktopW(Name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000 /* GENERIC_ALL */, IntPtr.Zero) != IntPtr.Zero);
        IntPtr job = CreateJobObjectW(IntPtr.Zero, null);
        Check(job != IntPtr.Zero);
        var limits = new JobLimits { flags = 0x2000 /* KILL_ON_JOB_CLOSE: nobody would notice a forgotten hidden player */ };
        Check(SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(JobLimits))));
        var si = new StartupInfo { cb = Marshal.SizeOf(typeof(StartupInfo)), desktop = "winsta0\\" + Name };
        Check(CreateProcessW(null, new StringBuilder("\"" + exe + "\" " + args), IntPtr.Zero, IntPtr.Zero, false,
            4 /* CREATE_SUSPENDED */, IntPtr.Zero, null, ref si, out pi));
        if (!AssignProcessToJobObject(job, pi.process)) { var e = new Win32Exception(); TerminateProcess(pi.process, 1); throw e; }
        ResumeThread(pi.thread);
        return pi.pid;
    }

    public static bool Wait(int ms) { return WaitForSingleObject(pi.process, (uint)ms) == 0; }
    public static void Kill() { TerminateProcess(pi.process, 1); WaitForSingleObject(pi.process, 5000); }
}
'@
[HiddenDesktop]::Start($Exe, $PlayerArgs) | Out-Null
$end = (Get-Date).AddSeconds($Timeout)
while (![HiddenDesktop]::Wait(200)) {       # short waits: Ctrl+C gets through
    if ((Get-Date) -gt $end) { [HiddenDesktop]::Kill(); "player killed (timeout)"; exit 1 }
}
exit 0
