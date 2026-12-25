#requires -Version 7.4
param(
    [Parameter(Mandatory=$true)] [string] $Destination,
    [string] $Sdk = $env:RENPY_SDK
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Sdk) -or !(Test-Path -LiteralPath (Join-Path $Sdk 'renpy.py') -PathType Leaf)) {
    throw 'Set RENPY_SDK or use -Sdk to point to the root of a trusted RenPy 8.3.7 SDK.'
}
$root = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $root) { throw "Use a new, empty location for this test. The path already exists: $root" }
$launcher = Get-Content -LiteralPath "$Sdk\renpy.py" -Raw -Encoding UTF8
$prefix = Get-Content -LiteralPath "$PSScriptRoot\isolate.py" -Raw -Encoding UTF8
if (!$launcher.Contains("import warnings")) { throw "Unexpected SDK launcher" }
$game=Join-Path $root 'EngineProbe'
foreach ($name in 'Temp','AppData\Roaming\RenPy','AppData\Local','Profile','EngineProbe\game','EngineProbe\lib') {
    New-Item -Path (Join-Path $root $name) -ItemType Directory -Force | Out-Null
}
Copy-Item -LiteralPath "$Sdk\renpy" -Destination "$game\renpy" -Recurse
Copy-Item -LiteralPath "$Sdk\lib\py3-windows-x86_64" -Destination "$game\lib\py3-windows-x86_64" -Recurse -Exclude nvdrs.dll
Copy-Item -LiteralPath "$Sdk\lib\python3.9" -Destination "$game\lib\python3.9" -Recurse
Copy-Item -LiteralPath "$Sdk\renpy.exe" -Destination "$game\EngineProbe.exe"
Copy-Item -LiteralPath "$Sdk\LICENSE.txt" -Destination "$game\LICENSE.txt"
Copy-Item -LiteralPath "$Sdk\lib\py3-windows-x86_64\renpy.exe" -Destination "$game\lib\py3-windows-x86_64\EngineProbe.exe"
$entry = $launcher.Replace('import warnings', ('import warnings' + [Environment]::NewLine + $prefix))
Set-Content -LiteralPath "$game\EngineProbe.py" -Value $entry -Encoding utf8NoBOM
Copy-Item -LiteralPath "$PSScriptRoot\script.rpy","$PSScriptRoot\options.rpy" -Destination "$game\game"
Copy-Item -LiteralPath "$PSScriptRoot\RunProbe.ps1" -Destination $root
& "$root\RunProbe.ps1" -Phase seed
& "$root\RunProbe.ps1" -Phase initial
& "$root\RunProbe.ps1" -Phase restore
Move-Item -LiteralPath "$root\result-restore.json" -Destination "$root\result-initial-2.json"
& "$root\RunProbe.ps1" -Phase initial -PrepareOnly
