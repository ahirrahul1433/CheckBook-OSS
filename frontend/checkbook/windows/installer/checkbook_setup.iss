; CheckBook ERP - All-in-One Inno Setup 6 Installer Script
; Bundles Flutter UI + Self-Contained .NET 10 CheckBook.API + Minimal PostgreSQL 16 Runtime
; Compile locally or in CI with:
;   ISCC.exe /DMyAppVersion=1.6.13 frontend\checkbook\windows\installer\checkbook_setup.iss

#ifndef MyAppVersion
  #define MyAppVersion "2.1.9"
#endif

#define MyAppName "CheckBook - AI Accounting OS"
#define MyAppPublisher "Demo Traders"
#define MyAppExeName "checkbook.exe"

[Setup]
AppId={{8F4C2D91-7B3E-4A6A-9E1C-5D2B8F7A3E10}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\CheckBook
DefaultGroupName=CheckBook
AllowNoIcons=yes
PrivilegesRequired=admin
CloseApplications=yes
CloseApplicationsFilter=*.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\runner\resources\app_icon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
OutputDir=..\..\build\windows\installer
OutputBaseFilename=CheckBook_Setup_v{#MyAppVersion}
DisableProgramGroupPage=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Dirs]
; Persistent ProgramData root preserved across upgrades and uninstalls
Name: "{commonappdata}\CheckBook"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{commonappdata}\CheckBook\pgdata"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{commonappdata}\CheckBook\backups"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{commonappdata}\CheckBook\logs"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{commonappdata}\CheckBook\secrets"; Permissions: users-modify; Flags: uninsneveruninstall

[Files]
Source: "..\..\build\windows\x64\runner\Release\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\CheckBook"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\CheckBook"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon
Name: "{autoprograms}\Uninstall CheckBook"; Filename: "{uninstallexe}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runasoriginaluser
