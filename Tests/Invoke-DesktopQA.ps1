#requires -Version 7.2
# QA only. Isolate UI and audio, without switching desktops or sending input.
# This does not sandbox filesystem access. Use only trusted local games.
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z]+$')][string]$Test,
    [ValidateRange(10,3600)][int]$Seconds=800,
    [switch]$Worker
)
$ErrorActionPreference='Stop'
if (![Environment]::Is64BitProcess -or !$IsWindows) { throw 'Use PowerShell 7 x64 on Windows.' }
if ($Worker) {
    if ($env:RENPY_QA_DESKTOP -notmatch '^LibraryQA[a-f0-9]{32}$') { throw 'Missing isolated desktop' }
    $log=Join-Path $env:TEMP "$Test.log"
    try {
        & {
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class QAAssert {
 [DllImport("user32")] static extern IntPtr GetThreadDesktop(uint id);
 [DllImport("kernel32")] static extern uint GetCurrentThreadId();
 [DllImport("kernel32")] static extern uint SetErrorMode(uint flags);
 [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr d,int n,StringBuilder v,int size,out int need);
 public static string Name(){
  SetErrorMode(0x8003);
  int len;var b=new StringBuilder(256);
  if(!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,b,512,out len))throw new Exception("Desktop");
  return b.ToString();
 }
}
"@
$desktop=[QAAssert]::Name()
"Desktop $desktop"
if(!$env:RENPY_QA_DESKTOP -or $desktop -ne $env:RENPY_QA_DESKTOP){throw 'Desktop mismatch'}
            & "$PSScriptRoot\..\build.ps1" -Test $Test -Output "$env:TEMP\Test$Test.exe"
        } *>&1 | Out-File -LiteralPath $log -Width 300 -Encoding utf8
    } catch { "$_ $($_.ScriptStackTrace)" | Add-Content -LiteralPath $log; exit 1 }
    exit 0
}
$day=[TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow,'China Standard Time').ToString('yyyy-MM-dd')
$name='LibraryQA'+[Guid]::NewGuid().ToString('N')
$root=Join-Path ([IO.Path]::GetTempPath()) "RGL\$day\$name"
[void][IO.Directory]::CreateDirectory($root)
$prior=@{}
foreach($key in 'TEMP','TMP','RENPY_QA_DESKTOP','SDL_AUDIODRIVER','RENPY_DISABLE_SOUND'){
    $prior[$key]=[Environment]::GetEnvironmentVariable($key)
}
try {
    $env:TEMP=$env:TMP=$root
    $env:RENPY_QA_DESKTOP=$name
    $env:SDL_AUDIODRIVER='dummy'
    $env:RENPY_DISABLE_SOUND='1'
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.ComponentModel;
public class LibraryQaDesktop {
  [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct SI {public int cb;public string reserved,desktop,title;public int x,y,w,h,cx,cy,fill,flags;public short show,res2;public IntPtr reserved2,stdin,stdout,stderr;}
  [StructLayout(LayoutKind.Sequential)] struct PI {public IntPtr proc,thread;public uint id,tid;}
  [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateDesktop(string name,string device,IntPtr mode,uint flags,uint access,IntPtr sa);
  [DllImport("user32")] static extern bool CloseDesktop(IntPtr h);
  [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateProcess(string file,string cmd,IntPtr pa,IntPtr ta,bool inherit,int flags,IntPtr env,string cwd,ref SI s,out PI p);
  [DllImport("kernel32",SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr proc);
  [DllImport("kernel32",SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job,int info,byte[] limit,int size);
  [DllImport("kernel32",SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr sa,string name);
  [DllImport("kernel32")] static extern uint ResumeThread(IntPtr h);
  [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr h,uint ms);
  [DllImport("kernel32")] static extern bool GetExitCodeProcess(IntPtr h,out uint code);
  [DllImport("kernel32")] static extern bool TerminateProcess(IntPtr h,uint code);
  [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
  public static uint Run(string path,string cmd,string name,string cwd,uint sec) {
    IntPtr desktop=CreateDesktop(name,null,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
    if(desktop==IntPtr.Zero)throw new Win32Exception();
    PI p=new PI();IntPtr job=CreateJobObject(IntPtr.Zero,null);
    try{
      byte[] limits=new byte[144];limits[17]=32;
      if(!SetInformationJobObject(job,9,limits,limits.Length))throw new Win32Exception();
      SI s=new SI{cb=Marshal.SizeOf(typeof(SI)),desktop=@"WinSta0\"+name};
      if(!CreateProcess(path,cmd,IntPtr.Zero,IntPtr.Zero,false,0x08004004,IntPtr.Zero,cwd,ref s,out p))throw new Win32Exception();
      if(!AssignProcessToJobObject(job,p.proc)){TerminateProcess(p.proc,1);throw new Win32Exception();}
      if(ResumeThread(p.thread)==0xffffffff)throw new Exception("ResumeThread");
      if(WaitForSingleObject(p.proc,sec*1000)!=0)throw new TimeoutException();
      uint code;if(!GetExitCodeProcess(p.proc,out code))throw new Win32Exception();
      return code;
    }finally{CloseHandle(job);CloseHandle(p.proc);CloseHandle(p.thread);CloseDesktop(desktop);}
  }
}
"@
$path=(Get-Process -Id $PID).Path
    $cmd='"{0}" -NoLogo -NoProfile -NonInteractive -File "{1}" -Worker -Test {2}' -f $path,$PSCommandPath,$Test
    $status=[LibraryQaDesktop]::Run($path,$cmd,$name,$PSScriptRoot,$Seconds)
    Get-Content -LiteralPath "$root\$Test.log" -Tail 10
    if ($status){ throw "Desktop QA failed ($status). See $root\$Test.log" }
} finally {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
}

