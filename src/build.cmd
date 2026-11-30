@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
set "BUILD_RESULT=%ERRORLEVEL%"
echo.
if "%BUILD_RESULT%"=="0" (
    echo Build succeeded.
    echo Output: "%~dp0out\DeskTodo.exe"
    echo Keep DeskTodo.exe.config beside DeskTodo.exe when sharing the program.
) else (
    echo Build failed. Read the error above, then try again.
)
if /I not "%~1"=="/nopause" pause
exit /b %BUILD_RESULT%
