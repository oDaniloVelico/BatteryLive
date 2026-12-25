# Gera BateriaTray.exe e o instalador BateriaTray-Setup.exe.
# Uso: powershell -ExecutionPolicy Bypass -File build.ps1
# Precisa do Inno Setup 6: winget install JRSoftware.InnoSetup
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { $csc = $csc.Replace('Framework64', 'Framework') }
& $csc /nologo /warn:4 /target:winexe /optimize /out:BateriaTray.exe /win32icon:BateriaTray.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll BateriaTray.cs Aparelhos.cs Painel.cs
if ($LASTEXITCODE -ne 0) { throw 'Erro ao compilar o programa.' }

$iscc = "$env:LOCALAPPDATA\Programs", ${env:ProgramFiles(x86)}, $env:ProgramFiles |
    ForEach-Object { "$_\Inno Setup 6\ISCC.exe" } | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 nao encontrado. Instale com: winget install JRSoftware.InnoSetup' }
& $iscc /Qp BateriaTray.iss
if ($LASTEXITCODE -ne 0) { throw 'Erro ao gerar o instalador.' }

Get-Item BateriaTray-Setup.exe | ForEach-Object { "Pronto: $($_.FullName) ($([math]::Round($_.Length / 1MB, 1)) MB)" }
