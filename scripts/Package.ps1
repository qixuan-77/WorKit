#requires -Version 7
param(
    [ValidatePattern('^[A-Za-z][A-Za-z0-9._-]+$')]
    [string]$Name = 'WorKit-0.3.0-win-x64',
    [switch]$Offline
)
. "$PSScriptRoot\Environment.ps1"
Set-Location -LiteralPath $root
$destination = Join-Path "$root\artifacts" $Name
$archive = "$destination.zip"
if ((Test-Path -LiteralPath $destination) -or (Test-Path -LiteralPath $archive)) {
    throw 'Output already exists. Supply a new -Name to preserve previous packages.'
}
& "$PSScriptRoot\PrepareAi.ps1" -Offline:$Offline
$restore = @('--locked-mode')
if ($Offline) { $restore += @('--configfile', "$cache\NuGet.Config", '-p:NuGetAudit=false') }
dotnet restore src/WorKit.csproj @restore
if ($LASTEXITCODE) { throw 'Restore failed' }

$hashes = @{
    det='D2A7720D45A54257208B1E13E36A8479894CB74155A5EFE29462512D42F49DA9'
    rec='48FC40F24F6D2A207A2B1091D3437EB3CC3EB6B676DC3EF9C37384005483683B'
}
foreach ($model in $hashes.Keys) {
    if ((Get-FileHash "src/models/$model.onnx").Hash -ne $hashes[$model]) { throw "Model mismatch: $model" }
}

$staging = Join-Path $cache ("publish-" + [guid]::NewGuid().ToString('N'))
dotnet publish src/WorKit.csproj -c Release -r win-x64 --self-contained --no-restore -o $staging -p:DebugType=None
if ($LASTEXITCODE) { throw 'Publish failed' }

$null = New-Item -ItemType Directory -Path "$destination\licenses" -Force
Get-ChildItem -LiteralPath $staging | Where-Object Extension -NotIn @('.lib','.pdb') |
    Copy-Item -Destination $destination -Recurse
Copy-Item -LiteralPath LICENSE,USAGE.md,THIRD-PARTY.md -Destination $destination
$null = New-Item -ItemType Directory -Path "$destination\docs"
Copy-Item -LiteralPath docs/toolbar-0.3.0.png,docs/ai-0.3.0.png,docs/prompt-0.3.0.png,docs/history-0.2.0.png,docs/text-0.2.0.png,
    docs/hotkeys-0.2.0.png,docs/preferences-0.2.0.png,docs/slots-0.2.0.png -Destination "$destination\docs"
Copy-Item -LiteralPath licenses/Apache-2.0.txt -Destination "$destination\licenses"
Copy-Item -Path licenses/llama*.txt -Destination "$destination\licenses"
$manifest = Get-Content "$PSScriptRoot\llama-b13494.sha256"
if (@(Get-ChildItem "$destination\inference" -Force -Recurse).Count -ne $manifest.Count) {
    throw 'Unexpected runtime contents.'
}
foreach ($line in $manifest) {
    $hash,$entry = $line -split '  '
    if ((Get-FileHash -LiteralPath "$destination\inference\$entry").Hash -ne $hash) {
        throw "Invalid AI runtime file: $entry"
    }
}

$frameworks = (Get-Content "$destination\WorKit.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
$runtime = ($frameworks | Where-Object name -eq 'Microsoft.NETCore.App').version
$desktop = ($frameworks | Where-Object name -eq 'Microsoft.WindowsDesktop.App').version
$onnx = (Get-Content src/packages.lock.json -Raw | ConvertFrom-Json).dependencies.'net10.0-windows7.0'.'Microsoft.ML.OnnxRuntime'.resolved
function Copy-Notice([string]$Package,[string]$Document,[string]$FileName) {
    Copy-Item -LiteralPath "$env:NUGET_PACKAGES\$Package\$Document" -Destination "$destination\licenses\$FileName.txt"
}
Copy-Notice "microsoft.netcore.app.runtime.win-x64\$runtime" LICENSE.TXT dotnet-license
Copy-Notice "microsoft.netcore.app.runtime.win-x64\$runtime" THIRD-PARTY-NOTICES.TXT dotnet-notices
Copy-Notice "microsoft.windowsdesktop.app.runtime.win-x64\$desktop" LICENSE desktop-license
Copy-Notice "microsoft.ml.onnxruntime\$onnx" LICENSE onnx-license
Copy-Notice "microsoft.ml.onnxruntime\$onnx" ThirdPartyNotices.txt onnx-notices
Copy-Notice "microsoft.ml.onnxruntime\$onnx" Privacy.md onnx-privacy
Copy-Notice "microsoft.ml.onnxruntime.managed\$onnx" LICENSE.txt onnx-managed-license
Copy-Notice "microsoft.ml.onnxruntime.managed\$onnx" ThirdPartyNotices.txt onnx-managed-notices
foreach ($file in 'WorKit.exe','coreclr.dll','hostfxr.dll','System.Windows.Forms.dll','onnxruntime.dll',
        'Microsoft.ML.OnnxRuntime.dll','models\det.onnx','models\rec.onnx') {
    if (!(Test-Path -LiteralPath "$destination\$file" -PathType Leaf)) { throw "Missing $file" }
}
$private = Get-ChildItem -LiteralPath $destination -Recurse -Force | Where-Object {
    $_.Name -in @('WorKit.data','WorKit.hotkey','WorKit.settings.json','vault.lock','demo-user') -or
    $_.Name -match 'WorKit\.Tests|^Desktop\.exe$' -or
    $_.Extension -in @('.dpapi','.clip','.thumb','.pending','.tmp','.log','.part','.gguf','.safetensors','.pdb')
}
if ($private) { throw 'Private data or temporary files in package.' }
[IO.Compression.ZipFile]::CreateFromDirectory($destination, $archive, [IO.Compression.CompressionLevel]::Optimal, $false)
Get-FileHash -LiteralPath $archive | Format-List
