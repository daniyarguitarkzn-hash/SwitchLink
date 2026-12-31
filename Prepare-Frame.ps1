<#
.SYNOPSIS
  Читает выделение на Switch или локальном снимке. Изображения сохраняются только по запросу.
.EXAMPLE
  .\Prepare-Frame.ps1 -TextOnly
.EXAMPLE
  .\Prepare-Frame.ps1 -InputFile menu.jpg -Area full -Preview small.jpg -OcrImage text.png
#>
[CmdletBinding()]
param(
    [Parameter(Position=0)][ValidateNotNullOrEmpty()][string]$InputFile,
    [ValidateNotNullOrEmpty()][string]$Area='auto',
    [ValidateSet('auto','ru','en')][string]$Lang='auto',
    [string]$Filter,
    [string]$Preview,
    [string]$OcrImage,
    [ValidateRange(64,4096)][int]$Width=640,
    [ValidateRange(20,95)][int]$Quality=72,
    [switch]$TextOnly
)
$ErrorActionPreference='Stop'
# Keep paths separate from options. The offline worker does not contain a USB driver.
$worker=Join-Path $PSScriptRoot 'FramePrep.exe'
if (-not (Test-Path -LiteralPath $worker -PathType Leaf)) { throw 'Не найден FramePrep.exe. Запусти build.ps1.' }
if ($PSBoundParameters.ContainsKey('InputFile')) {
    $file=Get-Item -LiteralPath $InputFile -ErrorAction Stop
    if ($file.PSIsContainer -or $file.PSProvider.Name -ne 'FileSystem') { throw 'Выбери файл снимка.' }
    $program=$worker
    $options=@($file.FullName)
} else {
    $program=Join-Path $PSScriptRoot 'switchctl.exe'
    $options=@('vision')
}
$options+=@('--area',$Area.ToLowerInvariant(),'--lang',$Lang.ToLowerInvariant(),'--width',"$Width",'--quality',"$Quality")
if ($Filter) { $options+=@('--filter',$Filter) }
if ($Preview) { $options+=@('--preview',$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Preview)) }
if ($OcrImage) { $options+=@('--ocr-image',$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OcrImage)) }
$encoding=[Console]::OutputEncoding
try {
    [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
    $response=& $program @options
    if ($LASTEXITCODE -ne 0) { throw "Обработка остановлена. Код $LASTEXITCODE." }
    if ($TextOnly) { ($response | ConvertFrom-Json).text } else { $response }
} finally {
    [Console]::OutputEncoding=$encoding
}
