@echo off
rem Double-click to build (only if the code changed) and start MS45 Flasher on Windows.
rem Needs the .NET 10 SDK and lib\EdiabasLib.dll.
setlocal
cd /d "%~dp0"
set "BIN=%~dp0MS45 Flasher\bin\Release\net10.0\win-x64"

echo Building MS45 Flasher (skipped quickly if nothing changed)...
dotnet build "MS45 Flasher\MS45 Flasher.csproj" -c Release -r win-x64 --nologo -v q
if errorlevel 1 goto failed

start "" /d "%BIN%" "%BIN%\MS45 Flasher.exe"
exit /b 0

:failed
echo.
echo Build failed, not starting MS45 Flasher. See the errors above.
pause
exit /b 1
