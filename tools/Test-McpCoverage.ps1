param([string]$OutputDirectory = '')
$ErrorActionPreference = 'Stop'
$mcpCoverageRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $mcpCoverageRoot ('build/McpCoverage-' + [Guid]::NewGuid().ToString('N')) }
$mcpCoverageOutput = [IO.Path]::GetFullPath($OutputDirectory)
$null = New-Item -ItemType Directory -Force -Path $mcpCoverageOutput
$mcpCoverageSources = @(Get-ChildItem -LiteralPath (Join-Path $mcpCoverageRoot 'src') -Recurse -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$mcpCoverageSources += Join-Path $mcpCoverageRoot 'tests/McpCoverageChecks.cs'
$mcpCoverageManifest = @($mcpCoverageSources | ForEach-Object { [pscustomobject]@{Path=$_; SHA256=(Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash} })
$mcpCoverageManifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $mcpCoverageOutput 'source-manifest.json') -Encoding UTF8
$mcpCoverageResponse = Join-Path $mcpCoverageOutput 'sources.rsp'
[IO.File]::WriteAllLines($mcpCoverageResponse, [string[]]@($mcpCoverageSources | ForEach-Object { '"' + $_ + '"' }), (New-Object Text.UTF8Encoding($true)))
$mcpCoverageExe = Join-Path $mcpCoverageOutput 'Pavise.McpCoverage.exe'
$mcpCoverageCompiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $mcpCoverageCompiler -nologo -target:exe -platform:x64 -unsafe+ -optimize+ -codepage:65001 -nowarn:0649 `
    '-define:PAVISE_SELFTEST;PAVISE_SUPPRESSION_STRENGTH_CHECKS' '-main:PaviseApp.McpCoverageChecks' ('-out:' + $mcpCoverageExe) `
    -reference:System.dll -reference:System.Core.dll -reference:System.Drawing.dll -reference:System.Windows.Forms.dll `
    -reference:System.Management.dll -reference:System.Xml.dll ('@' + $mcpCoverageResponse) *> (Join-Path $mcpCoverageOutput 'compile.log')
if ($LASTEXITCODE -ne 0) { Get-Content -LiteralPath (Join-Path $mcpCoverageOutput 'compile.log') -Tail 20; throw 'MCP coverage checks failed to compile.' }
$mcpCoverageStart = New-Object Diagnostics.ProcessStartInfo
$mcpCoverageStart.FileName = $mcpCoverageExe
$mcpCoverageStart.UseShellExecute = $false
$mcpCoverageStart.CreateNoWindow = $true
$mcpCoverageStart.WindowStyle = 'Hidden'
$mcpCoverageStart.RedirectStandardOutput = $true
$mcpCoverageStart.RedirectStandardError = $true
$mcpCoverageProcess = [Diagnostics.Process]::Start($mcpCoverageStart)
try {
    $mcpCoverageStdout = $mcpCoverageProcess.StandardOutput.ReadToEndAsync()
    $mcpCoverageStderr = $mcpCoverageProcess.StandardError.ReadToEndAsync()
    if (-not $mcpCoverageProcess.WaitForExit(60000)) { $mcpCoverageProcess.Kill(); throw 'MCP coverage checks timed out.' }
    $mcpCoverageProcess.WaitForExit()
    $mcpCoverageResult = $mcpCoverageStdout.Result + $mcpCoverageStderr.Result
    [IO.File]::WriteAllText((Join-Path $mcpCoverageOutput 'result.log'), $mcpCoverageResult)
    Write-Output $mcpCoverageResult
    if ($mcpCoverageProcess.ExitCode -ne 0) { throw 'MCP coverage checks failed.' }
} finally { $mcpCoverageProcess.Dispose() }
foreach ($mcpCoverageItem in $mcpCoverageManifest) {
    if ((Get-FileHash -LiteralPath $mcpCoverageItem.Path -Algorithm SHA256).Hash -ne $mcpCoverageItem.SHA256) { throw 'Sources changed during checks.' }
}
Write-Output ('OUTPUT ' + $mcpCoverageOutput)
