# Installing VoltCAD

VoltCAD runs on 64-bit Windows. No .NET runtime needs to be installed: it is included.

## Installer (recommended)

1. Run `VoltCAD-<version>-setup.exe`. Installation is **per user**, without administrator rights (folder `%LOCALAPPDATA%\Programs\VoltCAD`).
2. Choose the language (French or English), then confirm.
3. VoltCAD appears in the Start menu; a desktop shortcut is offered.

`.vcad` (projects), `.vlib` (libraries) and `.vtb` (title blocks) files are associated with VoltCAD and its icon. Double-clicking a `.vcad` file opens it; a `.vlib` file opens that article database in place of the current one (like "Open an article database"); a `.vtb` file imports the title block into the new project (like "Import a title block"). An invalid or missing file shows a "Cannot open…" or "Cannot import…" message with the reason, and nothing is changed. Each double-click starts a new VoltCAD window.

## Portable version

Extract `VoltCAD-<version>-win-x64-portable.zip` wherever you like and run `VoltCAD.exe`. The `cli` subfolder contains the command-line tool voltcad.exe (see [Command line](cli.md)).

## Windows SmartScreen warning

The current packages are **not signed**: Windows may display "Windows protected your PC". Choose "More info", then "Run anyway" if you obtained the package from a trusted source.

## Uninstalling

Windows Settings, Apps, VoltCAD, Uninstall. File associations are removed; your projects and settings (`%LOCALAPPDATA%\VoltCAD`) are never deleted.
