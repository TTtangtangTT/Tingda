param(
    [Parameter(Mandatory = $true)][string]$AppDirectory,
    [switch]$Verify,
    [switch]$AppOnly,
    [string]$Guide
)
$ErrorActionPreference = 'Stop'
$assets = (Resolve-Path -LiteralPath $AppDirectory).Path
$project = Join-Path $PSScriptRoot 'Desk/EchoDesk.csproj'
$config = Join-Path $PSScriptRoot 'NuGet.Config'
$needed = @()
if (!$AppOnly) {
    $needed = @('speech/model.int8.onnx','speech/silero_vad.onnx','speech/tokens.txt','speech/sherpa-onnx-c-api.dll','speech/onnxruntime.dll','brain/EchoBrain.dll')
}
if ($Verify) { $needed += 'brain/Qwen3-4B-Instruct-2507-Q4_K_M.gguf' }
foreach ($file in $needed) {
    if (!(Test-Path -LiteralPath (Join-Path $assets $file) -PathType Leaf)) {
        throw "Missing $file. Point -AppDirectory at the complete application folder."
    }
}
if ($Verify -and $AppOnly) { throw 'Full tests need a copy of the models. Use only -Verify.' }
$destination = if ($Verify) { 'build/check' } elseif ($AppOnly) {'build/exe'} else { 'build/app' }
$out = Join-Path $PSScriptRoot $destination
if ([IO.Path]::GetFullPath($out).TrimEnd('\') -eq $assets.TrimEnd('\')) {
    throw 'Choose a separate source of model files.'
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot 'build/dotnet'
$env:MSBuildEnableWorkloadResolver = 'false'
$verifyFlag = $Verify.IsPresent.ToString().ToLowerInvariant()
$onlyFlag = $AppOnly.IsPresent.ToString().ToLowerInvariant()
dotnet publish $project -c Release --configfile $config -o $out "-p:AssetsDir=$assets" "-p:VerifyBuild=$verifyFlag" "-p:AppOnly=$onlyFlag" -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
$exe = Get-ChildItem -LiteralPath $out -Filter '*.exe' -File | Select-Object -First 1
if (!$exe) { throw 'Missing application.' }
Write-Output $exe.FullName
if ($Verify) {
    $test = Join-Path $PSScriptRoot ('build/checks/' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss'))
    New-Item -ItemType Directory -Path $test -Force | Out-Null
    if ($Guide) { $env:ECHODESK_PDF = (Resolve-Path -LiteralPath $Guide).Path }
    $env:ECHODESK_PREFS_DIR = Join-Path $test 'isolated-appearance'
    $process = Start-Process -FilePath $exe.FullName -ArgumentList '--verify', ('"' + $test + '"') -WindowStyle Hidden -PassThru -Wait
    Get-Content -LiteralPath (Join-Path $test 'verification.txt') -Encoding UTF8
    if ($process.ExitCode -ne 0) { throw 'Self-test failed.' }
}
