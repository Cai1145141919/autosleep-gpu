#requires -Version 5
# 独显Autosleep 构建脚本：用 .NET Framework 4 自带 csc 编译，产出单文件 exe。
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$fwDir = Split-Path -Parent $csc

$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$out = Join-Path $dist 'AutosleepGpu.exe'

$ico = Join-Path $root 'assets\app.ico'
if (-not (Test-Path $ico)) {
    $gen = Join-Path $dist 'IconGen.exe'
    & $csc /nologo /target:exe /optimize+ "/out:$gen" `
        "/r:$(Join-Path $fwDir 'System.dll')" "/r:$(Join-Path $fwDir 'System.Drawing.dll')" `
        (Join-Path $root 'tools\IconGen.cs') | Out-Null
    & $gen $ico
}

$sources = @(
    (Join-Path $root 'src\AssemblyInfo.cs'),
    (Join-Path $root 'src\Native.cs'),
    (Join-Path $root 'src\Config.cs'),
    (Join-Path $root 'src\GpuManager.cs'),
    (Join-Path $root 'src\DisplayManager.cs'),
    (Join-Path $root 'src\Program.cs')
)

$params = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/platform:anycpu',
    '/codepage:65001',
    "/out:$out",
    "/win32manifest:$(Join-Path $root 'app.manifest')",
    "/r:$(Join-Path $fwDir 'System.dll')",
    "/r:$(Join-Path $fwDir 'System.Core.dll')",
    "/r:$(Join-Path $fwDir 'System.Drawing.dll')",
    "/r:$(Join-Path $fwDir 'System.Windows.Forms.dll')",
    "/r:$(Join-Path $fwDir 'System.Management.dll')"
)
if (Test-Path $ico) { $params += "/win32icon:$ico" }
$params += $sources

& $csc $params
if ($LASTEXITCODE -ne 0) { throw "编译失败 (exit $LASTEXITCODE)" }

$fi = Get-Item $out
Write-Host ("OK -> {0}  ({1:N0} 字节)" -f $fi.FullName, $fi.Length)
