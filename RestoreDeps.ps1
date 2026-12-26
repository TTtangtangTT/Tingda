# Run from a checkout with Windows PowerShell 5.1 or PowerShell 7.
# -VerifyOnly reads the four final files without accessing the network.
[CmdletBinding()]
param([Alias('CheckOnly')][switch]$VerifyOnly)

Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'
$source = 'https://api.nuget.org/v3-flatcontainer'
$dependencies = @(
    @{
        Id = 'NAudio.Core'; Version = '2.2.1'
        Hash = '794645DBFD30E4880663D52D9D9224D55C301FA54228FF623C95D572C7887347'
    }
    @{
        Id = 'NAudio.Wasapi'; Version = '2.2.1'
        Hash = 'C8396B8DBAB86A2619EDFD9158BEAF18C21CB86677099B5594950FD8651B9D1A'
    }
    @{
        Id = 'PdfPig'; Version = '0.1.12'
        Hash = 'DCDF70B9A4ECA3B962DE9676341465F64B4595A0571B93089047921945B4E921'
    }
    @{
        Id = 'org.k2fsa.sherpa.onnx'; Version = '1.13.5'
        Hash = 'E254E6B92316AE5162A34EE9AEF48B49A7ED6312F0BCE0730B27A8CAD1EF8A5E'
        Member = 'lib/net8.0/sherpa-onnx.dll'
        MemberHash = '362F4E210201E2D70E652FA7678596078A074C47A95F3B8F145D76DCB776EAAC'
    }
)

function Test-PinnedFile([string]$Path, [string]$Hash) {
    return [IO.File]::Exists($Path) -and
        (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $Hash
}

$issues = @()
foreach ($dep in $dependencies) {
    $package = "$($dep.Id).$($dep.Version).nupkg"
    $extract = $dep.ContainsKey('Member')
    $relative = if ($extract) { 'managed/sherpa-onnx.dll' } else { "nuget/$package" }
    $expected = if ($extract) { $dep.MemberHash } else { $dep.Hash }
    $target = Join-Path $PSScriptRoot $relative
    if (Test-PinnedFile $target $expected) {
        Write-Output "OK $relative"
        continue
    }
    if (Test-Path -LiteralPath $target) {
        $issues += "Unexpected file at $relative. Check it and move it aside before restoring."
        continue
    }
    if ($VerifyOnly) {
        $issues += "Missing $relative"
        continue
    }

    $directory = [IO.Path]::GetDirectoryName($target)
    [void][IO.Directory]::CreateDirectory($directory)
    $tmp = Join-Path $directory ([Guid]::NewGuid().ToString('N') + '.tmp')
    $memberFile = "$tmp.dll"
    $url = "$source/$($dep.Id.ToLowerInvariant())/$($dep.Version)/$($package.ToLowerInvariant())"
    try {
        Write-Output "Downloading $package"
        # --disable must be first to ignore user curl configuration.
        curl.exe --disable --silent --show-error --fail --location --max-redirs 5 --proto '=https' --proto-redir '=https' --connect-timeout 15 --max-time 180 --retry 2 --output $tmp $url
        if ($LASTEXITCODE -ne 0) { throw "Download failed for $package (curl exit $LASTEXITCODE)." }
        if (!(Test-PinnedFile $tmp $dep.Hash)) { throw "SHA-256 mismatch for $package." }
        if ($extract) {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $archive = [IO.Compression.ZipFile]::OpenRead($tmp)
            try {
                $entry = $archive.GetEntry($dep.Member)
                if (!$entry) { throw "Missing $($dep.Member) in $package." }
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $memberFile)
            } finally { $archive.Dispose() }
            if (!(Test-PinnedFile $memberFile $expected)) { throw "SHA-256 mismatch for $relative." }
            [IO.File]::Move($memberFile, $target)
        } else {
            [IO.File]::Move($tmp, $target)
        }
        Write-Output "OK $relative"
    } finally {
        # Only remove temporary files owned by this invocation.
        [IO.File]::Delete($tmp)
        [IO.File]::Delete($memberFile)
    }
}
if ($issues.Count) { throw ($issues -join [Environment]::NewLine) }
Write-Output 'All 4 build dependencies passed SHA-256 verification.'
