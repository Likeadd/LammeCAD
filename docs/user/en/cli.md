# Command line

The `voltcad` command line checks, exports and compares `.vcad` projects **in read-only mode**. The project is never modified.

- `voltcad check`: runs the checks and returns an exit code depending on the severity (`--fail-on`).
- `voltcad export`: exports a report or the verification (csv, xlsx, pdf or json).
- `voltcad diff`: compares two revisions or two files.

The full syntax, options and exit codes are described in [the CLI reference](../../cli.md).

The power and panel layout checks are indicative. The text, the JSON and the exports remind you of this.
