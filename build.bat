@echo off
setlocal DisableDelayedExpansion
set "VERSION=1.18.0.1130"
set "PROJECT_NAME=SekaiToolsGUI"
set "BUILD_DIR=Build"

pushd "%~dp0" || exit /b 1
if exist "%BUILD_DIR%\" del /s /q "%BUILD_DIR%\*"
dotnet.exe publish "%PROJECT_NAME%" -c Release -o "%BUILD_DIR%"
set "PUBLISH_EXIT_CODE=%ERRORLEVEL%"
@REM 7z a "SekaiTools-%VERSION%.7z" "%BUILD_DIR%\*"
popd
exit /b %PUBLISH_EXIT_CODE%
