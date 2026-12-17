param(
    [switch]$PlayPreview,
    [string]$Zig = '',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../../build/devbench')
)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (-not $Zig) {
    $command = Get-Command zig.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) {
        $Zig = $command.Source
    } else {
        $Zig = Join-Path $root 'build/cc/zig/zig-x86_64-windows-0.15.2/zig.exe'
    }
}
if (-not (Test-Path -LiteralPath $Zig -PathType Leaf)) { throw 'Add Zig 0.15.2 to PATH or pass -Zig with the path to zig.exe.' }
$Zig = (Resolve-Path -LiteralPath $Zig).ProviderPath
$headers = Join-Path (Split-Path -Parent $Zig) 'lib/libc/include/any-windows-any'
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) { throw 'The x64 .NET Framework 4 compiler was not found.' }

$work = Join-Path $output ('build-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work -Force
$cache = Join-Path $output 'zig-cache'
$oldLocal = [Environment]::GetEnvironmentVariable('ZIG_LOCAL_CACHE_DIR')
$oldGlobal = [Environment]::GetEnvironmentVariable('ZIG_GLOBAL_CACHE_DIR')
try {
    $env:ZIG_LOCAL_CACHE_DIR = $cache
    $env:ZIG_GLOBAL_CACHE_DIR = $cache
    $native = Join-Path $work 'PaviseBench.dll'
    $zigArgs = @('c++', '-target', 'x86_64-windows-gnu', '-O2', '-std=c++17', '-Wall', '-Wextra', '-Werror',
        '-fno-exceptions', '-fno-rtti', '-ffreestanding', '-nostdlib', '-fno-stack-protector', '-g0', '-isystem', $headers,
        '-DPAVISE_NATIVE_STANDALONE', '-shared', '-Wl,--entry=PaviseBenchDllMain', '-Wl,--build-id=none',
        '-o', $native, (Join-Path $PSScriptRoot 'PaviseBench.cpp'), '-lkernel32')
    & $Zig @zigArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "DevBench native build failed ($LASTEXITCODE)." }

    $name = if ($PlayPreview) { 'FourCorners.exe' } else { 'PaviseDevBench.exe' }
    $target = if ($PlayPreview) { '-target:winexe' } else { '-target:exe' }
    $staged = Join-Path $work $name
    $cscArgs = @('-nologo', $target, '-platform:x64', '-optimize+', '-codepage:65001',
        ('-out:' + $staged), ('-resource:' + $native + ',Pavise.DevBench.Native'),
        (Join-Path $PSScriptRoot 'BenchHost.cs'), (Join-Path $PSScriptRoot 'BenchStats.cs'),
        (Join-Path $PSScriptRoot 'NativeBench.cs'), (Join-Path $root 'src/Tuning/Ai/Mcp/McpJson.cs'))
    if ($PlayPreview) { $cscArgs += '-define:PAVISE_PLAY_PREVIEW'; $cscArgs += ('-win32icon:' + (Join-Path $root 'src/Assets/Pavise.ico')) }
    & $csc @cscArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "DevBench host build failed ($LASTEXITCODE)." }

    $exe = Join-Path $output $name
    if ([IO.File]::Exists($exe)) { [IO.File]::Replace($staged, $exe, [NullString]::Value) }
    else { [IO.File]::Move($staged, $exe) }
    Write-Output $exe
} finally {
    [Environment]::SetEnvironmentVariable('ZIG_LOCAL_CACHE_DIR', $oldLocal)
    [Environment]::SetEnvironmentVariable('ZIG_GLOBAL_CACHE_DIR', $oldGlobal)
    $resolved = (Get-Item -LiteralPath $work).FullName
    if ($resolved -eq $work -and (Split-Path -Parent $resolved) -eq $output) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
