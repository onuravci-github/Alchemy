@echo off
rem Builds Alchemy - just double-click. Output: App\Alchemy.exe  (details: build.log)
rem If Alchemy is running, the running exe/dll are renamed to .old, so it builds while open.
rem Build without the local tests:  Build.cmd -p:NoTests=true
cd /d "%~dp0"
set "DOTNET_CLI_UI_LANGUAGE=en"
if exist "App\Alchemy.exe" (
  del /q "App\Alchemy.old.exe" "App\Alchemy.old.dll" 2>nul
  ren "App\Alchemy.exe" Alchemy.old.exe
  ren "App\Alchemy.dll" Alchemy.old.dll
)
dotnet build Alchemy.csproj -c Release -o App -nologo -v:minimal %* > "%~dp0build.log" 2>&1
if errorlevel 1 (
  if not exist "App\Alchemy.exe" if exist "App\Alchemy.old.exe" ren "App\Alchemy.old.exe" Alchemy.exe
  if not exist "App\Alchemy.dll" if exist "App\Alchemy.old.dll" ren "App\Alchemy.old.dll" Alchemy.dll
  echo Build FAILED. Details: build.log
  type "%~dp0build.log"
  if "%~1"=="" pause
  exit /b 1
)
del /q "App\Alchemy.old.exe" "App\Alchemy.old.dll" 2>nul
echo Built: App\Alchemy.exe
if "%~1"=="" timeout /t 3 >nul 2>&1
exit /b 0
