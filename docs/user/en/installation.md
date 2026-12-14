# Installing LammeCAD

LammeCAD runs on 64-bit Windows. No .NET runtime needs to be installed: it is included.

## Installer (recommended)

1. Run `LammeCAD-<version>-setup.exe`. Installation is **per user**, without administrator rights (folder `%LOCALAPPDATA%\Programs\LammeCAD`).
2. Choose the language (French or English), then confirm.
3. LammeCAD appears in the Start menu; a desktop shortcut is offered.

`.vcad` (projects), `.vlib` (libraries) and `.vtb` (title blocks) files are associated with LammeCAD and its icon. Double-clicking a `.vcad` file opens it; a `.vlib` file opens that article database in place of the current one (like "Open an article database"); a `.vtb` file imports the title block into the new project (like "Import a title block"). An invalid or missing file shows a "Cannot open…" or "Cannot import…" message with the reason, and nothing is changed. Each double-click starts a new LammeCAD window.

## Portable version

Extract `LammeCAD-<version>-win-x64-portable.zip` wherever you like and run `LammeCAD.exe`. The `cli` subfolder contains the command-line tool lammecad.exe (see [Command line](cli.md)).

## Updating

Help › **Check for updates…** (`help.update.check`, also in Settings › General) queries the versions published on GitHub (github.com/Likeadd/LammeCAD/releases). If a newer version exists, LammeCAD shows its notes and offers to install it:

**At startup**, LammeCAD looks for a new version by itself (at most once a day, with no message when up to date or offline). If a newer version is published, it offers: **Download and install now** (the application closes, updates and restarts; an unsaved project is offered for saving first), **Later** (offered again at next startup) or **Skip this version** (no longer offered at startup; the Help menu command still offers it). Download progress is shown in the log. To stop checking at startup: Help › Check for updates at startup (`help.update.auto`) or Settings › General.

1. the matching file is downloaded: the installer for an installed copy, the portable zip for a portable copy;
2. its size and SHA-256 digest are compared with those published by GitHub; on any mismatch the update is cancelled;
3. LammeCAD offers to save the project, closes, applies the update and restarts.

No uninstall is needed: the installer replaces the existing installation in the same folder, and the portable version copies the new files over the old folder (files you added are kept). The portable version must be in a writable folder. On failure a message is shown and the "update.log" log is written to the `LammeCAD-update` temporary folder.

Checking requires the versions to be published in a public GitHub repository: a private repository answers "no version found".

## Windows SmartScreen warning

The current packages are **not signed**: Windows may display "Windows protected your PC". Choose "More info", then "Run anyway" if you obtained the package from a trusted source.

## Uninstalling

Windows Settings, Apps, LammeCAD, Uninstall. File associations are removed; your projects and settings (`%LOCALAPPDATA%\LammeCAD`) are never deleted.
