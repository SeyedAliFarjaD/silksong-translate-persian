@echo off
setlocal
set "GAME_DIR=%~1"
if "%GAME_DIR%"=="" set "GAME_DIR=C:\GOG Games\Hollow Knight Silksong"

dotnet build "%~dp0SilksongDreamGauntlet.csproj" -c Release -p:GameDir="%GAME_DIR%"
if errorlevel 1 exit /b 1

set "OUT_DLL=%~dp0bin\Release\netstandard2.1\SilksongDreamGauntlet.dll"
set "PLUGIN_DIR=%GAME_DIR%\BepInEx\plugins\SilksongDreamGauntlet"

if exist "%GAME_DIR%\BepInEx" (
    if not exist "%PLUGIN_DIR%" mkdir "%PLUGIN_DIR%"
    copy /Y "%OUT_DLL%" "%PLUGIN_DIR%\SilksongDreamGauntlet.dll" >nul
    echo Installed to "%PLUGIN_DIR%\SilksongDreamGauntlet.dll"
) else (
    echo Built "%OUT_DLL%"
)
