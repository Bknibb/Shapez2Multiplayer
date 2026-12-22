@echo off
setlocal
set "dest=%USERPROFILE%\AppData\LocalLow\tobspr Games\shapez 2\mods\FactoryCoop"
if not exist "%~dp0FactoryCoop\manifest.json" (
  echo Extract the whole zip first.
  goto failed
)
tasklist /FI "IMAGENAME eq shapez 2.exe" 2>nul | findstr /I /C:"shapez 2.exe" >nul
if not errorlevel 1 (
  echo Close shapez 2 before installing.
  goto failed
)
if exist "%dest%" (
  echo A FactoryCoop folder already exists. Move it outside the mods folder first.
  goto failed
)
mkdir "%dest%" || goto failed
copy /Y "%~dp0FactoryCoop\*" "%dest%\" >nul || goto failed
echo Installed Factory Co-op for this user. Launch shapez 2 via Steam.
echo %dest%
pause
exit /b 0
:failed
pause
exit /b 1
