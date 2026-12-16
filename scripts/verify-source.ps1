#Requires -Version 7.4
[CmdletBinding()]
param([switch]$CreateArchive)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $top = git rev-parse --show-toplevel
    if ($LASTEXITCODE -or [IO.Path]::GetFullPath($top) -ne $PWD.Path) { throw 'Run this check in the project repository.' }
    $files = @(git -c core.quotepath=false ls-files --cached --others --exclude-standard | Sort-Object -Unique)
    if ($LASTEXITCODE -or !$files.Count) { throw 'Cannot identify source files.' }
    foreach ($private in 'oauth.json','client_secret_test.json','.env','state.db','key.dpapi','.local/private','artifacts/release/example.zip') {
        git check-ignore --quiet --no-index -- $private
        if ($LASTEXITCODE) { throw 'Missing ignore rule for a private or generated file.' }
    }
    . "$PSScriptRoot/private-data.ps1"
    $sensitive = New-PrivateDataPattern -LocalConfig (Join-Path $PWD 'oauth.json')
    foreach ($name in $files) {
        Assert-PublicSourcePath $name $sensitive
        $file = Get-Item -LiteralPath $name -Force
        if ($file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw "Linked source is not allowed in the export ($name)." }
        $inputFile = $file.OpenRead()
        try { Assert-PublicStream $inputFile $sensitive $name } finally { $inputFile.Dispose() }
        if ($name -match '\.(png|ico|webp)$') { continue }
        $text = [IO.File]::ReadAllText($file.FullName)
        if ($text.Contains([char]0)) { throw "Review $name privately before exporting." }
        if ($name -notlike '*.md') { continue }
        foreach ($link in [regex]::Matches($text, '(?:\]\(|(?:href|src|srcset)=")([^)"\s]+)')) {
            $target = $link.Groups[1].Value.Split('#')[0]
            if (!$target -or $target -match '^https?://') { continue }
            $absolute = [IO.Path]::GetFullPath($target, $file.DirectoryName)
            $relative = [IO.Path]::GetRelativePath($PWD.Path, $absolute).Replace('\','/')
            if ($relative -cnotin $files) { throw "Broken local link in $name to $relative." }
        }
    }
    Write-Host "Checked $($files.Count) source files, ignore rules and relative documentation links."
    if ($CreateArchive) {
        $directory = [IO.Directory]::CreateDirectory((Join-Path $PWD 'artifacts/source'))
        $target = Join-Path $directory.FullName 'CrossPlatformCloudSync-source.zip'
        $stage = Join-Path $directory.FullName ([IO.Path]::GetRandomFileName())
        $zip = [IO.Compression.ZipFile]::Open($stage, 'Create')
        try {
            foreach ($name in $files) {
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $PWD $name), $name, 'Optimal')
            }
        } finally { $zip.Dispose() }
        [IO.File]::Move($stage, $target, $true)
        Write-Host "Source export written to $target."
    }
} finally { Pop-Location }
