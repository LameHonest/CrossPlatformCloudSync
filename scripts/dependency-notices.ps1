#Requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Packages, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$lock = Get-Content -LiteralPath "$root/src/CrossPlatformCloudSync.Desktop/packages.lock.json" -Raw | ConvertFrom-Json -AsHashtable
$sections = [ordered]@{}
foreach ($entry in $lock.dependencies.'net10.0'.GetEnumerator()) {
    if ($entry.Value.type -eq 'Project') { continue }
    $name = $entry.Key.ToLowerInvariant()
    $dir = Join-Path $Packages "$name/$($entry.Value.resolved)"
    $meta = ([xml](Get-Content -LiteralPath "$dir/$name.nuspec" -Raw)).package.metadata
    $label = "$($entry.Key) $($entry.Value.resolved)"
    $attribution = "$label - $($meta.copyright)"
    $files = @(Get-ChildItem -LiteralPath $dir -File | Where-Object Name -Match '^(license|third-party-notices)(\.txt)?$')
    foreach ($file in $files) {
        $content = [IO.File]::ReadAllText($file.FullName).Trim()
        $sections[$content] += @($attribution)
    }
    if ($files.Name -match '^license') { continue }
    $terms = switch ($meta.license.InnerText) {
        'MIT' { (Get-Content -LiteralPath "$root/docs/MIT.txt" -Raw).Trim() }
        'Apache-2.0' { (Get-Content -LiteralPath "$root/docs/Apache-2.0.txt" -Raw).Trim() }
        default { throw "Missing license for $label" }
    }
    if (!$terms) { throw "Empty terms for $label" }
    $sections[$terms] += @($attribution)
}
$file = Join-Path $Output 'DEPENDENCY-LICENSES.txt'
$lines = foreach ($section in $sections.GetEnumerator()) {
    $section.Value
    ''
    $section.Key
    ''
    ('-' * 72)
    ''
}
Set-Content -LiteralPath $file -Value $lines -Encoding utf8NoBOM
