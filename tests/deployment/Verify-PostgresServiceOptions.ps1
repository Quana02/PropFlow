param([string]$Workflow = (Join-Path $PSScriptRoot '../../.github/workflows/verified-release.yml'))
$ErrorActionPreference = 'Stop'
# Match the runner's raw ProcessStartInfo.Arguments boundary, rather than a shell
# which would hide the single-quote bug. --help never contacts a Docker daemon.
$lines = @(Get-Content -LiteralPath $Workflow | Where-Object { $_ -match '^\s+options:\s*' })
if ($lines.Count -ne 1) { throw 'Expected exactly one PostgreSQL service options line.' }
$options = $lines[0] -replace '^\s+options:\s*', ''
$docker = (Get-Command docker -ErrorAction Stop).Source
$start = [System.Diagnostics.ProcessStartInfo]::new($docker, "create $options --help")
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$process = [System.Diagnostics.Process]::Start($start)
try {
    $output = $process.StandardOutput.ReadToEnd()
    $errorText = $process.StandardError.ReadToEnd()
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        throw "Docker service options rejected (exit $($process.ExitCode)): $($errorText.Trim())"
    }
    if ($output -notmatch '--health-cmd') { throw 'Docker create help was not returned.' }
    Write-Output 'PASS PostgreSQL service options parse through raw process arguments; no container or daemon used.'
} finally {
    $process.Dispose()
}
