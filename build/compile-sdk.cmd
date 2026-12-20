@echo off
setlocal
rem Run only from an x64 Visual Studio Developer Command Prompt.
rem Use a new empty local output folder to prevent stale generated constants.
if "%~1"=="" exit /b 2
if exist "%~1" exit /b 3
where cl.exe >NUL 2>&1 || exit /b 4
mkdir "%~1" || exit /b 5
pushd "%~1" || exit /b 6
cl.exe /nologo /W4 /WX "%~dp0WaveSdk.c" /Fe:WaveSdk.exe || goto failed
WaveSdk.exe >WaveSdk.values || goto failed
popd
exit /b 0
:failed
popd
exit /b 7
