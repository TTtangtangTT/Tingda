param(
    [Parameter(Mandatory=$true)][string]$AppDirectory,
    [string]$BuildDirectory = (Join-Path ([IO.Path]::GetTempPath()) ("EchoDeskTest-" + [Guid]::NewGuid().ToString("N")))
)
$ErrorActionPreference = 'Stop'
$app = (Resolve-Path -LiteralPath $AppDirectory).Path
if (!(Test-Path -LiteralPath (Join-Path $app 'brain/EchoBrain.dll'))) { throw 'Missing brain/EchoBrain.dll' }
$project = Join-Path $PSScriptRoot 'LocalBrainTests.csproj'
$output = Join-Path $BuildDirectory 'run'
dotnet build $project --configuration Release --artifacts-path $BuildDirectory -o $output --disable-build-servers
if ($LASTEXITCODE -ne 0) { throw 'Unable to compile LocalBrainTests' }
dotnet (Join-Path $output 'LocalBrainTests.dll') $app
if ($LASTEXITCODE -ne 0) { throw 'LocalBrainTests failed' }
