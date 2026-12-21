; Tempo Windows installer (Inno Setup 6).
;
; Packages the win-x64 Native AOT publish output of apps/Tempo/Tempo.
; Compiled by CI (.github/workflows/tempo-installer.yml):
;   ISCC.exe /DAppVersion=<x.y.z> tempo.iss
; or locally, after
;   dotnet publish apps/Tempo/Tempo -c Release -r win-x64

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\bin\Release\net11.0\win-x64\publish"
#endif

[Setup]
AppId={{C94319CC-4E1B-4C50-9BD5-DF215AB05622}
AppName=Tempo
AppVersion={#AppVersion}
AppPublisher=Fredrik Hult
AppPublisherURL=https://github.com/fredrikhu/hultui
DefaultDirName={autopf}\Tempo
; Per-user install by default (no UAC prompt — sensible for an unsigned
; installer; {autopf} then resolves to %LocalAppData%\Programs). The dialog
; still lets the user elevate for an all-users install.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=Tempo-Setup-{#AppVersion}
SetupIconFile=..\Assets\tempo.ico
UninstallDisplayIcon={app}\Tempo.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; The publish output is one AOT exe plus native libraries (SDL3, Skia,
; HarfBuzz); install the exe under the product name. *.dll deliberately skips
; the large AOT/native .pdb files sitting next to them, and the API docs (*.xml).
Source: "{#PublishDir}\Tempo.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
; Program.cs loads Assets\tempo.png (the window icon) relative to the exe.
Source: "{#PublishDir}\Assets\*"; DestDir: "{app}\Assets"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\Tempo"; Filename: "{app}\Tempo.exe"
Name: "{autodesktop}\Tempo"; Filename: "{app}\Tempo.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Tempo.exe"; Description: "{cm:LaunchProgram,Tempo}"; Flags: nowait postinstall skipifsilent
