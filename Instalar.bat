@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

echo Compilando...
"%CSC%" /nologo /target:winexe /optimize /out:"%~dp0BateriaTray.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "%~dp0BateriaTray.cs"
if errorlevel 1 (
  echo.
  echo ERRO ao compilar. Copie a mensagem acima.
  pause
  exit /b 1
)

rem remove a versao antiga em PowerShell, se existir
del "%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\BateriaTray.lnk" 2>nul
powershell -NoProfile -Command "Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'powershell.exe' -and $_.CommandLine -like '*BateriaTray.ps1*' -and $_.ProcessId -ne $PID } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }"

"%~dp0BateriaTray.exe" --instalar
echo.
echo Instalado! O icone aparece na bandeja (pode estar no menu ^). Inicia com o Windows.
pause
