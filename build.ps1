$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location -LiteralPath $root

$frameworkDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $frameworkDir 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    Write-Error "csc.exe not found at $csc"
    exit 1
}

$srcDir = Join-Path $root 'src'
$distDir = Join-Path $root 'dist'
if (-not (Test-Path -LiteralPath $distDir)) {
    New-Item -ItemType Directory -Path $distDir | Out-Null
}
$outExe = Join-Path $distDir 'TriQuotaWidget.exe'

$sourceFiles = @(Get-ChildItem -LiteralPath $srcDir -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
if ($sourceFiles.Count -eq 0) {
    Write-Error "No C# source files found in $srcDir"
    exit 1
}

$compilerArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/warn:4',
    '/warnaserror+',
    '/codepage:65001',
    ('/out:' + $outExe),
    ('/reference:' + (Join-Path $frameworkDir 'WPF\PresentationCore.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'WPF\PresentationFramework.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'WPF\WindowsBase.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Xaml.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Drawing.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Windows.Forms.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Web.Extensions.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Net.Http.dll')),
    ('/reference:' + (Join-Path $frameworkDir 'System.Core.dll'))
)
$compilerArgs += $sourceFiles

& $csc @compilerArgs
$compileExit = $LASTEXITCODE
if ($compileExit -ne 0) {
    Write-Error "Compilation failed with exit code $compileExit"
    exit $compileExit
}
if (-not (Test-Path -LiteralPath $outExe)) {
    Write-Error "Compilation did not produce $outExe"
    exit 1
}

$probesSrc = Join-Path $root 'probes'
$probesDst = Join-Path $distDir 'probes'
if (-not (Test-Path -LiteralPath $probesDst)) {
    New-Item -ItemType Directory -Path $probesDst | Out-Null
}
if (Test-Path -LiteralPath $probesSrc) {
    Copy-Item -Path (Join-Path $probesSrc '*') -Destination $probesDst -Force
} else {
    Write-Error "probes directory not found at $probesSrc"
    exit 1
}

Write-Host "Build succeeded: $outExe"
exit 0
