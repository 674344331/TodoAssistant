param(
    [string]$OutputDirectory = '',
    [ValidateSet('App','Tests')][string]$Target = 'App',
    [switch]$IgnoreReferenceAssemblies
)

$ErrorActionPreference = 'Stop'
$sourceDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $sourceDirectory 'out' }
$frameworkRoot = Join-Path $env:WINDIR 'Microsoft.NET/Framework'
$framework2 = Join-Path $frameworkRoot 'v2.0.50727'
$compiler = Join-Path $frameworkRoot 'v4.0.30319/csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The build host needs the C# 5 compiler from .NET Framework 4.5 or later. The generated program targets .NET 3.5 APIs and does NOT require Framework 4.x on Windows 7.'
}
$programFiles32 = ${env:ProgramFiles(x86)}
if (-not $programFiles32) { $programFiles32 = $env:ProgramFiles }
$referenceRoot = Join-Path $programFiles32 'Reference Assemblies/Microsoft/Framework'
$reference3 = Join-Path $referenceRoot 'v3.0'
$reference35 = Join-Path $referenceRoot 'v3.5'

# No Framework 4.x implementation or reference assemblies are permitted.
# Prefer the reference pack. A standard installed .NET 3.5 also provides the
# same public API in its CLR 2 runtime/GAC assemblies, so Visual Studio is not
# required. Validate identity before passing any candidate to the compiler.
function Resolve-LegacyAssembly {
    param([string]$Name, [string]$Version, [string]$Token, [string]$ReferenceDirectory)
    $fileName = $Name + '.dll'
    $candidates = @()
    if (-not $IgnoreReferenceAssemblies -and $ReferenceDirectory) {
        $candidates += Join-Path $ReferenceDirectory $fileName
    }
    if ($Version -eq '2.0.0.0') {
        $candidates += Join-Path $framework2 $fileName
    } else {
        $candidates += Join-Path (Join-Path $frameworkRoot 'v3.5') $fileName
        $candidates += Join-Path (Join-Path $frameworkRoot 'v3.0/WPF') $fileName
        $candidates += Join-Path (Join-Path $frameworkRoot 'v3.0/Windows Communication Foundation') $fileName
    }
    # Only the original CLR 2 GAC and x86/MSIL assemblies are eligible.
    # Never search Microsoft.NET/assembly (CLR 4), GAC_64 or arbitrary DLLs.
    foreach ($gac in @('GAC_MSIL','GAC_32','GAC')) {
        $gacRoot = Join-Path (Join-Path $env:WINDIR 'assembly') $gac
        $identityDirectory = Join-Path (Join-Path $gacRoot $Name) ($Version + '__' + $Token)
        $candidates += Join-Path $identityDirectory $fileName
    }
    foreach ($candidate in $candidates) {
        if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) { continue }
        try {
            $identity = [System.Reflection.AssemblyName]::GetAssemblyName($candidate)
            $actualToken = [BitConverter]::ToString($identity.GetPublicKeyToken()).Replace('-','').ToLowerInvariant()
            if ($identity.Name -eq $Name -and $identity.Version.ToString() -eq $Version -and $actualToken -eq $Token) {
                return $candidate
            }
        } catch {
            # Try the next known legacy path; do not accept an unreadable file.
        }
    }
    throw ("Missing .NET 3.5 build component: {0}, version {1}. Enable/install .NET Framework 3.5 on this build PC, or install its original reference assemblies. Do not substitute .NET 4.x DLLs. No Windows setting was changed." -f $Name, $Version)
}
$references = @(
    (Resolve-LegacyAssembly 'mscorlib' '2.0.0.0' 'b77a5c561934e089' ''),
    (Resolve-LegacyAssembly 'System' '2.0.0.0' 'b77a5c561934e089' ''),
    (Resolve-LegacyAssembly 'System.Xml' '2.0.0.0' 'b77a5c561934e089' ''),
    (Resolve-LegacyAssembly 'System.Windows.Forms' '2.0.0.0' 'b77a5c561934e089' ''),
    (Resolve-LegacyAssembly 'System.Drawing' '2.0.0.0' 'b03f5f7f11d50a3a' ''),
    (Resolve-LegacyAssembly 'System.Core' '3.5.0.0' 'b77a5c561934e089' $reference35),
    (Resolve-LegacyAssembly 'System.Runtime.Serialization' '3.0.0.0' 'b77a5c561934e089' $reference3),
    (Resolve-LegacyAssembly 'System.ServiceModel.Web' '3.5.0.0' '31bf3856ad364e35' $reference35),
    (Resolve-LegacyAssembly 'WindowsBase' '3.0.0.0' '31bf3856ad364e35' $reference3),
    (Resolve-LegacyAssembly 'PresentationCore' '3.0.0.0' '31bf3856ad364e35' $reference3),
    (Resolve-LegacyAssembly 'PresentationFramework' '3.0.0.0' '31bf3856ad364e35' $reference3)
)
$outputPath = [System.IO.Path]::GetFullPath($OutputDirectory)
[System.IO.Directory]::CreateDirectory($outputPath) | Out-Null
$sourceNames = @('Compat.cs','Core.cs','Platform.cs','PinnedOverlay.cs','PinnedPaging.cs','EdgeResizer.cs','PersistentColorDialog.cs','BackgroundImages.cs','FeatureSettings.cs','MotionPreferences.cs','EdgeDock.cs','Reminders.cs','ReminderTimeControls.cs','CalendarView.cs','CalendarWindow.cs','CalendarWindow.Groups.cs','CalendarWindow.GroupSmoke.cs','MainWindow.Features.cs','MainWindow.Motion.cs','MainWindow.Settings.cs','MainWindow.Transparency.cs','MainWindow.TransparencyTests.cs','MainWindow.WorkflowTests.cs','MainWindow.cs','Program.cs')
$exeName = 'DeskTodo.exe'
$targetType = 'winexe'
if ($Target -eq 'Tests') { $sourceNames = @('Compat.cs','Core.cs','Platform.cs','SettingsTests.cs','PinnedPaging.cs','PinnedPagingTests.cs','EdgeResizer.cs','EdgeResizerTests.cs','BackgroundImages.cs','BackgroundImagesTests.cs','FeatureSettings.cs','FeatureSettingsTests.cs','SchedulingTests.cs','MotionPreferences.cs','EdgeDock.cs','EdgeDockTests.cs','Reminders.cs','ReminderTests.cs','CalendarView.cs','CalendarViewTests.cs','TodayCompletionTests.cs','Tests.cs'); $exeName = 'CoreTests.exe'; $targetType = 'exe' }
$sources = $sourceNames | ForEach-Object { Join-Path $sourceDirectory $_ }
foreach ($source in $sources) { if (-not (Test-Path -LiteralPath $source)) { throw "Missing source: $source" } }
$arguments = @(
    '/nologo', '/noconfig', '/nostdlib+', '/langversion:5', "/target:$targetType", '/platform:x86',
    '/optimize+', '/debug-', '/utf8output', '/codepage:65001', '/warn:4',
    ("/out:{0}" -f (Join-Path $outputPath $exeName))
)
if ($Target -eq 'App') {
    $arguments += "/win32manifest:$(Join-Path $sourceDirectory 'app.manifest')"
    $arguments += "/win32icon:$(Join-Path $sourceDirectory 'app.ico')"
}
foreach ($reference in $references) { $arguments += "/reference:$reference" }
& $compiler @arguments @sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
Copy-Item -LiteralPath (Join-Path $sourceDirectory 'DeskTodo.exe.config') -Destination (Join-Path $outputPath ($exeName + '.config')) -Force
Write-Output ("Built: {0}" -f (Join-Path $outputPath $exeName))
Write-Output 'Target: .NET Framework 3.5 API / CLR 2 metadata / x86; preferred CLR 2, fallback CLR 4.'
