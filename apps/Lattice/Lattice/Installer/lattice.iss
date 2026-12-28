; Lattice Windows installer (Inno Setup 6).
;
; Packages the win-x64 Native AOT publish output of apps/Lattice/Lattice.
; Compiled by CI (.github/workflows/lattice-installer.yml):
;   ISCC.exe /DAppVersion=<x.y.z> lattice.iss
; or locally, after
;   dotnet publish apps/Lattice/Lattice -c Release -r win-x64

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\bin\Release\net11.0\win-x64\publish"
#endif

[Setup]
AppId={{D884B842-4DDE-430D-8A33-280B1D9D5C83}
AppName=Lattice
AppVersion={#AppVersion}
AppPublisher=Fredrik Hult
AppPublisherURL=https://github.com/fredrikhu/hultui
DefaultDirName={autopf}\Lattice
; Per-user install by default (no UAC prompt — sensible for an unsigned
; installer; {autopf} then resolves to %LocalAppData%\Programs). The dialog
; still lets the user elevate for an all-users install.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=Lattice-Setup-{#AppVersion}
SetupIconFile=..\Assets\lattice.ico
UninstallDisplayIcon={app}\Lattice.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; The publish output is one AOT exe plus native libraries (SDL3, Skia,
; HarfBuzz); install the exe under the product name. *.dll deliberately skips
; the large AOT/native .pdb files sitting next to them, and the API docs (*.xml).
Source: "{#PublishDir}\Lattice.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
; Program.cs loads Assets\lattice.png (the window icon) relative to the exe.
Source: "{#PublishDir}\Assets\*"; DestDir: "{app}\Assets"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\Lattice"; Filename: "{app}\Lattice.exe"
Name: "{autodesktop}\Lattice"; Filename: "{app}\Lattice.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Lattice.exe"; Description: "{cm:LaunchProgram,Lattice}"; Flags: nowait postinstall skipifsilent
