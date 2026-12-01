; Installateur VoltCAD (par utilisateur, sans droits administrateur). Script original, aucun asset tiers.
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\artifacts\publish\VoltCAD"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\artifacts\installer"
#endif

[Setup]
AppId={{6C1D2B7A-4E0B-4F7B-9A59-5B7C0A3D1E42}
AppName=VoltCAD
AppVersion={#AppVersion}
AppPublisher=VoltCAD
DefaultDirName={localappdata}\Programs\VoltCAD
DefaultGroupName=VoltCAD
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=VoltCAD-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
UninstallDisplayIcon={app}\VoltCAD.exe
SetupIconFile=..\..\src\VoltCAD.UI\app.ico
ChangesAssociations=yes
#ifdef Sign
SignTool=mysign
#endif

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{autoprograms}\VoltCAD"; Filename: "{app}\VoltCAD.exe"
Name: "{autodesktop}\VoltCAD"; Filename: "{app}\VoltCAD.exe"; Tasks: desktopicon

[Registry]
; Associations par utilisateur (HKCU\Software\Classes), supprimées à la désinstallation.
Root: HKCU; Subkey: "Software\Classes\.vcad"; ValueType: string; ValueData: "VoltCAD.Project"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.vlib"; ValueType: string; ValueData: "VoltCAD.Library"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.vtb"; ValueType: string; ValueData: "VoltCAD.TitleBlock"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\VoltCAD.Project"; ValueType: string; ValueData: "Projet VoltCAD"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\VoltCAD.Project\DefaultIcon"; ValueType: string; ValueData: "{app}\VoltCAD.exe,0"
Root: HKCU; Subkey: "Software\Classes\VoltCAD.Project\shell\open\command"; ValueType: string; ValueData: """{app}\VoltCAD.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\VoltCAD.Library"; ValueType: string; ValueData: "Bibliothèque VoltCAD"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\VoltCAD.Library\DefaultIcon"; ValueType: string; ValueData: "{app}\VoltCAD.exe,0"
Root: HKCU; Subkey: "Software\Classes\VoltCAD.Library\shell\open\command"; ValueType: string; ValueData: """{app}\VoltCAD.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\VoltCAD.TitleBlock"; ValueType: string; ValueData: "Cartouche VoltCAD"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\VoltCAD.TitleBlock\DefaultIcon"; ValueType: string; ValueData: "{app}\VoltCAD.exe,0"
Root: HKCU; Subkey: "Software\Classes\VoltCAD.TitleBlock\shell\open\command"; ValueType: string; ValueData: """{app}\VoltCAD.exe"" ""%1"""

[Run]
Filename: "{app}\VoltCAD.exe"; Description: "{cm:LaunchProgram,VoltCAD}"; Flags: nowait postinstall skipifsilent

; Les réglages et journaux utilisateur (%LOCALAPPDATA%\VoltCAD) et les projets ne sont jamais supprimés.
