; Instalador do BateriaTray (Inno Setup 6). Para gerar, rode build.ps1.
; Instala so para o usuario atual, sem pedir administrador.
#define V GetVersionNumbersString("BateriaTray.exe")
#define Ver Copy(V, 1, RPos(".", V) - 1)

[Setup]
; o AppId identifica o programa nas atualizacoes: nunca mude
AppId={{17E909BC-8843-42D9-8639-94F8DBFACCE5}
AppName=BateriaTray
AppVersion={#Ver}
VersionInfoVersion={#V}
DefaultDirName={autopf}\BateriaTray
PrivilegesRequired=lowest
MinVersion=10.0
DisableDirPage=yes
DisableProgramGroupPage=yes
CloseApplications=no
WizardStyle=modern dynamic
SetupIconFile=BateriaTray.ico
UninstallDisplayName=BateriaTray
UninstallDisplayIcon={app}\BateriaTray.exe
OutputDir=.
OutputBaseFilename=BateriaTray-Setup

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "autostart"; Description: "Iniciar junto com o Windows"

[InstallDelete]
; copia deixada pelo antigo Instalar.bat (a leitura salva do fone na mesma pasta continua)
Type: files; Name: "{localappdata}\BateriaTray\BateriaTray.exe"

[Files]
Source: "BateriaTray.exe"; DestDir: "{app}"; Flags: ignoreversion
; le outros fones; programa separado, com licenca propria (GPL v3)
Source: "terceiros\headsetcontrol.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "terceiros\headsetcontrol-*.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\BateriaTray"; Filename: "{app}\BateriaTray.exe"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "BateriaTray"; ValueData: """{app}\BateriaTray.exe"""; Flags: uninsdeletevalue; Tasks: autostart
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "BateriaTray"; Flags: deletevalue; Tasks: not autostart
Root: HKCU; Subkey: "Software\BateriaTray"; Flags: dontcreatekey uninsdeletekey

[Run]
Filename: "{app}\BateriaTray.exe"; Description: "Abrir o BateriaTray agora"; Flags: nowait postinstall

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\BateriaTray"

[Code]
const
  AppMutexName = 'Global\BateriaTrayExe';

// Pede para o programa fechar; se nao fechar em 3 s (ou for a versao antiga, sem essa janela), encerra.
procedure CloseApp;
var
  Wnd: HWND;
  I, R: Integer;
begin
  if not CheckForMutexes(AppMutexName) then exit;
  Wnd := FindWindowByWindowName('BateriaTrayWidget');
  if Wnd <> 0 then
  begin
    PostMessage(Wnd, 16 { WM_CLOSE }, 0, 0);
    for I := 1 to 20 do
      if CheckForMutexes(AppMutexName) then Sleep(150);
  end;
  if CheckForMutexes(AppMutexName) then
  begin
    Log('BateriaTray nao fechou sozinho: encerrando');
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im BateriaTray.exe', '', SW_HIDE, ewWaitUntilTerminated, R);
  end
  else
    Log('BateriaTray fechou sozinho');
  Sleep(500); // o Windows leva um instante para liberar o arquivo
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseApp;
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then CloseApp;
end;
