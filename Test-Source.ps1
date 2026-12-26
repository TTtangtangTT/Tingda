# Offline build and five source-only checks. Does not launch the desktop app.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$projects = @(
    'app-picker-test/AppPickerTest.csproj'
    'continuation-test/ContinuationTest.csproj'
    'capture-test/CaptureTest.csproj'
    'import-test/ImportTest.csproj'
    'index-test/IndexTest.csproj'
)
$saved = @{}
foreach ($name in 'DOTNET_CLI_TELEMETRY_OPTOUT','DOTNET_NOLOGO','DOTNET_ADD_GLOBAL_TOOLS_TO_PATH',
    'DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE','DOTNET_CLI_HOME','MSBuildEnableWorkloadResolver','NUGET_PACKAGES') {
    $saved[$name] = [Environment]::GetEnvironmentVariable($name)
}
Push-Location -LiteralPath $PSScriptRoot
try {
    & ./RestoreDeps.ps1 -VerifyOnly
    $env:NUGET_PACKAGES = Join-Path $PSScriptRoot 'build/source-packages'
    & ./Build.ps1 -AppDirectory . -AppOnly
    $config = Join-Path $PSScriptRoot 'NuGet.Config'
    foreach ($project in $projects) {
        Write-Output "Checking $project"
        dotnet run -c Release --project $project "-p:RestoreConfigFile=$config" -p:NuGetAudit=false -p:UseSharedCompilation=false
        if ($LASTEXITCODE -ne 0) { throw "Failed: $project (exit $LASTEXITCODE)" }
    }
    Write-Output 'PASS AppOnly build and 5 offline source tests.'
}
finally {
    Pop-Location
    foreach ($entry in $saved.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($entry.Key, $entry.Value)
    }
}
