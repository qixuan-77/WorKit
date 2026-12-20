#requires -Version 7
param(
    [ValidatePattern('^[A-Za-z][A-Za-z0-9._-]+$')]
    [string]$Name = 'WorKit-0.3.0-win-x64',
    [ValidatePattern('^[A-Za-z][A-Za-z0-9._-]+$')]
    [string]$Run = ('verify-' + (Get-Date -Format yyyyMMdd-HHmmss))
)
. "$PSScriptRoot\Environment.ps1"
Set-Location -LiteralPath $root
$package = Join-Path "$root\artifacts" $Name
$archive = "$package.zip"
$testRoot = Join-Path $cache $Run
if (Test-Path -LiteralPath $testRoot) { throw 'Choose an unused verification directory.' }
$checksum = (Get-FileHash -LiteralPath $archive).Hash
Write-Output "$Name.zip SHA-256 $checksum"
Write-Output "ZIP bytes $((Get-Item -LiteralPath $archive).Length)"
foreach ($purpose in 'desktop','offline') {
    $folder = Join-Path $testRoot $purpose
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$folder)
    $files = @(Get-ChildItem -LiteralPath $package -Recurse -File)
    $other = @(Get-ChildItem -LiteralPath $folder -Recurse -File)
    if ($files.Count -ne $other.Count) { throw 'File count mismatch.' }
    foreach ($f in $files) {
        $relative = [IO.Path]::GetRelativePath($package, $f.FullName)
        $unpacked = Join-Path $folder $relative
        if ((Get-FileHash -LiteralPath $unpacked).Hash -ne (Get-FileHash -LiteralPath $f.FullName).Hash) {
            throw "Mismatch: $relative"
        }
    }
    Write-Output "$purpose extraction verified all $($files.Count) files."
}
# The only additions to the second extraction are the test runner and its
# manifest. The runtime, app DLL, models and ONNX libraries must come from ZIP.
$bin = "$root\tests\bin\Release\net10.0-windows\win-x64"
foreach ($extension in 'exe','dll','deps.json','runtimeconfig.json') {
    Copy-Item -LiteralPath "$bin\WorKit.Tests.$extension" -Destination "$testRoot\offline"
}
$start = [Diagnostics.ProcessStartInfo]::new("$testRoot\offline\WorKit.Tests.exe")
$start.WorkingDirectory = "$testRoot\offline"
$start.UseShellExecute = $false
$start.Environment['DOTNET_ROOT'] = "$testRoot\offline"
$start.Environment['PATH'] = "$env:SystemRoot\System32;$env:SystemRoot"
$start.Environment['DOTNET_MULTILEVEL_LOOKUP'] = '0'
$start.Environment['NUGET_PACKAGES'] = "$testRoot\empty-packages"
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$start.StandardOutputEncoding = $start.StandardErrorEncoding = [Text.Encoding]::UTF8
$process = [Diagnostics.Process]::Start($start)
try {
    $errors = $process.StandardError.ReadToEndAsync()
    $process.StandardOutput.ReadToEnd()
    $process.WaitForExit()
    if ($process.ExitCode) { throw "Packaged tests failed. $($errors.Result)" }
} finally { $process.Dispose() }
Write-Output "Desktop test copy: $testRoot\desktop\WorKit.exe"
