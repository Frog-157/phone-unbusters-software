@echo off
setlocal
set "target=%LOCALAPPDATA%\Programs\Phone Unbusters"
if not exist "%target%" mkdir "%target%" || exit /b 1
copy /y "%~dp0PhoneUnbusters.exe" "%target%\PhoneUnbusters.exe" >nul || (echo Close the application and retry. & pause & exit /b 1)
powershell -NoProfile -Command "$ws=New-Object -ComObject WScript.Shell; $ln=$ws.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) 'Phone Unbusters.lnk')); $ln.TargetPath=(Join-Path $env:LOCALAPPDATA 'Programs\Phone Unbusters\PhoneUnbusters.exe'); $ln.Save()"
if errorlevel 1 exit /b 1
echo Installed. Open Phone Unbusters from your Start menu.
pause

