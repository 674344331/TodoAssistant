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
        $process = Start-Process -FilePath $testExe -ArgumentList ('"' + $runDirectory + '"') -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
        if (-not $process.WaitForExit(30000)) { $process.Kill(); throw 'Core test timed out. The requested CLR may be unavailable; no runtime was installed by this script.' }
        $output = [System.IO.File]::ReadAllText($stdout)
        Write-Output $output
        if ($process.ExitCode -ne 0) { throw ('Core tests failed: ' + [System.IO.File]::ReadAllText($stderr)) }
        if (-not $output.Contains('Runtime: ' + $expectedPrefix)) { throw "Core tests did not use the requested runtime $runtime." }
        if (-not $output.Contains('ImageRuntimeVersion: v2.0.50727')) { throw 'The executable was not compiled against CLR 2 metadata.' }
        $imagePath = Join-Path $runDirectory 'native-preview.png'
        $dataPath = Join-Path $runDirectory ('smoke-' + [Guid]::NewGuid().ToString('N'))
        $arguments = '--data-dir "' + $dataPath + '" --smoke-test "' + $imagePath + '"'
        $process = Start-Process -FilePath (Join-Path $runDirectory 'DeskTodo.exe') -ArgumentList $arguments -WindowStyle Hidden -PassThru
        if (-not $process.WaitForExit(30000)) { $process.Kill(); throw 'UI smoke test timed out.' }
        $smokeResult = [System.IO.File]::ReadAllText($imagePath + '.result.txt')
        Write-Output $smokeResult
        if ($process.ExitCode -ne 0) { throw 'UI smoke test failed.' }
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
