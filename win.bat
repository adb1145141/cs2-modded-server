
@echo off
setlocal EnableExtensions EnableDelayedExpansion

title CS2

:: Root directory
set "ROOT_DIR=%~dp0"

:: Load configuration
if not exist "%ROOT_DIR%win.ini" (
    echo ERROR: win.ini not found.
    pause
    exit /b 1
)

for /f "usebackq eol=; tokens=1,* delims==" %%A in ("%ROOT_DIR%win.ini") do (
    if not "%%A"=="" set "%%A=%%B"
)

:: Default values
if not defined CUSTOM_FOLDER set "CUSTOM_FOLDER=custom_files"
if not defined MAXPLAYERS set "MAXPLAYERS=150"
if not defined PORT set "PORT=27015"
if not defined TICKRATE set "TICKRATE=128"
if not defined LAN set "LAN=1"
if not defined EXEC set "EXEC=on_boot.cfg"

:: Validate player limit
if %MAXPLAYERS% LSS 1 (
    echo ERROR: MAXPLAYERS must be at least 1.
    pause
    exit /b 1
)

if %MAXPLAYERS% GTR 150 (
    echo ERROR: This server configuration is limited to 150 player slots.
    echo MAXPLAYERS=%MAXPLAYERS% is not supported by this setup.
    pause
    exit /b 1
)

set "gameinfo=server\game\csgo\gameinfo.gi"
set "searchString=Game	csgo/addons/metamod"
set "insertAfter=Game_LowViolence	csgo_lv"
set "bakFile=%gameinfo%.bak"
set "tempFile=%gameinfo%.tmp"

if not exist "%ROOT_DIR%win.ini" type nul > "%ROOT_DIR%win.ini"

cls
echo ==========================================
echo             CS2 SERVER
echo ==========================================
echo Player slots: %MAXPLAYERS%
echo Port: %PORT%
echo LAN: %LAN%
echo.
echo To quit, close the CS2 window and type Y.
echo.

:: Ensure SteamCMD exists
if not exist "%ROOT_DIR%steamcmd\steamcmd.exe" (
    mkdir "%ROOT_DIR%steamcmd"
    echo Downloading SteamCMD...
    powershell -Command "Invoke-WebRequest -Uri https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip -OutFile '%ROOT_DIR%steamcmd\steamcmd.zip'"
    powershell -Command "Expand-Archive -Path '%ROOT_DIR%steamcmd\steamcmd.zip' -DestinationPath '%ROOT_DIR%steamcmd'"
    del "%ROOT_DIR%steamcmd\steamcmd.zip"
)

:: Update CS2
echo Checking CS2 updates...
start /wait "" "%ROOT_DIR%steamcmd\steamcmd.exe" +force_install_dir ../server +login anonymous +app_update 730 +quit

:: Ensure gameinfo.gi exists
if not exist "%ROOT_DIR%%gameinfo%" (
    echo ERROR: %gameinfo% does not exist.
    goto end
)

:: Backup gameinfo.gi
if not exist "%ROOT_DIR%%bakFile%" (
    echo Creating gameinfo backup...
    copy "%ROOT_DIR%%gameinfo%" "%ROOT_DIR%%bakFile%"
    if errorlevel 1 goto end
)

:: Check MetaMod patch
echo Checking gameinfo.gi...
findstr /m /c:"%searchString%" "%ROOT_DIR%%gameinfo%" >nul

if not errorlevel 1 (
    echo gameinfo.gi already patched.
    goto start
)

echo Patching gameinfo.gi...

> "%ROOT_DIR%%tempFile%" (
    set "added=0"
    for /f "tokens=* delims=" %%a in ('findstr /n "^" "%ROOT_DIR%%gameinfo%"') do (
        set "line=%%a"
        setlocal enabledelayedexpansion
        set "line=!line:*:=!"
        if "!line!" neq "" (
            if "!line!"=="!line:%insertAfter%=!" (
                echo(!line!
            ) else (
                if "!added!"=="0" (
                    echo(!line!
                    echo(			%searchString%
                    set "added=1"
                )
            )
        ) else (
            echo(
        )
        endlocal
    )
)

if exist "%ROOT_DIR%%tempFile%" (
    move /y "%ROOT_DIR%%tempFile%" "%ROOT_DIR%%gameinfo%"
    if errorlevel 1 goto end
) else (
    echo ERROR: Failed to create temporary gameinfo file.
    goto end
)

:start

:: Remove old addons
echo Deleting old addons...
rmdir /S /Q "%ROOT_DIR%server\game\csgo\addons\" 2>nul

:: Remove old cfg/settings
echo Deleting old cfg/settings...
rmdir /S /Q "%ROOT_DIR%server\game\csgo\cfg\settings\" 2>nul

:: Copy mod files
echo Copying mod files...
xcopy "%ROOT_DIR%game\csgo\*" "%ROOT_DIR%server\game\csgo\" /K /S /E /I /H /Y >nul

:: Merge Windows-specific files
echo Merging Windows files...
xcopy "%ROOT_DIR%game\csgo\addons\windows\*" "%ROOT_DIR%server\game\csgo\" /K /S /E /I /H /Y >nul

:: Merge custom files
if exist "%ROOT_DIR%%CUSTOM_FOLDER%\" (
    echo Copying custom files...
    xcopy "%ROOT_DIR%%CUSTOM_FOLDER%\*" "%ROOT_DIR%server\game\csgo\" /K /S /E /I /H /Y >nul
)

:: Merge secret custom files
if exist "%ROOT_DIR%custom_files_secret\" (
    echo Copying secret custom files...
    xcopy "%ROOT_DIR%custom_files_secret\*" "%ROOT_DIR%server\game\csgo\" /K /S /E /I /H /Y >nul
)

:: Start CS2
echo.
echo ==========================================
echo CS2 STARTING
echo Player slots: %MAXPLAYERS%
echo ==========================================

"%ROOT_DIR%server\game\bin\win64\cs2.exe" -dedicated -maxplayers %MAXPLAYERS% -console -debug -condebug -conclearlog -usercon +game_type 0 +game_mode 1 +mapgroup mg_active +map de_dust2 -port %PORT% -ip 0.0.0.0 +net_public_adr %IP% -tickrate %TICKRATE% +sv_visiblemaxplayers %MAXPLAYERS% -authkey %API_KEY% +sv_setsteamaccount %STEAM_ACCOUNT% +sv_lan %LAN% +sv_password %SERVER_PASSWORD% +rcon_password %RCON_PASSWORD% +exec %EXEC%

echo.
echo WARNING: CS2 closed or crashed.

:end
pause
endlocal
