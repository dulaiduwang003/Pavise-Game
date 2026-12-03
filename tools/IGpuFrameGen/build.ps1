[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()]
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../../build/IGpuFrameGen')
)

$ErrorActionPreference = 'Stop'

$sourceNames = 'main.cpp', 'Managed.cpp', 'Session.cpp', 'Demo.cpp', 'WindowCapture.cpp', 'Interpolator.cpp', 'Display.cpp'
$sources = foreach ($name in $sourceNames) {
    (Get-Item -LiteralPath (Join-Path $PSScriptRoot $name) -ErrorAction Stop).FullName
}
$vcvars = $env:PAVISE_MSVC_ENV
$compiler = Get-Command cl.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
$loaded = $compiler -and $env:INCLUDE -and $env:LIB -and
    ($env:VSCMD_ARG_TGT_ARCH -eq 'x64' -or $compiler.Source -match '[\\/]x64[\\/]cl\.exe$')
$sdkArgument = ''
if (-not $vcvars -and -not $loaded) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) { throw 'Install Visual Studio x64 C++ tools or set PAVISE_MSVC_ENV.' }
    $installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if ($LASTEXITCODE -ne 0 -or -not $installation) { throw 'MSVC x64 C++ tools were not found.' }
    $vcvars = Join-Path $installation 'VC/Auxiliary/Build/vcvars64.bat'
    $sdkArgument = ' 10.0.26100.0'
}
if ($vcvars) { $vcvars = (Get-Item -LiteralPath $vcvars -ErrorAction Stop).FullName }

$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$objects = [IO.Directory]::CreateDirectory((Join-Path $outputPath 'obj')).FullName
$executable = Join-Path $outputPath 'PaviseFrameGen.exe'
$compilerArguments = @(
    '/nologo', '/std:c++20', '/Zc:__cplusplus', '/utf-8', '/EHsc', '/MT', '/O2', '/Gy', '/W4',
    '/DNDEBUG', '/DUNICODE', '/D_UNICODE', '/DNOMINMAX', '/D_WIN32_WINNT=0x0A00',
    '/Fe"../PaviseFrameGen.exe"'
) + @($sources | ForEach-Object { '"{0}"' -f $_ })
# cl.exe 只把这一行响应文件的剩余部分转给 link.exe
$compilerArguments += @(
    '/link', '/MACHINE:X64', '/SUBSYSTEM:WINDOWS', '/INCREMENTAL:NO', '/OPT:REF', '/OPT:ICF',
    'd3d11.lib', 'dxgi.lib', 'dxcore.lib', 'd3dcompiler.lib', 'dcomp.lib', 'dwmapi.lib',
    'windowsapp.lib', 'ole32.lib', 'user32.lib', 'gdi32.lib', 'shell32.lib'
) -join ' '
# Unicode 响应文件也能保留当前代码页之外的源文件路径
[IO.File]::WriteAllLines((Join-Path $objects 'compiler.rsp'), [string[]]$compilerArguments, [Text.Encoding]::Unicode)
Push-Location -LiteralPath $objects
try {
    if ($vcvars) {
        $compile = 'call "{0}"{1} && cl.exe @compiler.rsp' -f $vcvars, $sdkArgument
        & $env:ComSpec /d /c $compile
    } else {
        & $compiler.Source '@compiler.rsp'
    }
    if ($LASTEXITCODE -ne 0) { throw "PaviseFrameGen x64 build failed with exit code $LASTEXITCODE." }
} finally {
    Pop-Location
}
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) { throw "Build output missing: $executable" }
Write-Output $executable
