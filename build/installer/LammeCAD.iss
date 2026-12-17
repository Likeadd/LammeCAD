; Installateur LammeCAD (par utilisateur, sans droits administrateur). Script original, aucun asset tiers.
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\artifacts\publish\LammeCAD"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\artifacts\installer"
#endif

[Setup]
AppId={{6C1D2B7A-4E0B-4F7B-9A59-5B7C0A3D1E42}
AppName=LammeCAD
AppVersion={#AppVersion}
AppPublisher=LammeCAD
DefaultDirName={localappdata}\Programs\LammeCAD
DefaultGroupName=LammeCAD
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=LammeCAD-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
UninstallDisplayIcon={app}\LammeCAD.exe
SetupIconFile=..\..\src\LammeCAD.UI\app.ico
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
; Déjà compris dans SourceDir ; nommé ici pour que la compilation échoue s'il manque.
Source: "{#SourceDir}\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; Mise à jour depuis une version <= 0.3.1 : catalogues fabricants retirés de la distribution.
Type: files; Name: "{app}\assets\articles-catalogue\wago.json"
Type: files; Name: "{app}\assets\articles-catalogue\doepke.json"
Type: files; Name: "{app}\assets\articles-catalogue\fibox.json"
Type: dirifempty; Name: "{app}\assets\articles-catalogue"
Type: files; Name: "{app}\assets\articles-start\fabricants-sites-officiels.json"
Type: files; Name: "{app}\assets\articles-start\materiel-utilisateur.json"

[Icons]
Name: "{autoprograms}\LammeCAD"; Filename: "{app}\LammeCAD.exe"
Name: "{autodesktop}\LammeCAD"; Filename: "{app}\LammeCAD.exe"; Tasks: desktopicon

[Registry]
; Associations par utilisateur (HKCU\Software\Classes), supprimées à la désinstallation.
Root: HKCU; Subkey: "Software\Classes\.vcad"; ValueType: string; ValueData: "LammeCAD.Project"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.vlib"; ValueType: string; ValueData: "LammeCAD.Library"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.vtb"; ValueType: string; ValueData: "LammeCAD.TitleBlock"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Project"; ValueType: string; ValueData: "Projet LammeCAD"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Project\DefaultIcon"; ValueType: string; ValueData: "{app}\LammeCAD.exe,0"
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Project\shell\open\command"; ValueType: string; ValueData: """{app}\LammeCAD.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Library"; ValueType: string; ValueData: "Bibliothèque LammeCAD"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Library\DefaultIcon"; ValueType: string; ValueData: "{app}\LammeCAD.exe,0"
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Library\shell\open\command"; ValueType: string; ValueData: """{app}\LammeCAD.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\LammeCAD.TitleBlock"; ValueType: string; ValueData: "Cartouche LammeCAD"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\LammeCAD.TitleBlock\DefaultIcon"; ValueType: string; ValueData: "{app}\LammeCAD.exe,0"
Root: HKCU; Subkey: "Software\Classes\LammeCAD.TitleBlock\shell\open\command"; ValueType: string; ValueData: """{app}\LammeCAD.exe"" ""%1"""

[Run]
Filename: "{app}\LammeCAD.exe"; Description: "{cm:LaunchProgram,LammeCAD}"; Flags: nowait postinstall skipifsilent

; Les réglages et journaux utilisateur (%LOCALAPPDATA%\LammeCAD) et les projets ne sont jamais supprimés.
