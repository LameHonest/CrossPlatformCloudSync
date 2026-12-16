#requires -Version 7.4
# Run after publish.ps1. Build distributable archives without the local OAuth configuration.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../artifacts/CrossPlatformCloudSync')).Path
$release = [IO.Directory]::CreateDirectory((Join-Path $root '../release')).FullName
$stage = [IO.Directory]::CreateDirectory((Join-Path $release ([IO.Path]::GetRandomFileName()))).FullName
$checksums = Join-Path $release 'SHA256SUMS.txt'
$previous = @{}
if (Test-Path -LiteralPath $checksums) {
    foreach ($line in (Get-Content -LiteralPath $checksums)) {
        if ($line -match '^([0-9a-f]{64})\s+\*?(\S+)$') { $previous[$Matches[2]] = $Matches[1] }
    }
}
function New-CrossPlatformCloudSyncZip($files, $target) {
    $zip = [IO.Compression.ZipFile]::Open($target, 'Create')
    try {
        foreach ($file in $files) {
            $entry = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $file.Name, 'Fastest')
            if ($file.Name -in 'CrossPlatformCloudSync','createdump') { $entry.ExternalAttributes = [int]0x81ED0000 }
        }
    } finally { $zip.Dispose() }
    $zip = [IO.Compression.ZipFile]::OpenRead($target)
    try {
        if ($zip.Entries.Count -ne $files.Count) { throw 'Incomplete ZIP' }
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -notin $files.Name -or $entry.Name -eq 'oauth.json') { throw 'Unexpected file' }
            $stream = $entry.Open()
            try { $stream.CopyTo([IO.Stream]::Null) } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
}
function New-CrossPlatformCloudSyncTar($files, $target) {
    $output = [IO.File]::Create($target)
    $gzip = [IO.Compression.GZipStream]::new($output, [IO.Compression.CompressionLevel]::Fastest)
    $writer = [System.Formats.Tar.TarWriter]::new($gzip)
    try {
        foreach ($file in $files) {
            $entry = [System.Formats.Tar.PaxTarEntry]::new('RegularFile', ('CrossPlatformCloudSync/' + $file.Name))
            $entry.Mode = if ($file.Name -in 'CrossPlatformCloudSync','createdump') { 493 } else { 420 }
            $stream = $file.OpenRead()
            try {
                $entry.DataStream = $stream
                $writer.WriteEntry($entry)
            } finally { $stream.Dispose() }
        }
    } finally { $writer.Dispose(); $gzip.Dispose(); $output.Dispose() }
    $inputFile = [IO.File]::OpenRead($target)
    $gzip = [IO.Compression.GZipStream]::new($inputFile, [IO.Compression.CompressionMode]::Decompress)
    $reader = [System.Formats.Tar.TarReader]::new($gzip)
    $count = 0
    $executable = $false
    try {
        while ($null -ne ($entry = $reader.GetNextEntry())) {
            if ($entry.Name -notin @($files | ForEach-Object { "CrossPlatformCloudSync/$($_.Name)" }) -or $entry.Name -eq 'CrossPlatformCloudSync/oauth.json') { throw 'Unexpected file' }
            if ($entry.Name -eq 'CrossPlatformCloudSync/CrossPlatformCloudSync') { $executable = [int]$entry.Mode -eq 493 }
            $entry.DataStream.CopyTo([IO.Stream]::Null)
            $count++
        }
        if (!$executable -or $count -ne $files.Count) { throw 'Incomplete or non-executable Linux package' }
    } finally { $reader.Dispose(); $gzip.Dispose(); $inputFile.Dispose() }
}
foreach ($rid in 'win-x64','linux-x64','osx-x64','osx-arm64') {
    $app = if ($rid -eq 'win-x64') { 'CrossPlatformCloudSync.exe' } else { 'CrossPlatformCloudSync' }
    $assets = @($app,'CrossPlatformCloudSync.deps.json','CrossPlatformCloudSync.runtimeconfig.json','README.md','google.md','CrossPlatformCloudSync.png',
        'THIRD_PARTY_NOTICES.md','DOTNET-LICENSE.txt','DOTNET-NOTICES.txt')
    $assets += 'LICENSE', 'DEPENDENCY-LICENSES.txt'
    $files = @(Get-ChildItem -LiteralPath (Join-Path $root $rid) -File | Where-Object {
        $_.Name -in $assets -or $_.Name -in 'createdump','createdump.exe' -or $_.Extension -in '.dll','.so','.dylib'
    } | Sort-Object Name)
    if ($files | Where-Object { $_.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or $_.Name -match '^(oauth|client_secret|credentials|token)[_.-]' }) {
        throw 'Unsafe file in the archive inputs.'
    }
    foreach ($name in ($assets + @('CrossPlatformCloudSync.dll','CrossPlatformCloudSync.Infrastructure.dll','CrossPlatformCloudSync.Core.dll'))) {
        if ($name -notin $files.Name) { throw "$rid missing $name" }
    }
    New-CrossPlatformCloudSyncZip $files (Join-Path $stage "CrossPlatformCloudSync-$rid.zip")
    if ($rid -eq 'linux-x64') { New-CrossPlatformCloudSyncTar $files (Join-Path $stage 'CrossPlatformCloudSync-linux-x64.tar.gz') }
    Write-Output "Checked $rid archives"
}
$packages = Get-ChildItem -LiteralPath $stage -File
$hashes = foreach ($package in $packages) {
    $target = Join-Path $release $package.Name
    if ((Test-Path -LiteralPath $target) -and (Get-FileHash -LiteralPath $target).Hash -ne $previous[$package.Name]) {
        throw "Existing archive changed. New packages are in $stage."
    }
    (Get-FileHash -LiteralPath $package.FullName).Hash.ToLowerInvariant() + '  ' + $package.Name
}
foreach ($package in $packages) {
    [IO.File]::Move($package.FullName, (Join-Path $release $package.Name), $true)
}
Set-Content -LiteralPath $checksums -Value $hashes -Encoding ascii
[IO.Directory]::Delete($stage, $false)
