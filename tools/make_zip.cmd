@echo off
rem The file is not compressed, because virus scanners distrust programs that unpack themselves.
rem Makes bin\PoETool.zip: one file that needs nothing else.
cd /d "%~dp0.."
rmdir /s /q bin\zip 2>nul
"%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" publish PoETool.csproj -c Release -r win-x64 --self-contained true -o bin\zip\files -p:DebugType=none -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true --nologo -v q
if errorlevel 1 exit /b 1
move /y bin\zip\files\PoETool.exe "bin\zip\Run me - PoETool.exe" >nul
powershell -NoProfile -Command "Compress-Archive -Force -Path 'bin\zip\Run me - PoETool.exe' -DestinationPath bin\PoETool.zip"
if errorlevel 1 exit /b 1
rmdir /s /q bin\zip bin\Release
