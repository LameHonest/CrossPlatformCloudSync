@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "result=1"
if exist ".local\appdata\NuGet\NuGet.Config" (
  pwsh.exe -NoProfile -File ".\scripts\coverage.ps1" -OfflineConfig ".local\appdata\NuGet\NuGet.Config" -OpenReport
) else (
  pwsh.exe -NoProfile -File ".\scripts\coverage.ps1" -OpenReport
)
set "result=%errorlevel%"
echo.
if not "%result%"=="0" echo Verification did not meet all requirements. See the output above.
popd
pause
exit /b %result%
