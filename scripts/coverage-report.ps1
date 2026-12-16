#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Json,
    [Parameter(Mandatory)][string]$Cobertura,
    [Parameter(Mandatory)][string]$TestResults,
    [Parameter(Mandatory)][string]$Output,
    [string[]]$AdditionalResults,
    [switch]$OpenReport,
    [switch]$ReportOnly
)
$ErrorActionPreference = 'Stop'

function Format-CoverageRate([int]$Hit, [int]$Total) {
    if (!$Total) { return '—' }
    if ($Hit -eq $Total) { return '100%' }
    return [math]::Min(99.99, [math]::Round($Hit * 100.0 / $Total, 2)).ToString('0.00', [cultureinfo]::InvariantCulture) + '%'
}
function Get-CoverageTotals($Name, $Rows) {
    $values = [ordered]@{Name=$Name}
    foreach ($key in 'LinesHit','Lines','BranchesHit','Branches') {
        $values[$key] = [int]($Rows | Measure-Object -Sum -Property $key).Sum
    }
    $values.LineRate = Format-CoverageRate $values.LinesHit $values.Lines
    $values.BranchRate = Format-CoverageRate $values.BranchesHit $values.Branches
    return [pscustomobject]$values
}
function Format-LineRanges($Numbers) {
    $numbers = @($Numbers | Sort-Object -Unique)
    $ranges = for ($i=0; $i -lt $numbers.Count; $i++) {
        $start = $numbers[$i]
        while ($i+1 -lt $numbers.Count -and $numbers[$i+1] -eq $numbers[$i]+1) { $i++ }
        if ($start -eq $numbers[$i]) { "$start" } else { "$start–$($numbers[$i])" }
    }
    return ($ranges -join ', ')
}
function Format-CoverageRow($Row) {
    $label = [Net.WebUtility]::HtmlEncode($Row.Name)
    return "<tr><td>$label</td><td>$($Row.LineRate)</td><td>$($Row.LinesHit) / $($Row.Lines)</td><td>$($Row.BranchRate)</td><td>$($Row.BranchesHit) / $($Row.Branches)</td></tr>"
}

