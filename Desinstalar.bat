@echo off
if exist "%~dp0BateriaTray.exe" (
  "%~dp0BateriaTray.exe" --desinstalar
) else (
  "%LOCALAPPDATA%\BateriaTray\BateriaTray.exe" --desinstalar
)
echo BateriaTray removido.
pause
