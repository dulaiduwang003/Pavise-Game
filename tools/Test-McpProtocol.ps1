param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $OutputDirectory) { $OutputDirectory = Join-Path ([IO.Path]::GetTempPath()) ('Pavise-McpProtocol-' + [guid]::NewGuid().ToString('N')) }
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Use a new output directory.' }
$null = New-Item -ItemType Directory -Path $output
# 只编译 MCP 框架本身 设置读写不在检查范围内
$mcp = Join-Path $workspace 'src/Tuning/Ai/Mcp'
$sources = @('McpJson.cs', 'McpTool.cs', 'McpProtocol.cs', 'McpServer.cs' | ForEach-Object { Join-Path $mcp $_ })
$sources += Join-Path $workspace 'tests/McpProtocolChecks.cs'
$before = @($sources | ForEach-Object { [pscustomobject]@{Path=$_;SHA256=(Get-FileHash -LiteralPath $_).Hash} })
$exe = Join-Path $output 'McpProtocolChecks.exe'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $compiler -nologo -target:exe -platform:x64 -optimize+ -codepage:65001 -warn:4 -warnaserror+ -main:PaviseApp.McpProtocolChecks ('-out:'+$exe) -reference:System.dll -reference:System.Core.dll $sources *> (Join-Path $output 'compile.log')
if ($LASTEXITCODE -ne 0) { Get-Content -LiteralPath (Join-Path $output 'compile.log'); throw 'MCP protocol checks failed to compile.' }
$start = New-Object Diagnostics.ProcessStartInfo
$start.FileName=$exe; $start.WorkingDirectory=$output; $start.UseShellExecute=$false; $start.CreateNoWindow=$true; $start.WindowStyle='Hidden'
$start.RedirectStandardOutput=$true; $start.RedirectStandardError=$true
$child = [Diagnostics.Process]::Start($start)
try {
    $stdout=$child.StandardOutput.ReadToEndAsync(); $stderr=$child.StandardError.ReadToEndAsync()
    if (-not $child.WaitForExit(60000)) { $child.Kill(); throw 'MCP protocol checks exceeded 60 seconds.' }
    $child.WaitForExit(); $result=$stdout.Result+$stderr.Result
    [IO.File]::WriteAllText((Join-Path $output 'result.txt'), $result)
    Write-Output $result
    if ($child.ExitCode -ne 0) { throw 'MCP protocol checks failed.' }
} finally { $child.Dispose() }
$drift = @($before | Where-Object { (Get-FileHash -LiteralPath $_.Path).Hash -ne $_.SHA256 })
if ($drift.Count) { throw 'Sources changed during the checks.' }
Write-Output ('OUTPUT ' + $output)
