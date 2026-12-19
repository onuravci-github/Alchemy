@echo off
rem Release build without test code, then Dist\Alchemy-<version>-Setup.exe (+ .sha256) with the Creaps Installer.
rem ffmpeg: deps\ffmpeg is shipped inside the setup (see Installer\manifest.json).
setlocal
cd /d "%~dp0"
set "DOTNET_CLI_UI_LANGUAGE=en"
if not exist "deps\ffmpeg\ffmpeg.exe" (echo deps\ffmpeg is missing: put an ffmpeg build there first. & goto failed)
if exist "Dist\publish" rmdir /s /q "Dist\publish"
dotnet publish Alchemy.csproj -c Release -r win-x64 --self-contained false -o Dist\publish -p:NoTests=true -p:DebugType=none -nologo -v:minimal > package.log 2>&1 || goto failed
set "PACK=%CREAPS_PACK%"
if "%PACK%"=="" set "PACK=%~dp0..\CreapsInstaller\Dist\creaps-pack.exe"
if not exist "%PACK%" (echo creaps-pack.exe not found. Run CreapsInstaller\Package.cmd first, or set CREAPS_PACK. & goto failed)
"%PACK%" Installer\manifest.json --out Dist >> package.log 2>&1 || goto failed
echo OK: Dist\Alchemy-0.0.2-Setup.exe
goto end
:failed
echo FAILED - see package.log
if "%~1"=="" pause
exit /b 1
:end
if "%~1"=="" timeout /t 3 >nul 2>&1
exit /b 0
