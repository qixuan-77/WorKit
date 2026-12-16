$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root '.work'
$localSdk = Join-Path $cache 'dotnet'
if (Test-Path -LiteralPath "$localSdk\dotnet.exe") {
    $env:DOTNET_ROOT = $localSdk
    $env:PATH = "$localSdk;$env:PATH"
}
$env:DOTNET_CLI_HOME = "$cache\home"
$env:NUGET_PACKAGES = "$cache\packages"
$env:NUGET_HTTP_CACHE_PATH = "$cache\http"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$env:TEMP = $env:TMP = "$cache\temp"
$null = New-Item -ItemType Directory -Path $env:TEMP -Force
