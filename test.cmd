@echo off
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0" || exit /b 1
if not defined KA_TEST_SOURCE (
  echo Run build.cmd first. To rerun, set KA_TEST_SOURCE to the patched KA-src folder.
  exit /b 1
)
if not defined KA_TEST_OUT set "KA_TEST_OUT=%CD%\dist"
if not exist "%KA_TEST_OUT%\KA\KaMusic.Core.dll" exit /b 1
if not exist work\checks mkdir work\checks || exit /b 1
pushd work\checks || exit /b 1
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference = 'Stop'; $apps = @(Get-ChildItem -LiteralPath ($env:KA_TEST_OUT+'\App') -Filter '*.exe'); if ($apps.Count -ne 1) {exit 1}; $p = Start-Process -FilePath $apps[0].FullName -WindowStyle Hidden -ArgumentList '--offline-check' -WorkingDirectory $PWD.Path -Wait -PassThru; Get-Content -Encoding UTF8 ka-check.txt -Tail 5; exit $p.ExitCode"
if errorlevel 1 (popd & exit /b 1)
popd
dotnet run --project Tests\BridgeTests.csproj -c Release -p:UseSharedCompilation=false
exit /b %errorlevel%
