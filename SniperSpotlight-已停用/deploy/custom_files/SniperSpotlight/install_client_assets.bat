@echo off
REM Install the two music files into the LOCAL CS2 client, so the server's "play" command can find them.
REM Run this on every machine that should hear the music. Restart CS2 afterwards.
setlocal EnableDelayedExpansion

set "STEAMDIR="
for /f "tokens=2*" %%A in ('reg query "HKCU\Software\Valve\Steam" /v SteamPath 2^>nul ^| findstr /i "SteamPath"') do set "STEAMDIR=%%B"

if "%STEAMDIR%"=="" (
  echo Steam path not found in registry. Edit STEAMDIR manually in this file.
  goto :manual
)

set "GAMEDIR=%STEAMDIR%\steamapps\common\Counter-Strike Global Offensive\game\csgo"
if not exist "%GAMEDIR%" (
  echo CS2 game folder not found at:
  echo %GAMEDIR%
  goto :manual
)

REM Different CS2 builds use either "sound" (singular) or "sounds" (plural). Install to both.
for %%D in (sound sounds) do (
  set "SOUNDDIR=%GAMEDIR%\%%D\sniperspotlight"
  if not exist "!SOUNDDIR!" mkdir "!SOUNDDIR!"
  copy /Y "%~dp0nb.mp3" "!SOUNDDIR!\nb.mp3" >nul
  copy /Y "%~dp0sb.mp3" "!SOUNDDIR!\sb.mp3" >nul
  echo Installed to: !SOUNDDIR!
)

echo.
echo Done. Test in the in-game console with ONE of these:
echo   play sniperspotlight/nb.mp3
echo   play sounds/sniperspotlight/nb.mp3
echo   play sound/sniperspotlight/nb.mp3
echo.
echo Restart CS2 so the new sound files are indexed.
pause
exit /b 0

:manual
echo.
echo Copy nb.mp3 and sb.mp3 into BOTH folders below, then restart CS2:
echo   ^<CS2 install^>\game\csgo\sound\sniperspotlight\
echo   ^<CS2 install^>\game\csgo\sounds\sniperspotlight\
pause
exit /b 1
