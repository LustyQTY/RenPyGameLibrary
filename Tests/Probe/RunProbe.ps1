param(
    [Parameter(Mandatory=$true)]
    [ValidateSet("seed", "initial", "check", "restore", "deleted", "refill", "swapleft", "swapright", "overwrite", "recovered")]
    [string] $Phase,
    [switch] $PrepareOnly
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$game = Join-Path $root "EngineProbe"
$phaseFile = Join-Path $root "phase.txt"
$report = Join-Path $root ("result-" + $Phase + ".json")
Set-Content -LiteralPath $phaseFile -Value $Phase -Encoding ascii
if ($PrepareOnly) {
    Write-Output "Configured $Phase. Now launch $game\EngineProbe.exe"
    return
}
$changes = @{
    TEMP="$root\Temp"; TMP="$root\Temp"; APPDATA="$root\AppData\Roaming"; LOCALAPPDATA="$root\AppData\Local";
    USERPROFILE="$root\Profile"; HOME="$root\Profile"; RENPY_PATH_TO_SAVES="$root\AppData\Roaming\RenPy";
    RENPY_SKIP_MAIN_MENU='1'; RENPY_DISABLE_SOUND='1'; RENPY_PERFORMANCE_TEST='0'; RENPY_RENDERER='sw';
    SDL_AUDIODRIVER='dummy'; SDL_VIDEODRIVER='windows'; PYTHONNOUSERSITE='1'
}
$started=[DateTime]::UtcNow
$p=Start-Process -FilePath "$game\EngineProbe.exe" -WorkingDirectory $game -Environment $changes -WindowStyle Hidden -PassThru
if (!$p.WaitForExit(20000)) { throw "Test launcher PID $($p.Id) still active. Inspect $game\log.txt" }
if (!(Test-Path -LiteralPath $report) -or (Get-Item -LiteralPath $report).LastWriteTimeUtc -lt $started) {
    throw "No current $Phase report. Exit $($p.ExitCode). Inspect $game\log.txt"
}
$result=Get-Content -LiteralPath $report -Raw -Encoding UTF8 | ConvertFrom-Json
$result | ConvertTo-Json -Depth 6
if (!$result.passed -or $p.ExitCode -ne 0) { throw "Engine test failed, see $report." }

