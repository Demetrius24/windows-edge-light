; Інсталятор Edge Light (Inno Setup 6).
; Ставить програму в %LOCALAPPDATA%\Programs\Edge Light без прав адміністратора.
; Це потрібно для тихих оновлень: програма сама підміняє свій exe, а в Program Files
; без адміна це неможливо.
; Збірка: powershell -NoProfile -ExecutionPolicy Bypass -File installer/build.ps1

#define AppName "Edge Light"
#define AppId "EdgeLight"
#define AppPublisher "Dmytro"
#define AppUrl "https://github.com/Demetrius24/windows-edge-light"
#define AppExe AddBackslash(SourcePath) + "..\dist\EdgeLight\EdgeLight.exe"
#define AppVersion GetFileVersion(AppExe)

[Setup]
AppId={#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}
AppUpdatesURL={#AppUrl}
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\Edge Light
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=EdgeLight-{#AppVersion}-setup
SetupIconFile=..\src\EdgeLight.App\Assets\EdgeLight.ico
UninstallDisplayIcon={app}\EdgeLight.exe
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=..\LICENSE
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "ukrainian"; MessagesFile: "compiler:Languages\Ukrainian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\dist\EdgeLight\EdgeLight.exe"; DestDir: "{app}"; Flags: ignoreversion

[Registry]
; Автозапуск при входе в систему. Программа включает его сама, но запись должна
; уходить вместе с программой: иначе в Run остаётся путь на удалённый exe.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "EdgeLight"; ValueData: """{app}\EdgeLight.exe"" --tray"; Flags: uninsdeletevalue

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\EdgeLight.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\EdgeLight.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\EdgeLight.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\EdgeLight"
