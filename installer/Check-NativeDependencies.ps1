param([Parameter(Mandatory)][string]$AppFolder)
$ErrorActionPreference = 'Stop'
$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio/Installer/vswhere.exe'
$dumpbin = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find 'VC\Tools\MSVC\**\bin\Hostx64\x64\dumpbin.exe' | Select-Object -First 1
if (!$dumpbin) { throw '找不到 x64 dumpbin，无法检查原生依赖。' }
$binaries = @(
    "$PSScriptRoot/../target/release/hyperfluent_uninstall.dll"
    "$AppFolder/hyperfluent-core.exe"
    "$AppFolder/MiDropExt/MiDropShare.exe"
    "$AppFolder/MiDropExt/mipcplus_midrop.dll"
)
foreach ($file in $binaries) {
    $imports = & $dumpbin /nologo /dependents $file
    if ($LASTEXITCODE -or !($imports -match '^\s+[\w.-]+\.dll\s*$')) { throw "无法读取导入表：$file" }
    $redist = $imports -match '^\s+(vcruntime|msvcp|concrt)14\w*\.dll\s*$'
    if ($redist) { throw "$file 依赖系统 VC++ 运行库：$redist" }
    Write-Host "PASS no external MSVC runtime: $(Split-Path -Leaf $file)"
}
