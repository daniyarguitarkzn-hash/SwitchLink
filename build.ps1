$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$common = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','src\Usb.cs','src\Control.cs')
$fx = Split-Path $compiler
$common += @('/r:System.Web.Extensions.dll',"/r:$fx\System.Runtime.WindowsRuntime.dll","/r:$fx\System.Runtime.dll",
    "/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll",'src\Bridge.cs','src\Session.cs','src\Frame.cs','src\PixelOps.cs','src\LocalOcr.cs')
$common += @('Foundation','Globalization','Graphics','Media','Storage') | ForEach-Object { "/r:$env:WINDIR\System32\WinMetadata\Windows.$_.winmd" }
$common += 'src\FramePrep.cs'
function Build-SwitchLink([string]$target, [string]$output, [string]$source) {
    & $compiler "/target:$target" "/out:$output" @common $source
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $output" }
}
$vision = $common | Where-Object { $_ -notin @('src\Usb.cs','src\Control.cs','src\Session.cs','src\Bridge.cs','/r:System.Windows.Forms.dll') }
& $compiler /target:exe /out:FramePrep.exe @vision src\Vision.cs src\FrameWorker.cs
if ($LASTEXITCODE -ne 0) { throw 'FramePrep compilation failed' }
$common += 'src\Vision.cs'
Build-SwitchLink winexe SwitchLink.exe src\Window.cs
Build-SwitchLink exe switchctl.exe src\Cli.cs
& $compiler /target:exe /main:SwitchLink.Checks /out:tests\Checks.exe @common tests\Checks.cs tests\SessionChecks.cs src\Window.cs
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
& .\tests\Checks.exe
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
