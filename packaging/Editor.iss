; AUMapEditor のインストーラー。packaging/build.ps1 が、Version・Source・Output を渡して作る
#define AppName "AUMapEditor"

[Setup]
; AppId は変えない（変えると、前の版を更新できず、別のアプリとして入る）
AppId={{0E0B7B55-6C0E-4B0A-9C3E-5D8A6B8F2A41}
AppName={#AppName}
AppVersion={#Version}
AppPublisher=Dolly
AppPublisherURL=https://github.com/Dolly1016/AUMapSystem
VersionInfoVersion={#Version}
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
; 管理者の権限は要らない。入れた人だけが使える
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile={#Source}\LICENSE
UninstallDisplayIcon={app}\{#AppName}.exe
OutputDir={#Output}
OutputBaseFilename={#AppName}-{#Version}-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppName}.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppName}.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppName}.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
