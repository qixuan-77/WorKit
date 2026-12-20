#requires -Version 7
param([switch]$Offline)
. "$PSScriptRoot\Environment.ps1"
$archive = "$cache\llama-b13494-bin-win-cpu-x64.zip"
$expected = '60d3182c9ef369847771545e47a28904823e3309ca5c36044f1ab503c00acf9f'
if (!(Test-Path -LiteralPath $archive)) {
    if ($Offline) { throw 'Run scripts/PrepareAi.ps1 online first.' }
    $uri = 'https://github.com/ggml-org/llama.cpp/releases/download/b13494/llama-b13494-bin-win-cpu-x64.zip'
    $tempFile = "$archive.$([guid]::NewGuid()).part"
    Invoke-WebRequest -Uri $uri -OutFile $tempFile
    if ((Get-FileHash -LiteralPath $tempFile).Hash -ne $expected) { throw 'Unexpected llama.cpp archive.' }
    Move-Item -LiteralPath $tempFile -Destination $archive
}
if ((Get-FileHash -LiteralPath $archive).Hash -ne $expected) { throw 'Incorrect llama.cpp checksum.' }
$target = "$cache\llama-b13494"
$null = New-Item -ItemType Directory -Path $target -Force
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($line in Get-Content "$PSScriptRoot\llama-b13494.sha256") {
        $hash,$name = $line -split '  '
        $path = Join-Path $target $name
        if (!(Test-Path -LiteralPath $path)) {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($name),$path)
        }
        if ((Get-FileHash -LiteralPath $path).Hash -ne $hash) { throw "Unexpected runtime file $name" }
    }
} finally { $zip.Dispose() }
Write-Output "Verified llama.cpp CPU b13494 in $target."
