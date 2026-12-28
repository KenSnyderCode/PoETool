@echo off
rem Closes a running PoETool, builds the code in this folder and starts it.
cd /d "%~dp0"
taskkill /im PoETool.exe /f >nul 2>&1
"%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" build -c Release -o bin\PoETool --nologo -v q
if errorlevel 1 (pause & exit /b 1)
start "" bin\PoETool\PoETool.exe
