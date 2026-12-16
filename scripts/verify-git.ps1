#Requires -Version 7.4
[CmdletBinding()]
param([string]$Repository = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/private-data.ps1"
Push-Location -LiteralPath $Repository
try {
    $pattern = New-PrivateDataPattern -LocalConfig (Join-Path $PWD 'oauth.json')
    $top = git rev-parse --show-toplevel
    if ($LASTEXITCODE -or [IO.Path]::GetFullPath($top) -ne $PWD.Path) { throw 'Expected a repository root.' }
    $shallow = git rev-parse --is-shallow-repository
    if ($LASTEXITCODE -or $shallow -ne 'false') { throw 'Full history is required.' }

    # Scan the index independently. A working file can differ from what will be committed.
    $objects = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $index = @(git -c core.quotepath=false ls-files --stage)
    if ($LASTEXITCODE) { throw 'Cannot read the Git index.' }
    foreach ($row in $index) {
        if ($row -cnotmatch '^100(?:644|755) ([0-9a-f]{40,64}) 0\t(.+)$') { throw 'Unexpected index entry or unresolved conflict.' }
        [void]$objects.Add($Matches[1])
        Assert-PublicSourcePath $Matches[2] $pattern
    }
    $history = @(git --no-replace-objects rev-list --objects --all --no-object-names)
    if ($LASTEXITCODE) { throw 'Cannot enumerate Git objects.' }
    foreach ($id in $history) {
        if ($id -cnotmatch '^[0-9a-f]{40,64}$') { throw 'Unexpected object identifier.' }
        [void]$objects.Add($id)
    }
    if (!$objects.Count) { throw 'No staged files or commits to scan.' }

    # Read binary objects in one local Git process. Never send object contents to the console.
    $start = [Diagnostics.ProcessStartInfo]::new('git', '--no-replace-objects cat-file --batch')
    $start.WorkingDirectory = $PWD.Path
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.Environment['GIT_NO_LAZY_FETCH'] = '1'
    $gitProcess = [Diagnostics.Process]::Start($start)
    $reader = [IO.BinaryReader]::new($gitProcess.StandardOutput.BaseStream)
    $commits = 0
    try {
        $gitProcess.StandardInput.NewLine = [string][char]10
        foreach ($id in $objects) {
            $gitProcess.StandardInput.WriteLine($id)
            $gitProcess.StandardInput.Flush()
            $header = ''
            while (($byte = $reader.ReadByte()) -ne 10) {
                if ($header.Length -gt 120) { throw 'Invalid Git response.' }
                $header += [char]$byte
            }
            if ($header -cnotmatch "^$id (blob|commit|tag|tree) ([0-9]+)$") { throw 'Incomplete Git object response.' }
            $type = $Matches[1]
            $size = [long]$Matches[2]
            if ($size -gt 100MB) { throw 'Oversized Git object. Review locally.' }
            $bytes = $reader.ReadBytes([int]$size)
            if ($bytes.Length -ne $size -or $reader.ReadByte() -ne 10) { throw 'Truncated object.' }
            if ($type -eq 'tree') {
                # Each tree entry ends with a NUL and a raw SHA-1 or SHA-256 digest.
                $offset = 0
                while ($offset -lt $size) {
                    $end = [Array]::IndexOf($bytes, [byte]0, $offset)
                    if ($end -lt 0) { throw 'Invalid tree.' }
                    $entry = [Text.Encoding]::UTF8.GetString($bytes, $offset, $end - $offset)
                    if ($entry -notmatch '^(40000|100644|100755) (.+)$') { throw 'Unsupported historical entry.' }
                    $name = $Matches[2]
                    if ($Matches[1] -eq '40000') { $name += '/' }
                    Assert-PublicSourcePath $name $pattern
                    $offset = $end + 1 + $id.Length / 2
                }
                if ($offset -ne $size) { throw 'Incomplete Git tree.' }
            } else {
                if ($type -eq 'commit') { $commits++ }
                $memory = [IO.MemoryStream]::new($bytes, $false)
                try { Assert-PublicStream $memory $pattern "$type $($id.Substring(0,12))" }
                finally { $memory.Dispose() }
            }
        }
        $gitProcess.StandardInput.Close()
        if (!$gitProcess.WaitForExit(10000) -or $gitProcess.ExitCode) { throw 'Git object scan failed.' }
    } finally {
        $gitProcess.StandardInput.Dispose()
        $reader.Dispose()
        $gitProcess.Dispose()
    }
    Write-Host "Checked $($index.Count) index entries and $commits reachable commits across $($objects.Count) distinct Git objects."
} finally { Pop-Location }
