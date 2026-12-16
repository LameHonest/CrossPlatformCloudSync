#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/private-data.ps1"
$pattern = New-PrivateDataPattern
foreach ($encoding in [Text.Encoding]::UTF8, [Text.Encoding]::Unicode) {
    foreach ($fake in @(
        ('GOCSPX-' + 'x' * 22), ('ghp_' + 'y' * 36), ('AKIA' + 'Z' * 16),
        ('github_pat_' + 'k' * 80), ('glpat-' + 'u' * 28), ('npm_' + 'k' * 36), ('api_key=' + 'p' * 24),
        ('Authorization: Bearer ' + 'w' * 23), ('https://example:' + 'v' * 24 + '@invalid.test'),
        ('eyJ' + 'b' * 13 + '.eyJ' + 'e' * 15 + '.' + 't' * 21), ('-----BEGIN ' + 'PRIVATE KEY-----'),
        ('12345678-' + 'z' * 20 + '.apps.googleusercontent.com')
    )) {
        # Place the marker across the 1 MiB read boundary.
        $offset = (1MB - 4) / $encoding.GetByteCount(' ')
        $inputFile = [IO.MemoryStream]::new($encoding.GetBytes((' ' * $offset) + $fake))
        $detected = $false
        try { Assert-PublicStream $inputFile $pattern 'synthetic' }
        catch {
            if ($_.Exception.Message -ne 'Sensitive data detected in synthetic. No matching content is logged.') { throw }
            $detected = $true
        } finally { $inputFile.Dispose() }
        if (!$detected) { throw 'Synthetic credential missed.' }
    }
}
if ($pattern.IsMatch('AsiaPacificStandardTime') -or $pattern.IsMatch('xghp_' + 'x' * 400)) { throw 'Unexpected match.' }
Write-Host 'Synthetic secret detection and redaction checks passed.'

# Exercise a staged-only leak and a deleted leak in history using a disposable offline repository.
function Assert-ScanFails {
    param([string]$Root)
    try { & "$PSScriptRoot/verify-git.ps1" -Repository $Root }
    catch {
        if ($_.Exception.Message -notmatch '^Sensitive data detected in blob [a-f0-9]{12}\. No matching content is logged\.$') {
            throw 'Git check failed for an unexpected reason.'
        }
        return
    }
    throw 'A synthetic credential was missed by the Git check.'
}

$fixture = [IO.Directory]::CreateTempSubdirectory('cloudsync-privacy-')
try {
    $repo = $fixture.FullName
    $argsForGit = @('-C', $repo, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid',
        '-c', 'commit.gpgsign=false', '-c', "core.hooksPath=$repo/disabled-hooks")
    git @argsForGit init --quiet --initial-branch=main
    if ($LASTEXITCODE) { throw 'Fixture setup failed.' }
    $secret = 'synthetic' + [guid]::NewGuid().ToString('N')
    $config = @{ installed = @{ client_id='example-test-id'; client_secret=$secret } }
    $config | ConvertTo-Json | Set-Content -LiteralPath "$repo/oauth.json" -Encoding utf8NoBOM
    $note = Join-Path $repo 'example.txt'
    [IO.File]::WriteAllText($note, 'sample')
    git @argsForGit add -- example.txt
    & "$PSScriptRoot/verify-git.ps1" -Repository $repo
    [IO.File]::WriteAllText($note, [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($secret)))
    git @argsForGit add -- example.txt
    [IO.File]::WriteAllText($note, 'sample')
    Assert-ScanFails $repo
    git @argsForGit commit -q -m 'Synthetic fixture'
    if ($LASTEXITCODE) { throw 'Fixture commit failed.' }
    git @argsForGit add -- example.txt
    git @argsForGit commit -q -m 'Restore ordinary file'
    if ($LASTEXITCODE) { throw 'Fixture cleanup commit failed.' }
    Assert-ScanFails $repo
    Write-Host 'Staged-only and historical synthetic credential checks passed.'
} finally {
    if ($fixture.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        $fixture.Name.StartsWith('cloudsync-privacy-')) {
        $resolved = (Resolve-Path -LiteralPath $fixture.FullName).Path
        if ($resolved -ne $repo -or $fixture.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
            throw 'Unexpected fixture location.'
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