# Compare full point identities across builds before combining hits. Never average rates.
function Merge-Points($Base, $Extra) {
    function Get-Points($Data) {
        $map = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
        foreach ($module in $Data.Keys) {
            foreach ($file in $Data[$module].Keys) {
                $relative = (($file -split '[/\\]')[-2..-1] -join '/')
                foreach ($class in $Data[$module][$file].GetEnumerator()) {
                    foreach ($method in $class.Value.GetEnumerator()) {
                        $prefix = "$module|$relative|$($class.Key)|$($method.Key)"
                        foreach ($line in $method.Value.Lines.Keys) {
                            $map.Add("$prefix|L$line", @{ Target=$method.Value.Lines; Key=$line })
                        }
                        foreach ($point in $method.Value.Branches) {
                            $id = "$prefix|B$($point.Line)|$($point.Offset)|$($point.EndOffset)|$($point.Ordinal)|$($point.Path)"
                            $map.Add($id, @{ Target=$point; Key='Hits' })
                        }
                    }
                }
            }
        }
        return $map
    }
    $basePoints = Get-Points $Base
    $otherPoints = Get-Points $Extra
    if ($basePoints.Count -ne $otherPoints.Count) { throw 'Incompatible build sizes.' }
    foreach ($pair in $basePoints.GetEnumerator()) {
        $other = $otherPoints[$pair.Key]
        if (!$other) { throw "Incompatible build point $($pair.Key)" }
        $pair.Value.Target[$pair.Value.Key] += $other.Target[$other.Key]
    }
}
$results = ([xml](Get-Content -Raw -LiteralPath $TestResults)).TestRun.ResultSummary.Counters
if ([int]$results.passed -le 0 -or [int]$results.failed -or [int]$results.error) { throw 'No successful test run.' }
$stats = [ordered]@{ Passed=[int]$results.passed; Skipped=([int]$results.total-[int]$results.executed); Total=[int]$results.total }
$coverage = Get-Content -Raw -LiteralPath $Json | ConvertFrom-Json -AsHashtable -Depth 100
$xml = ([xml](Get-Content -Raw -LiteralPath $Cobertura)).coverage
foreach ($folder in $AdditionalResults) {
    $other = ([xml](Get-Content -Raw -LiteralPath (Join-Path $folder 'tests.trx'))).TestRun.ResultSummary.Counters
    if ([int]$other.passed -le 0 -or [int]$other.failed -or [int]$other.error) { throw 'Invalid platform test result.' }
    $stats.Passed += [int]$other.passed
    $stats.Skipped += [int]$other.total-[int]$other.executed
    $stats.Total += [int]$other.total
    Merge-Points $coverage (Get-Content -LiteralPath (Join-Path $folder 'coverage.json') -Raw | ConvertFrom-Json -AsHashtable -Depth 100)
}
$required = 'CrossPlatformCloudSync.Core.dll','CrossPlatformCloudSync.Infrastructure.dll','CrossPlatformCloudSync.dll'
if (Compare-Object $required @($coverage.Keys)) { throw 'Unexpected coverage scope. Check the production assemblies.' }
# Keep each method's points. Several condition records may share a source line.
$details = foreach ($module in $required) {
    $name = [IO.Path]::GetFileNameWithoutExtension($module)
    foreach ($path in $coverage[$module].Keys | Sort-Object) {
        $methods = @(foreach ($class in $coverage[$module][$path].Values) { $class.Values })
        $lines = @(foreach ($method in $methods) { $method.Lines.GetEnumerator() })
        $branches = @(foreach ($method in $methods) { $method.Branches })
        $miss = @($lines | Where-Object Value -eq 0)
        $partial = @($branches | Where-Object Hits -eq 0)
        [pscustomobject]@{
            Module=$name
            Name=($path -split '[/\\]')[-1]
            LinesHit=$lines.Count-$miss.Count
            Lines=$lines.Count
            BranchesHit=$branches.Count-$partial.Count
            Branches=$branches.Count
            LineRate=Format-CoverageRate ($lines.Count-$miss.Count) $lines.Count
            BranchRate=Format-CoverageRate ($branches.Count-$partial.Count) $branches.Count
            MissingLines=Format-LineRanges @($miss | ForEach-Object { [int]$_.Key })
            MissingBranchesAt=Format-LineRanges @($partial | ForEach-Object { [int]$_.Line })
        }
    }
}
$modules = foreach ($module in $required) {
    $name = [IO.Path]::GetFileNameWithoutExtension($module)
    $row = Get-CoverageTotals $name @($details | Where-Object Module -eq $name)
    if (!$row.Lines -or !$row.Branches) { throw "Missing coverage for $name" }
    $row
}
$total = Get-CoverageTotals 'Whole application' $modules
if ($total.Lines -ne [int]$xml.'lines-valid' -or $total.Branches -ne [int]$xml.'branches-valid' -or
    (!$AdditionalResults -and ($total.LinesHit -ne [int]$xml.'lines-covered' -or $total.BranchesHit -ne [int]$xml.'branches-covered'))) {
    throw 'Coverlet JSON and Cobertura disagree. Do not publish this measurement.'
}
$complete = $total.LinesHit -eq $total.Lines -and $total.BranchesHit -eq $total.Branches
$time = [DateTimeOffset]::UtcNow.ToString('u')
$report = [ordered]@{ Timestamp=$time; Tests=$stats; Target=100; TargetMet=$complete; Total=$total; Modules=$modules; Files=$details }
[IO.Directory]::CreateDirectory($Output) | Out-Null
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $Output 'summary.json') -Encoding utf8NoBOM
$links = ''
if (!$AdditionalResults) {
    Copy-Item -LiteralPath $Cobertura -Destination (Join-Path $Output 'coverage.cobertura.xml') -Force
    Copy-Item -LiteralPath $Json -Destination (Join-Path $Output 'coverage.json') -Force
    Copy-Item -LiteralPath $TestResults -Destination (Join-Path $Output 'tests.trx') -Force
    $links = ' &nbsp; <a href="coverage.cobertura.xml">Cobertura</a> &nbsp; <a href="tests.trx">Test results</a>'
}
$testLabel = if ($AdditionalResults) { 'Test runs passed across platforms' } else { 'Tests passed' }
$rows = foreach ($m in $modules) {
    Format-CoverageRow $m
    foreach ($f in $details | Where-Object Module -eq $m.Name) {
        '<tbody class="file">'
        Format-CoverageRow $f
        if ($f.MissingLines -or $f.MissingBranchesAt) {
            '<tr><td colspan="5"><details><summary>Uncovered source locations</summary>'
            if ($f.MissingLines) { "<p>Lines &nbsp; $($f.MissingLines)</p>" }
            if ($f.MissingBranchesAt) { "<p>Branches on lines &nbsp; $($f.MissingBranchesAt)</p>" }
            '</details></td></tr>'
        }
        '</tbody>'
    }
}
$verdict = if ($complete) { 'Target met' } else { 'Target missed' }
@"
<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Cross Platform Cloud Sync · Test coverage</title>
<style>
body{background:#10151f;color:#eaf1fc;margin:0 auto;padding:4vw;max-width:960px;font:16px/1.5 'Segoe UI',sans-serif}
header{color:#62e1ce;font-weight:650}h1{font-size:clamp(26px,4vw,40px);margin:16px 0 6px}p{color:#b4c4d7}
article{display:flex;gap:14px;flex-wrap:wrap;margin:28px 0}section{background:#1b2636;flex:1;padding:20px;border-radius:14px}
strong{font-size:31px;display:block}main{overflow-x:auto}table{width:100%;border-collapse:collapse;font-variant-numeric:tabular-nums}
td,th{text-align:right;padding:10px 12px;white-space:nowrap}td:first-child,th:first-child{text-align:left}
tbody:not(.file){background:#243247;font-weight:650}.file{border-bottom:1px solid #273449}summary{color:#62e1ce;cursor:pointer}
details{white-space:normal;font-size:14px;max-width:90vw}a{color:#62e1ce}td[colspan]{padding-top:0}
</style>
<header>Cross Platform Cloud Sync &nbsp; / &nbsp; Release &nbsp; / &nbsp; $time</header>
<h1>Test coverage</h1><p>$verdict · The target is 100% of lines and branches in all three assemblies.</p>
<article>
<section>$testLabel<strong>$($stats.Passed)</strong>$($stats.Skipped) skipped</section>
<section>Lines<strong>$($total.LineRate)</strong>$($total.Lines - $total.LinesHit) missed</section>
<section>Branches<strong>$($total.BranchRate)</strong>$($total.Branches - $total.BranchesHit) missed</section>
</article>
<main><table><thead><tr><th>Source</th><th>Lines</th><th>Hit / total</th><th>Branches</th><th>Hit / total</th></tr></thead>
$(Format-CoverageRow $total)
$($rows -join [Environment]::NewLine)
</table></main>
<p>Expand a file to see source line numbers. Several branches can share one line.</p>
<p><a href="summary.json">JSON summary</a>$links</p>
</html>
"@ | Set-Content -LiteralPath (Join-Path $Output 'index.html') -Encoding utf8NoBOM
@($modules; $total) | Format-Table -AutoSize | Out-Host
Write-Host "$verdict. Report at $(Join-Path $Output 'index.html')"
if ($OpenReport) { Invoke-Item -LiteralPath (Join-Path $Output 'index.html') }
$core = $modules | Where-Object Name -eq 'CrossPlatformCloudSync.Core'
if ($core.LinesHit -ne $core.Lines -or $core.BranchesHit -ne $core.Branches) { throw 'Core coverage below 100%.' }
if (!$complete -and !$ReportOnly) { throw 'Whole-application line or branch coverage below 100%.' }
