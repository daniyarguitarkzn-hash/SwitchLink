$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$common = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','src\Usb.cs','src\Control.cs')
$fx = Split-Path $compiler
$common += @('/r:System.Web.Extensions.dll',"/r:$fx\System.Runtime.WindowsRuntime.dll","/r:$fx\System.Runtime.dll",
    "/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll",'src\Bridge.cs','src\Session.cs','src\Frame.cs','src\PixelOps.cs','src\LocalOcr.cs')
$common += @('Foundation','Globalization','Graphics','Media','Storage') | ForEach-Object { "/r:$env:WINDIR\System32\WinMetadata\Windows.$_.winmd" }
function Build-SwitchLink([string]$target, [string]$output, [string]$source) {
    & $compiler "/target:$target" "/out:$output" @common $source
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $output" }
}
Build-SwitchLink exe switchctl.exe src\Cli.cs
Build-SwitchLink winexe SwitchLink.exe src\Window.cs
& $compiler /target:exe /main:SwitchLink.Checks /out:tests\Checks.exe @common tests\Checks.cs tests\SessionChecks.cs src\Window.cs
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
& .\tests\Checks.exe
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
