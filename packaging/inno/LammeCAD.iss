; LammeCAD — script d'installateur Inno Setup 6.
; À compiler avec : iscc packaging\inno\LammeCAD.iss  (Inno Setup 6 installé, non disponible dans cet environnement)
; Avant : dotnet publish src\LammeCAD.UI\LammeCAD.UI.csproj -c Release -r win-x64 --self-contained true -o artifacts\install\app
;         et copier la CLI (dotnet publish src\LammeCAD.Cli\... ) dans artifacts\install\cli si livrée.
; Non signé : SignTool n'est pas configuré. Ajouter la signature (signtool + certificat acheté) avant diffusion.
; Identité de l'éditeur : remplacer AppPublisher (valeur de développement ci-dessous).

#define AppName "LammeCAD"
#define AppVersion "0.1.0"
#define PublishDir "..\..\artifacts\install\app"
#define RepoRoot "..\.."

[Setup]
AppId={{8C3A2D74-5E1B-4B7F-9A63-2F0C1D6A9E41}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=LammeCAD (éditeur à compléter)
AppPublisherURL=https://github.com/Likeadd/LammeCAD
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir={#RepoRoot}\artifacts\install
OutputBaseFilename=LammeCAD-{#AppVersion}-x64-setup
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern
LicenseFile={#RepoRoot}\CLUF.md
UninstallDisplayIcon={app}\LammeCAD.exe

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "desktopicon"; Description: "Créer un raccourci sur le Bureau"; GroupDescription: "Raccourcis:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RepoRoot}\CLUF.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\LammeCAD.exe"
Name: "{group}\Désinstaller {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\LammeCAD.exe"; Tasks: desktopicon

[Registry]
; Association des fichiers de projet et de bibliothèque (par utilisateur).
Root: HKCU; Subkey: "Software\Classes\.vcad"; ValueType: string; ValueName: ""; ValueData: "LammeCAD.Project"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Project"; ValueType: string; ValueName: ""; ValueData: "Projet LammeCAD"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Project\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\LammeCAD.exe,0"
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Project\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\LammeCAD.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\.vlib"; ValueType: string; ValueName: ""; ValueData: "LammeCAD.Catalog"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Catalog"; ValueType: string; ValueName: ""; ValueData: "Catalogue LammeCAD"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\LammeCAD.Catalog\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\LammeCAD.exe"" ""%1"""

[Run]
Filename: "{app}\LammeCAD.exe"; Description: "Lancer {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\LammeCAD\Cache"
