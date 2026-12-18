[CmdletBinding()]
param(
    [switch]$Test,
    [switch]$Run,
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $OutDir) { $OutDir = Join-Path $root 'dist' }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "未找到 .NET Framework 4.x 编译器 csc.exe：$csc"
}

$common = @(
    '/nologo', '/codepage:65001', '/platform:anycpu', '/optimize+',
    "/win32icon:$root\assets\app.ico",
    "/win32manifest:$root\src\app.manifest",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll'
)
$sources = @('src\GuardCore.cs', 'src\GuardApp.cs', 'src\AssemblyInfo.cs') | ForEach-Object { Join-Path $root $_ }
$exe = Join-Path $OutDir 'OpenCodeTaskGuard.exe'

& $csc @common /target:winexe "/out:$exe" @sources
if ($LASTEXITCODE -ne 0) { throw "构建主程序失败，退出码 $LASTEXITCODE" }
Write-Host "已生成：$exe"

if ($Test) {
    $testExe = Join-Path $OutDir 'GuardTests.exe'
    $testSources = @((Join-Path $root 'src\GuardCore.cs'), (Join-Path $root 'tests\GuardTests.cs'))
    & $csc /nologo /codepage:65001 /target:exe /platform:anycpu /r:System.dll /r:System.Core.dll /r:System.Web.Extensions.dll "/out:$testExe" @testSources
    if ($LASTEXITCODE -ne 0) { throw "构建测试失败，退出码 $LASTEXITCODE" }
    & $testExe
    if ($LASTEXITCODE -ne 0) { throw "测试失败，退出码 $LASTEXITCODE" }
}

if ($Run) {
    Start-Process -FilePath $exe
}
