param([string]$OutputDirectory = '')
$ErrorActionPreference = 'Stop'
$sourceDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $sourceDirectory 'test-output' }
$outputPath = [System.IO.Path]::GetFullPath($OutputDirectory)
[System.IO.Directory]::CreateDirectory($outputPath) | Out-Null
$buildOutput = Join-Path $outputPath 'build'
& (Join-Path $sourceDirectory 'build.ps1') -OutputDirectory $buildOutput
& (Join-Path $sourceDirectory 'build.ps1') -OutputDirectory $buildOutput -Target Tests
$failures = @()
$runSummary = @()
$utf8 = New-Object System.Text.UTF8Encoding($false)
function Invoke-TestProcess {
    param([string]$FilePath, [string]$Arguments, [string]$StdoutPath = '', [string]$StderrPath = '', [int]$TimeoutSeconds = 30)
    # Own the Process handle explicitly. Start-Process can lose ExitCode when a
    # fast child exits before PowerShell has attached its asynchronous watcher.
    $process = New-Object System.Diagnostics.Process
    $process.StartInfo.FileName = $FilePath
    $process.StartInfo.Arguments = $Arguments
    $process.StartInfo.UseShellExecute = $false
    $process.StartInfo.CreateNoWindow = $true
    $process.StartInfo.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
    $process.StartInfo.RedirectStandardOutput = $true
    $process.StartInfo.RedirectStandardError = $true
    try {
        $null = $process.Start()
        $outTask = $process.StandardOutput.ReadToEndAsync()
        $errTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) { $process.Kill(); throw "Test timed out after $TimeoutSeconds seconds: $FilePath" }
        $output = $outTask.GetAwaiter().GetResult()
        $errors = $errTask.GetAwaiter().GetResult()
        if ($StdoutPath) { [System.IO.File]::WriteAllText($StdoutPath, $output, $utf8) }
        if ($StderrPath) { [System.IO.File]::WriteAllText($StderrPath, $errors, $utf8) }
        return $process.ExitCode
    } finally { $process.Dispose() }
}
foreach ($runtime in @('v2.0.50727','v4.0')) {
    $label = 'clr2'
    $expectedPrefix = '2.0.'
    if ($runtime -eq 'v4.0') { $label = 'clr4'; $expectedPrefix = '4.0.' }
    $runDirectory = Join-Path $outputPath $label
    [System.IO.Directory]::CreateDirectory($runDirectory) | Out-Null
    foreach ($name in @('DeskTodo.exe','CoreTests.exe')) {
        Copy-Item -LiteralPath (Join-Path $buildOutput $name) -Destination (Join-Path $runDirectory $name) -Force
        $config = '<?xml version="1.0" encoding="utf-8"?><configuration><startup><supportedRuntime version="' + $runtime + '" /></startup></configuration>'
        [System.IO.File]::WriteAllText((Join-Path $runDirectory ($name + '.config')), $config, $utf8)
    }
    try {
        $testExe = Join-Path $runDirectory 'CoreTests.exe'
        $stdout = Join-Path $runDirectory 'core-stdout.txt'
        $stderr = Join-Path $runDirectory 'core-stderr.txt'
        $exitCode = Invoke-TestProcess -FilePath $testExe -Arguments ('"' + $runDirectory + '"') -StdoutPath $stdout -StderrPath $stderr
        $output = [System.IO.File]::ReadAllText($stdout)
        Write-Output $output
        if ($exitCode -ne 0) { throw ('Core tests failed: ' + [System.IO.File]::ReadAllText($stderr)) }
        if (-not $output.Contains('Runtime: ' + $expectedPrefix)) { throw "Core tests did not use the requested runtime $runtime." }
        if (-not $output.Contains('ImageRuntimeVersion: v2.0.50727')) { throw 'The executable was not compiled against CLR 2 metadata.' }
        $imagePath = Join-Path $runDirectory 'native-preview.png'
        # Leave room for the hash-named images in nested backup and restore cases on CLR 2.
        $dataPath = Join-Path $runDirectory ('s-' + [Guid]::NewGuid().ToString('N').Substring(0, 12))
        $arguments = '--data-dir "' + $dataPath + '" --smoke-test "' + $imagePath + '"'
        $exitCode = Invoke-TestProcess -FilePath (Join-Path $runDirectory 'DeskTodo.exe') -Arguments $arguments -TimeoutSeconds 90
        $smokeResult = [System.IO.File]::ReadAllText($imagePath + '.result.txt')
        Write-Output $smokeResult
        if ($exitCode -ne 0) { throw 'UI smoke test failed.' }
        if (-not $smokeResult.Contains('Runtime: ' + $expectedPrefix)) { throw "WPF smoke test did not prove it used $runtime." }
        $runSummary += "$label PASS: core scenarios and WPF smoke ran on $runtime."
    }
    catch { $failures += "$label FAIL: $($_.Exception.Message)"; Write-Warning $failures[$failures.Count - 1] }
}
$report = ($runSummary + $failures) -join [Environment]::NewLine
[System.IO.File]::WriteAllText((Join-Path $outputPath 'runtime-test-summary.txt'), $report, $utf8)
Write-Output $report
if ($failures.Count -ne 0) { throw 'One or more runtime paths failed. See runtime-test-summary.txt and preserved test data.' }
Write-Output 'Both runtime paths passed. Tests did not modify startup registry or install a runtime.'
