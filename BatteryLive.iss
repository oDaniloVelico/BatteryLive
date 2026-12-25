; Instalador do BatteryLive (Inno Setup 6). Para gerar, rode build.ps1.
; Instala so para o usuario atual, sem pedir administrador.
#define V GetVersionNumbersString("BatteryLive.exe")
#define Ver Copy(V, 1, RPos(".", V) - 1)

[Setup]
; o AppId identifica o programa nas atualizacoes: nunca mude
AppId={{85AA271B-6727-4E61-81C8-FDD6C37A1BB6}
AppName=BatteryLive
AppVersion={#Ver}
VersionInfoVersion={#V}
DefaultDirName={autopf}\BatteryLive
PrivilegesRequired=lowest
MinVersion=10.0
DisableDirPage=yes
DisableProgramGroupPage=yes
CloseApplications=no
WizardStyle=modern dynamic
SetupIconFile=BatteryLive.ico
UninstallDisplayName=BatteryLive
UninstallDisplayIcon={app}\BatteryLive.exe
OutputDir=.
OutputBaseFilename=BatteryLive-Setup

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "autostart"; Description: "Iniciar junto com o Windows"

[Files]
Source: "BatteryLive.exe"; DestDir: "{app}"; Flags: ignoreversion
; le outros fones; programa separado, com licenca propria (GPL v3)
Source: "terceiros\headsetcontrol.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "terceiros\headsetcontrol-*.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\BatteryLive"; Filename: "{app}\BatteryLive.exe"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "BatteryLive"; ValueData: """{app}\BatteryLive.exe"""; Flags: uninsdeletevalue; Tasks: autostart
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "BatteryLive"; Flags: deletevalue; Tasks: not autostart
Root: HKCU; Subkey: "Software\BatteryLive"; Flags: dontcreatekey uninsdeletekey

[Run]
Filename: "{app}\BatteryLive.exe"; Description: "Abrir o BatteryLive agora"; Flags: nowait postinstall

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\BatteryLive"

[Code]
const
  AppMutexName = 'Global\BatteryLiveExe';

// Pede para o programa fechar; se nao fechar em 3 s, encerra.
procedure CloseApp;
var
  Wnd: HWND;
  I, R: Integer;
begin
  if not CheckForMutexes(AppMutexName) then exit;
  Wnd := FindWindowByWindowName('BatteryLiveWidget');
  if Wnd <> 0 then
  begin
    PostMessage(Wnd, 16 { WM_CLOSE }, 0, 0);
    for I := 1 to 20 do
      if CheckForMutexes(AppMutexName) then Sleep(150);
  end;
  if CheckForMutexes(AppMutexName) then
  begin
    Log('BatteryLive nao fechou sozinho: encerrando');
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im BatteryLive.exe', '', SW_HIDE, ewWaitUntilTerminated, R);
  end
  else
    Log('BatteryLive fechou sozinho');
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
