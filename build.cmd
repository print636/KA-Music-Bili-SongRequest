@echo off
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0" || exit /b 1
if exist dist (
  echo [STOP] dist already exists. Rename it first. No files were replaced.
  goto fail
)
for %%T in (dotnet git curl.exe tar.exe powershell.exe) do (
  where %%T >nul 2>&1 || (echo Missing: %%T & goto fail)
)
dotnet --list-sdks | findstr /b "10\." >nul || (echo Install .NET 10 SDK x64 first. & goto fail)
set "REV=ec67943fe02da440422eeed5a34842a659a4bb72"
set "HASH=B659B30D6B632E883F6C430FB77868EF9F9DF3B77F2E54967E28356640A2C821"
set "TMPDIR=%CD%\work\temp"
set "TEMP=%TMPDIR%"
set "TMP=%TMPDIR%"
if not exist work\temp mkdir work\temp || goto fail
set "JOB=%CD%\work\job-%RANDOM%-%RANDOM%"
if exist "%JOB%" goto fail
mkdir "%JOB%\KA-src" || goto fail
set "KASRC=%JOB%\KA-src"
echo [1/4] Fetching KA Music 5.2.11 sources...
if not exist work\KA.zip (
  curl.exe --fail --show-error --location --retry 3 --output "%JOB%\download.zip" "https://codeload.github.com/Linsxyx/KugouMusic.NET/zip/%REV%" || goto fail
  copy /b "%JOB%\download.zip" work\KA.zip >nul || goto fail
)
powershell.exe -NoProfile -NonInteractive -Command "if (([BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash([IO.File]::ReadAllBytes('work\KA.zip'))).Replace('-','')) -ne $env:HASH) { Write-Host 'Bad source hash. Check work\KA.zip against the pinned release.'; exit 1 }" || goto fail
tar.exe -xf work\KA.zip --strip-components=1 -C "%KASRC%" || goto fail
echo [2/4] Applying the source patch to a separate copy...
git -C "%KASRC%" init -q || goto fail
git -C "%KASRC%" apply --check "%CD%\patches\KA-Music-5.2.11.patch" || goto fail
git -C "%KASRC%" apply "%CD%\patches\KA-Music-5.2.11.patch" || goto fail
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference = 'Stop'; $a = Get-Content -Raw Source\Booth\BridgeWire.cs; $b = Get-Content -Raw ($env:KASRC+'\src\Libraries\KaMusic.AvaloniaCore\Bridge\BridgeWire.cs'); if ($a.Trim().Replace([string][char]13,'') -cne $b.Trim().Replace([string][char]13,'')) { exit 1 }" || goto fail
echo [3/4] Building KA Music and the song request app...
pushd "%KASRC%" || goto fail
dotnet publish src\Apps\KugouAvaloniaPlayer\KugouAvaloniaPlayer.csproj -c Release -r win-x64 --self-contained false -p:Version=5.2.11 -p:PublishTrimmed=false -p:PublishAot=false -p:UseSharedCompilation=false -p:RunAnalyzers=false -o "%JOB%\out\KA"
if errorlevel 1 (popd & goto fail)
popd
dotnet publish Source\KADesk.csproj -c Release -r win-x64 --self-contained false -p:UseSharedCompilation=false -o "%JOB%\out\App" || goto fail
for %%F in (KugouAvaloniaPlayer.exe KaMusic.AvaloniaCore.dll bass.dll e_sqlite3.dll) do if not exist "%JOB%\out\KA\%%F" goto fail
for %%F in (README.md LICENSE UPSTREAM-LICENSE.txt) do copy /y "%%F" "%JOB%\out\" >nul || goto fail
for %%F in (LICENSE NOTICE) do copy /y "THIRD_PARTY\WebView2-%%F.txt" "%JOB%\out\App\" >nul || goto fail
mkdir "%JOB%\out\docs" || goto fail
copy /y "docs\*.md" "%JOB%\out\docs\" >nul || goto fail
echo [4/4] Running offline checks. No account or playback needed...
set "KA_TEST_SOURCE=%KASRC%"
set "KA_TEST_OUT=%JOB%\out"
call test.cmd || goto fail
move "%JOB%\out" "%CD%\dist" >nul || goto fail
echo Done. Open dist\KA\KugouAvaloniaPlayer.exe and the app in dist\App.
if /i not "%~1"=="--no-pause" pause
exit /b 0
:fail
echo Build stopped. Check the error above. Your installed KA was not changed.
if /i not "%~1"=="--no-pause" pause
exit /b 1
