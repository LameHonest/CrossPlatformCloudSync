#Requires -Version 7.2
[CmdletBinding()]
param(
    [string]$OfflineConfig,
    [switch]$OpenReport,
    [switch]$ReportOnly
)

$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
$previous = @{}
try {
    if ($OfflineConfig) {
        # Keep an offline restore independent of the user's private NuGet configuration.
        $local = Join-Path $PWD '.local'
        $isolated = @{ DOTNET_CLI_HOME=$local; DOTNET_NOLOGO='1'; DOTNET_CLI_TELEMETRY_OPTOUT='1' }
        if ($IsWindows) { $isolated.APPDATA = Join-Path $local 'appdata' }
        if (!$env:NUGET_PACKAGES) { $isolated.NUGET_PACKAGES = Join-Path $HOME '.nuget/packages' }
        foreach ($key in $isolated.Keys) {
            $previous[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key, $isolated[$key])
        }
    }
    $restore = @('restore', 'CrossPlatformCloudSync.slnx', '--locked-mode')
    if ($OfflineConfig) { $restore += @('--configfile', (Resolve-Path -LiteralPath $OfflineConfig).Path) }
    dotnet @restore
    if ($LASTEXITCODE) { throw 'Locked restore failed.' }
    dotnet build CrossPlatformCloudSync.slnx -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Build failed.' }
    if (Test-Path tests/CrossPlatformCloudSync.Tests/bin/Release/net10.0/oauth.json) {
        throw 'Unexpected OAuth file in the test host. Check the test output before running.'
    }

    $output = Join-Path $PWD 'artifacts/coverage'
    $run = Join-Path $output ('runs/' + [guid]::NewGuid().ToString('N'))
    dotnet test tests/CrossPlatformCloudSync.Tests/CrossPlatformCloudSync.Tests.csproj -c Release --no-build --no-restore `
        --settings tests/CrossPlatformCloudSync.Tests/coverage.runsettings --collect 'XPlat Code Coverage' `
        --results-directory $run --logger 'trx;LogFileName=tests.trx'
    if ($LASTEXITCODE) { throw "Tests failed. See $run" }
    $files = @(Get-ChildItem -LiteralPath $run -Filter coverage.cobertura.xml -Depth 1 -File)
    if ($files.Count -ne 1) { throw 'Expected exactly one new Cobertura result.' }
    $json = Join-Path $files[0].DirectoryName 'coverage.json'
    $trx = Join-Path $run 'tests.trx'
    & "$PSScriptRoot/coverage-report.ps1" -Json $json -Cobertura $files[0].FullName -TestResults $trx -Output $output -ReportOnly:$ReportOnly -OpenReport:$OpenReport
} finally {
    foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
    Pop-Location
}
