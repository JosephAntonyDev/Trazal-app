; Instalador de Trazal para Windows 7 SP1 o posterior. Se genera con: .\build.ps1 -Installer
; Se instala solo para el usuario actual, sin pedir permisos de administrador.
; Las obras viven en %LOCALAPPDATA%\Trazal, fuera de la carpeta del programa: ni actualizar ni desinstalar las toca.

#ifndef AppFiles
  #error Usa build.ps1 -Installer, que indica AppFiles, AppVersion y OutputFolder.
#endif

[Setup]
; No cambiar AppId: identifica la instalación existente al actualizar.
AppId={{6E0B7C52-3F6D-4B7E-9C1A-7D2A5E94B8F3}
AppName=Trazal
AppVersion={#AppVersion}
AppVerName=Trazal {#AppVersion}
AppPublisher=Trazal
AppCopyright=© 2026 Trazal
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Instalador de Trazal · Control de obra
MinVersion=6.1sp1
PrivilegesRequired=lowest
DefaultDirName={autopf}\Trazal
DisableProgramGroupPage=yes
DisableWelcomePage=no
; El mismo nombre que usa App.xaml.cs: pide cerrar Trazal antes de actualizar o desinstalar.
AppMutex=Local\Trazal.Desktop.Preview
OutputDir={#OutputFolder}
OutputBaseFilename=Trazal-{#AppVersion}-Instalador
SetupIconFile=..\src\Trazal.Desktop\Trazal.ico
UninstallDisplayIcon={app}\Trazal.exe
UninstallDisplayName=Trazal · Control de obra
WizardStyle=modern
WizardImageFile=asistente-lateral.png
WizardSmallImageFile=asistente-chico.png
Compression=lzma2/max
SolidCompression=yes
#ifdef Sign
SignTool=trazal
SignedUninstaller=yes
#endif

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Messages]
WelcomeLabel2=Se instalará [name/ver] en este equipo.%n%nSi ya lo tenías instalado, se actualizará y conservará tus obras.
ConfirmUninstall=¿Seguro que quieres desinstalar %1?%n%nTus obras, tu perfil y tus respaldos NO se borran: seguirán en este equipo y aparecerán otra vez si vuelves a instalar Trazal.%n%nSi vas a cambiar de computadora, pulsa No, abre Trazal y usa «Descargar todas» en Mis obras antes de desinstalar.
UninstalledAll=%1 se desinstaló correctamente. Gracias por usarlo.%n%nTus obras siguen guardadas en este equipo. Para recuperarlas, vuelve a instalar Trazal.
UninstalledMost=%1 se desinstaló, pero algunos archivos del programa no se pudieron quitar. Puedes borrarlos a mano.%n%nTus obras siguen guardadas en este equipo.

[CustomMessages]
DotNetMissing=Trazal necesita .NET Framework 4.8, un componente gratuito de Microsoft que no está en este equipo.%n%n¿Quieres abrir la página oficial para descargarlo? Después de instalarlo, vuelve a ejecutar este instalador.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#AppFiles}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.xml"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LEEME.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\ExcelDataReader-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\REPORTING-LICENSES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Trazal"; Filename: "{app}\Trazal.exe"; Comment: "Control de obra"
Name: "{autodesktop}\Trazal"; Filename: "{app}\Trazal.exe"; Comment: "Control de obra"; Tasks: desktopicon

[Run]
Filename: "{app}\Trazal.exe"; Description: "{cm:LaunchProgram,Trazal}"; Flags: nowait postinstall skipifsilent

[Code]
function InitializeSetup: Boolean;
var
  ErrorCode: Integer;
begin
  Result := IsDotNetInstalled(net48, 0);
  if not Result then
    if SuppressibleMsgBox(CustomMessage('DotNetMissing'), mbConfirmation, MB_YESNO, IDNO) = IDYES then
      ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet-framework/net48', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
end;
