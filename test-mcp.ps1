$ErrorActionPreference = "Stop"

# Try BOTH framing formats: Content-Length and newline-delimited
$msg = '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"test","version":"0.1"}}}'

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = "dotnet"
$psi.Arguments = "`"$PSScriptRoot\bin\publish\BonsaiMcpServer.dll`""
$psi.WorkingDirectory = "$PSScriptRoot\..\Bonsai2.4"
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.CreateNoWindow = $true
$psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8

Write-Host "Starting MCP server..."
$proc = [System.Diagnostics.Process]::Start($psi)

$stdoutTask = $proc.StandardOutput.ReadToEndAsync()
$stderrTask = $proc.StandardError.ReadToEndAsync()

# Try newline-delimited JSON (no Content-Length header)
Write-Host "Sending initialize as newline-delimited JSON..."
$writer = New-Object System.IO.StreamWriter($proc.StandardInput.BaseStream, [System.Text.Encoding]::UTF8)
$writer.AutoFlush = $true
$writer.WriteLine($msg)

Write-Host "Waiting 5 seconds..."
Start-Sleep -Seconds 5

$proc.StandardInput.Close()
$proc.WaitForExit(5000)

Write-Host "=== STDOUT ==="
if ($stdoutTask.IsCompleted) {
    $out = $stdoutTask.Result
    Write-Host "Length: $($out.Length)"
    Write-Host $out
} else {
    Write-Host "(still waiting)"
}
Write-Host "=== STDERR ==="
if ($stderrTask.IsCompleted) {
    Write-Host $stderrTask.Result
} else {
    Write-Host "(still waiting)"
}
if (-not $proc.HasExited) { $proc.Kill() }
Write-Host "Exit code: $($proc.ExitCode)"
