@echo off
chcp 65001 >nul
echo ====================================================
echo    Silksong Persian Translation Pack Builder
echo ====================================================
echo.

set "GAME_DIR=C:\Games\Hollow Knight Silksong"
if not "%~1"=="" set "GAME_DIR=%~1"

echo [1/2] Building and installing SilksongPersian plugin...
dotnet build "%~dp0silksong-fa\mod\SilksongPersian\SilksongPersian.csproj" -c Release -v q --nologo -p:GameDir="%GAME_DIR%"
if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Failed to compile SilksongPersian.dll!
    goto :fail
)

if not exist "%GAME_DIR%\BepInEx\plugins\SilksongPersian\fonts" mkdir "%GAME_DIR%\BepInEx\plugins\SilksongPersian\fonts"
copy /y "%~dp0silksong-fa\mod\SilksongPersian\bin\Release\netstandard2.1\SilksongPersian.dll" "%GAME_DIR%\BepInEx\plugins\SilksongPersian\SilksongPersian.dll" >nul 2>&1
if %ERRORLEVEL% NEQ 0 (
    echo [WARNING] Game is running! SilksongPersian.dll could not be overwritten.
    echo           Close the game and run build.bat again to update the DLL.
) else (
    echo [OK] SilksongPersian.dll updated.
)

if exist "%~dp0silksong-fa\vendor\vazirmatn\fonts\ttf\Vazirmatn-Regular.ttf" (
    copy /y "%~dp0silksong-fa\vendor\vazirmatn\fonts\ttf\Vazirmatn-Regular.ttf" "%GAME_DIR%\BepInEx\plugins\SilksongPersian\fonts\Vazirmatn-Regular.ttf" >nul 2>&1
)

echo [2/2] Building translation pack...
dotnet run --project "%~dp0silksong-fa\mod\PackBuilder\PackBuilder.csproj" -- "%GAME_DIR%\BepInEx\plugins\CarrieForle-CustomTranslation\translation\fa"
if %ERRORLEVEL% EQU 0 (
    echo.
    echo ====================================================
    echo [SUCCESS] Translation pack and RTL patch applied!
    echo [OK] Baste tarjome va patch-e RTL ba movafaghiat nasb shod.
    echo ====================================================
    goto :end
)

:fail
echo.
echo ====================================================
echo [ERROR] Build failed!
echo ====================================================

:end
echo.
pause
