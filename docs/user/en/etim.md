# ETIM model (classes)

LammeCAD **ships no ETIM data**: classes and their descriptions are distributed by ETIM International upon registration. To display the ETIM class description of articles and filter by class, import the file you downloaded yourself.

## Importing the model

Article catalogue → **Import an ETIM model…** (`catalog.import.etim`), then choose the **CSV** export of the model.

- Supported format: CSV (separator `;`, tab or `,` detected from the header, UTF-8, quotes allowed). The XML format of the model is not read.
- Columns: the header is read; the **class code** column (`EC` + 6 digits) and the **description** column are recognised by name. Without a header, a first line starting with a class code is read as "code ; description". If the columns are not recognised, the import is refused and the header read is shown in the message.
- The file is treated as untrusted: size and line length are limited, no external entities. An invalid line (malformed code, empty description, duplicate with a different description) is **skipped and listed** in the log with its number; the other lines are imported.
- A new import **replaces** the previous model (confirmation required). The model is stored in the article database (`.vlib`); it is never written to `.vcad` projects.

## Use

- The **ETIM class** column of the catalogue shows "code — description"; if the model does not know the class, the code alone.
- The **ETIM class** filter lists the classes present in the articles.
- Without an imported model, a message at the top of the catalogue says so: classes read from BMEcat catalogues (see [Reports and article catalogue](rapports-catalogue.md)) remain displayed, without a description.

The model does not determine the article family: it comes from the `etim-classes-familles.json` table (to be validated).
