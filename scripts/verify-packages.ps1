#Requires -Version 7.4
[CmdletBinding()]
param(
    [string]$LocalConfig = (Join-Path $PSScriptRoot '../oauth.json'),
    [string]$Directory = (Join-Path $PSScriptRoot '../artifacts/release')
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Directory).Path
. "$PSScriptRoot/private-data.ps1"
$pattern = New-PrivateDataPattern -LocalConfig $LocalConfig
$app = 'CrossPlatformCloudSync'
$expected = @('win-x64','linux-x64','osx-arm64','osx-x64') | ForEach-Object { "$app-$_.zip" }
$expected += "$app-linux-x64.tar.gz"
$inventory = @(Get-ChildItem -Force -LiteralPath $root)
if ($inventory.Count -ne $expected.Count + 1 -or ($inventory | Where-Object {
    $_.PSIsContainer -or $_.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or $_.Name -cnotin ($expected + 'SHA256SUMS.txt')
})) { throw 'Unexpected release directory contents.' }
$lines = @(Get-Content -LiteralPath (Join-Path $root 'SHA256SUMS.txt'))
if ($lines.Count -ne $expected.Count) { throw 'Invalid checksum inventory.' }
$seen = @()
$forbidden = '[/\\]|(^oauth|client_secret|\.dpapi$|\.db$|\.pdb$|^token|^credentials|\.pem$|\.key$)'
foreach ($line in $lines) {
    if ($line -notmatch '^([0-9a-f]{64})  ([\w.-]+)$') { throw 'Unexpected checksum line.' }
    $hash = $Matches[1]
    $name = $Matches[2]
    if ($name -cnotin $expected -or $name -in $seen) { throw 'Unexpected or duplicate package.' }
    $seen += $name
    $path = Join-Path $root $name
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash) { throw "Checksum mismatch for $name." }
    $launcher = if ($name -like '*-win-x64.zip') { "$app.exe" } else { $app }
    if ($name.EndsWith('.zip')) {
        $zip = [IO.Compression.ZipFile]::OpenRead($path)
        try {
            $members = @($zip.Entries.FullName)
            foreach ($entry in $zip.Entries) {
                $stream = $entry.Open()
                try { Assert-PublicStream $stream $pattern $entry.Name } finally { $stream.Dispose() }
            }
            if ($launcher -eq $app -and (($zip.GetEntry($app).ExternalAttributes -shr 16) -band 73) -ne 73) {
                throw "Missing execute bits in $name."
            }
        } finally { $zip.Dispose() }
    } else {
        $inputFile = [IO.File]::OpenRead($path)
        $gzip = [IO.Compression.GZipStream]::new($inputFile, [IO.Compression.CompressionMode]::Decompress)
        $reader = [System.Formats.Tar.TarReader]::new($gzip)
        try {
            $members = @(while ($null -ne ($file = $reader.GetNextEntry())) {
                if (!$file.Name.StartsWith("$app/") -or $file.EntryType -ne 'RegularFile') { throw 'Unsafe tar entry.' }
                $leaf = $file.Name.Substring($app.Length + 1)
                if ($file.DataStream) { Assert-PublicStream $file.DataStream $pattern $leaf }
                if ($leaf -eq $launcher -and [int]$file.Mode -ne 493) { throw 'Expected executable mode 0755.' }
                $leaf
            })
        } finally { $reader.Dispose(); $gzip.Dispose(); $inputFile.Dispose() }
    }
    $allowed = @($launcher, "$app.deps.json", "$app.runtimeconfig.json", "$app.png", 'README.md', 'google.md',
        'LICENSE','DEPENDENCY-LICENSES.txt','DOTNET-LICENSE.txt','DOTNET-NOTICES.txt','THIRD_PARTY_NOTICES.md','createdump','createdump.exe')
    if (($members | Where-Object {
        $_ -match $forbidden -or $_ -in '.', '..' -or
        ($_ -cnotin $allowed -and $_ -cnotmatch '^[A-Za-z0-9_+.-]+\.(dll|so|dylib)$')
    }) -or
        ($members | Sort-Object -Unique).Count -ne $members.Count) { throw "Review the contents of $name." }
    foreach ($required in $launcher, "$app.dll", "$app.Infrastructure.dll", "$app.Core.dll", 'README.md',
        'google.md','LICENSE','DEPENDENCY-LICENSES.txt','DOTNET-LICENSE.txt','DOTNET-NOTICES.txt','THIRD_PARTY_NOTICES.md') {
        if ($required -cnotin $members) { throw "Missing $required in $name." }
    }
    Write-Host "Verified SHA-256 and $($members.Count) entries in $name."
}
