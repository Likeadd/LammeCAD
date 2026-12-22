# Import, export and printing

## Import

- **Import data** (`file.import.data`, done): devices, terminals, cables and parts, from CSV or Excel. Files are treated as untrusted.
- Import takes place in two steps: exact preview of the messages and actions, then application.
- "All or nothing" policy: the import is applied entirely or not at all.
- Applying forms a single undo step.
- **Import a DXF or DWG drawing** (`file.import.dxf`, partial): ASCII DXF (all versions) and DWG (R14 to 2018 and later). The drawing becomes inert geometry (lines, polylines, circles, arcs, ellipses, texts, expanded blocks) on LammeCAD layers, in a new sheet or an existing sheet, fitted to the sheet or to the chosen scale; never wires, symbols or components. The preview gives the counters, the detected units and the elements ignored by type (SPLINE, HATCH, SOLID, dimensions, paper space). A file outside the safety bounds (size, number of entities, block nesting) is refused entirely. A single undo step.
- **Import a SEE Electrical Expert project** (`file.import.assistant`, partial): choose your `.seexpprj` file. A new project is created with the sheets, tags, wire numbers, cross-references, terminals, cables, PLC channels, part references (every one of a device) and revisions. Title-block fields (description, client, job, site address, company) fill the project information; network and optical fibre links get their wire class. Also imported: each sheet's signatories and dates (the SEE originator becomes the approver, to check), named potential voltages, terminal strip end stops when their part code is known, shielded or twisted cables and texts translated into other languages (translation glossary). Diagrams are redrawn with LammeCAD symbols; a device without an equivalent gets a simplified drawing whose connections are exact. The report lists everything that differs: read it before creating the project. Pictures placed on drawings (a photo or plan of the cabinet, for example) are imported without distortion; check their position. A layout drawing with no placed device is imported with its texts, lines and pictures; devices placed in SEE are imported as symbols of the drawing, and the cabinet and rails must be made again in LammeCAD. A picture on a drawing can be moved, deleted and printed like other items; it cannot be copied or rotated. Not imported: SEE symbol and title block drawings, generated lists (generate them again). Close the project in SEE before importing. Have the mapping validated by an electrician.
- **DWG**: the file is read in a separate process, stopped after 30 seconds. A file that is damaged, protected or contains an unreadable object is refused entirely: save it as DXF instead. A DWG holds no electrical connection.
- **Open an online workshop file** (`file.open.web`, done): `.lammecad.json` file obtained in the workshop with File › Export the project. All the sheets, the title block (client, job, author, date, revision), the cables and the cross-sections go into a new project, to be saved as `.vcad`. A cable gets one core per wire; the colours are default values to be checked.
- Not available: PDF or image import; binary DXF; deletion by import; clearing a field by import.

## Export

- **Export data** (`file.export.data`, done): lists in Excel or CSV. Cells are protected against formula injection.
- **Export the selection to Excel** (`file.export.selection`, done): lists restricted to the selected objects, their devices, the terminals that represent them and the cables of their wires.
- **Export configurations** (`file.export.config.save`, `file.export.config.run`, `file.export.config.delete`, done): list kinds, format (Excel or CSV) and "selection only" saved under a name in the project, then reused in one choice.
- **Export to PDF** (`file.export.pdf`, done): vector format, exact page dimensions.
- **Export to DXF or DWG** (`file.export.dxf`, `file.export.dwg`, done): one file per sheet, DXF R12 or DWG 2010.
- **Export the panel layout drawing** (DXF, `layout.export.dxf`, done): DXF R12.
- Not available: binary DXF or version R2000 and later, PDF/A, PDF links and bookmarks, SVG and PNG in batch.

## Printing

- **Page setup** (`file.page.setup`, done): format, orientation, scaling and centring. Each setting forms an undo step.
- **Print preview** (`file.print.preview`, done).
- **Print** (`file.print`, partial): vector printing has not been checked on a real printer. Pages of different sizes have not been checked on physical printing.
- **Title block settings** (`titleblock.settings`, done): 2 built-in models.
- Logo and revisions: see "Title block logo and revisions" below. Not available: graphical title block editor, XPS printing.

## Title block logo and revisions

- **Logo**: `titleblock.logo.set` (Insert menu) saves a PNG or JPEG image (2 MiB and 8192 px at most) **in the project**; `titleblock.logo.remove` removes it. The logo is displayed in the built-in title block `full` (chosen by `titleblock.settings` or `titleblock.insert`) and in any imported title block that contains an image cell (field "image.logo"). It appears on screen, in the PDF and in printing; the DXF receives an empty frame and the text "logo".
- **New revision**: `titleblock.revision.new` adds a line (index A, B, C…, date `aaaa-mm-jj` (yyyy-mm-dd), author, description). Option "Carry the index over to modified sheets": only the sheets whose content has changed since the previous revision take the new index (all of them the first time). The `full` title block shows the index of the sheet and the last 3 revisions; the fields `revision.N.index|date|author|description` (N = 1 to 6) are available for an imported title block.
- Everything is undoable in one step (Ctrl+Z).

## Signatories, attached documents and translation

- **Signatories** (`folio.signatures`, `titleblock.signatures`): drawn, checked and approved by, with their dates. Project values apply to every sheet; a sheet can override them. Title-block fields: titleblock.drawnBy, titleblock.drawnDate, titleblock.checkedBy, titleblock.checkedDate, titleblock.approvedBy, titleblock.approvedDate.
- **Attached documents** (`file.attachment.add`, `file.attachment.export`, `file.attachment.remove`): manuals, test reports or supplier drawings stored in the project file (12 MB per file, 96 MB and 32 files in total). LammeCAD does not open them; it keeps them and saves them back. When exporting to PDF, the « Embed the project's attached documents » box (ticked by default) puts them in the PDF's attachments, byte for byte; they are not pages of the dossier. Never in PDF/A: the export says so.
- **Translation** (`file.translation.export`, `file.translation.import`, `file.translation.language`): export the project texts (free texts, sheet titles, description) to a CSV table, fill in the fr, en, de, es columns, save it as "CSV UTF-8", then import it back. Texts not found in the project are reported. A malformed table is refused as a whole. The output language translates printing, PDF and DXF; editing always keeps the original text.
