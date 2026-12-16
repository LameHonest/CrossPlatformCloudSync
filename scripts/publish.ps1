#Requires -Version 7.4
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'linux-x64', 'osx-x64', 'osx-arm64')]
    [string[]]$Platforms = @('win-x64', 'linux-x64', 'osx-x64', 'osx-arm64'),
    [string]$OfflineConfig,
    [string]$CrossRuntimeVersion
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $project = 'src/CrossPlatformCloudSync.Desktop/CrossPlatformCloudSync.Desktop.csproj'
    $app = 'CrossPlatformCloudSync'
    $restore = @('restore', "$app.slnx", '--locked-mode')
    if ($OfflineConfig) {
        $config = (Resolve-Path -LiteralPath $OfflineConfig).Path
        $restore += @('--configfile', $config)
    }
    dotnet @restore
    if ($LASTEXITCODE) { throw 'Locked solution restore failed.' }

    $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else {
        ((dotnet nuget locals global-packages --list --force-english-output) -replace '^[^:]+:\s*', '').Trim()
    }

    foreach ($rid in $Platforms) {
        $extra = @("-p:NuGetLockFilePath=obj/publish-$rid.lock.json", '-p:DebugType=None', '-p:DebugSymbols=false')
        if ($OfflineConfig) { $extra += "-p:RestoreConfigFile=$config" }
        if ($CrossRuntimeVersion -and $rid -ne 'win-x64') {
            $extra += "-p:RuntimeFrameworkVersion=$CrossRuntimeVersion"
        }

        $output = Join-Path $PWD "artifacts/$app/$rid"
        dotnet publish $project -c Release -r $rid --self-contained true -o $output @extra
        if ($LASTEXITCODE) { throw "Publish failed on $rid." }

        & "$PSScriptRoot/dependency-notices.ps1" -Packages $packages -Output $output
        $launcher = if ($rid -eq 'win-x64') { "$app.exe" } else { $app }
        foreach ($name in $launcher, "$app.dll", "$app.Infrastructure.dll", "$app.Core.dll", 'google.md', 'README.md', 'THIRD_PARTY_NOTICES.md', 'LICENSE', 'DEPENDENCY-LICENSES.txt') {
            if (!(Test-Path -LiteralPath (Join-Path $output $name))) { throw "Missing $name on $rid." }
        }
        $configCopy = Join-Path $output 'oauth.json'
        if (Test-Path -LiteralPath 'oauth.json') {
            if (!(Test-Path -LiteralPath $configCopy) -or
                (Get-FileHash -LiteralPath $configCopy).Hash -ne (Get-FileHash -LiteralPath 'oauth.json').Hash) {
                throw "Local configuration mismatch on $rid."
            }
        } elseif (Test-Path -LiteralPath $configCopy) {
            throw "Unexpected previous configuration in $rid output. Use a clean destination."
        }

        $deps = Get-Content (Join-Path $output "$app.deps.json") -Raw | ConvertFrom-Json -AsHashtable
        $pack = @($deps.libraries.Keys | Where-Object { $_ -like "runtimepack.Microsoft.NETCore.App.Runtime.$rid/*" })
        if ($pack.Count -ne 1) { throw "Cannot identify the bundled .NET runtime on $rid." }
        $version = $pack[0].Split('/')[-1]
        $runtime = Join-Path $packages "microsoft.netcore.app.runtime.$rid/$version"
        Copy-Item -LiteralPath (Join-Path $runtime 'LICENSE.TXT') -Destination (Join-Path $output 'DOTNET-LICENSE.txt')
        Copy-Item -LiteralPath (Join-Path $runtime 'THIRD-PARTY-NOTICES.TXT') -Destination (Join-Path $output 'DOTNET-NOTICES.txt')
        Write-Host "Verified $rid with .NET $version."
    }
} finally { Pop-Location }
