#requires -Version 7.2
param(
    [ValidateSet('Sync','Reader','Discovery','Core','Snapshot','UI','Slots','Icons','EmptyTarget','Pages','SwapEngine','PairGuard','Occupied','Engine','Route','Install','Universal','Gallery','Manual','Guide','Chapter')][string]$Test,
    [string]$Output
)
$ErrorActionPreference = 'Stop'
$day = [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow, 'China Standard Time').ToString('yyyy-MM-dd')
$work = Join-Path ([IO.Path]::GetTempPath()) "RenPyGameLibrary\v2.5.0\$day"
if ($Test) {
    # The dedicated desktop launcher already provides a unique temporary folder.
    if ($env:RENPY_QA_DESKTOP -match '^LibraryQA[a-f0-9]{32}$') { $work = [IO.Path]::GetTempPath() }
    $work = Join-Path $work "$($Test.ToLowerInvariant())-tests"
}
New-Item -Path $work -ItemType Directory -Force | Out-Null
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
try {
    $env:TEMP = $env:TMP = $work
    $fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
    $refs = foreach ($file in ('mscorlib','System','System.Core','System.Data','System.Xml','System.Xml.Linq',
        'System.IO.Compression','System.IO.Compression.FileSystem','System.Web.Extensions','System.Web',
        'System.Xaml','System.Windows.Forms','System.Drawing','System.Runtime.Serialization','System.Configuration',
        'WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework')) {
        [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile("$fx\$file.dll")
    }
    $kind = [Microsoft.CodeAnalysis.OutputKind]::WindowsApplication
    $sources = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs').FullName
    $entry = 'SaveManager.Program'
    $parts = @{ Reader = 'SaveReader'; Sync = 'SyncEngine'; SwapEngine = 'SyncEngine'; Discovery = 'Discovery' }
    $start = ''
    if ($Test) {
        $kind = [Microsoft.CodeAnalysis.OutputKind]::ConsoleApplication
        if ($parts.ContainsKey($Test)) { $sources = @("$PSScriptRoot\$($parts[$Test]).cs") }
        $sources = @($sources) + "$PSScriptRoot\Tests\TestDesktop.cs" + "$PSScriptRoot\Tests\$($Test)Tests.cs"
        if ($Test -in @("Core","Snapshot","UI","Slots","Pages","EmptyTarget","PairGuard","Occupied")) { $sources += "$PSScriptRoot\Tests\Fixtures.cs" }
        if ($Test -in @("UI","Engine")) { $sources += "$PSScriptRoot\Tests\DragTests.cs" }
        if ($Test -eq "UI") { $sources += "$PSScriptRoot\Tests\FilterChecks.cs","$PSScriptRoot\Tests\SettingsChecks.cs","$PSScriptRoot\Tests\ArchiveChecks.cs","$PSScriptRoot\Tests\GalleryRouteTests.cs" }
        if ($Test -eq "Guide") { $sources += "$PSScriptRoot\Tests\GuidePlanTests.cs" }
        $entry = "SaveManager.Verify"
        $bootstrap=if ($parts.ContainsKey([string]$Test)) { "" } else { "PdfResources.Register();" }
        $start = "namespace SaveManager { static class Verify { [System.STAThread] static void Main(string[] a){ TestDesktop.Check(); $bootstrap $($Test)Tests.Run(a[0]); System.Console.WriteLine(""PASS $Test""); } } }"
        if (!$Output) { $Output = "$work\Test$Test.exe" }
    }
    if (!$Output) { $Output = "$PSScriptRoot\RenPySaveManager.exe" }
    $trees = foreach ($path in $sources) {
        [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($path), $null, $path)
    }
    $guideResources=$null
    $generated = '[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
        [assembly:System.Reflection.AssemblyVersion("2.5.0.0")]
        [assembly:System.Reflection.AssemblyFileVersion("2.5.0.0")]
        [assembly:System.Reflection.AssemblyProduct("Ren\u2019Py 游戏库")]
        [assembly:System.Reflection.AssemblyTitle("Ren\u2019Py 游戏库")]' + $start
    if (!$parts.ContainsKey([string]$Test)) {
        . "$PSScriptRoot\GuideBuild.ps1"
        $generated += ' namespace SaveManager { internal static class Layout {'
        foreach ($xaml in Get-ChildItem -LiteralPath $PSScriptRoot -File | Where-Object Extension -in '.xaml','.rpy') {
            $generated += 'public const string ' + $xaml.BaseName + ' = @"' + [IO.File]::ReadAllText($xaml.FullName).Replace('"','""') + '";'
        }
        $generated += '} }'
    }
    $trees = @($trees) + [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($generated)
    $options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new($kind).WithMainTypeName($entry).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release)
    $comp = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('RenPySaveManager', [Microsoft.CodeAnalysis.SyntaxTree[]]$trees, [Microsoft.CodeAnalysis.MetadataReference[]]$refs, $options)
    $stream = [IO.MemoryStream]::new()
    $ico = $manifest = $null
    if (Test-Path -LiteralPath "$PSScriptRoot\app.ico") { $ico = [IO.MemoryStream]::new([IO.File]::ReadAllBytes("$PSScriptRoot\app.ico")) }
    if (Test-Path -LiteralPath "$PSScriptRoot\app.manifest") { $manifest = [IO.MemoryStream]::new([IO.File]::ReadAllBytes("$PSScriptRoot\app.manifest")) }
    $native = $comp.CreateDefaultWin32Resources($true, $false, $manifest, $ico)
    $result = $comp.Emit($stream,$null,$null,$native,$guideResources,$null,[Threading.CancellationToken]::None)
    foreach ($d in $result.Diagnostics) { if ($d.Severity -in @('Error','Warning')) { Write-Host $d.ToString() } }
    if (!$result.Success) { throw '编译失败' }
    $dest = [IO.Path]::GetFullPath($Output)
    $staging = $dest + '.' + [Guid]::NewGuid().ToString("N") + '.tmp'
    [IO.File]::WriteAllBytes($staging,$stream.ToArray())
    [IO.File]::Move($staging,$dest,$true)
    Write-Host "已生成 $Output"
    if ($Test) {
        $run = Join-Path $work ([Guid]::NewGuid().ToString('N'))
        New-Item -Path $run -ItemType Directory | Out-Null
        Write-Host "测试目录 $run"
        if ($Test -eq 'Engine') {
            & "$PSScriptRoot\Tests\Probe\New-EngineProbe.ps1" -Destination "$run\游戏 测试" | Out-Null
        }
        & $Output $run
        if ($LASTEXITCODE) { throw "测试失败 $LASTEXITCODE" }
    }
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
}





