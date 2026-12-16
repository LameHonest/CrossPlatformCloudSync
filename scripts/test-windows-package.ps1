#Requires -Version 7.4
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'A Windows desktop is required.' }
$zip = Join-Path $PSScriptRoot '../artifacts/release/CrossPlatformCloudSync-win-x64.zip'
$folder = [IO.Directory]::CreateTempSubdirectory('cloudsync-package-')
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $folder.FullName)
    if (Test-Path (Join-Path $folder.FullName 'oauth.json')) { throw 'Unexpected OAuth configuration.' }
    $app = Join-Path $folder.FullName 'CrossPlatformCloudSync.exe'
    $process = Start-Process -FilePath $app -WorkingDirectory $folder.FullName -ArgumentList '--smoke' -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(120000)) { throw 'Smoke test timed out.' }
    if ($process.ExitCode -ne 0) { throw "Smoke test exited with code $($process.ExitCode)." }
    Write-Host 'The Windows archive passed the isolated desktop smoke test.'
} finally {
    if ($folder.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        $folder.Name.StartsWith('cloudsync-package-') -and (!$process -or $process.HasExited)) {
        $folder.Delete($true)
    }
}
