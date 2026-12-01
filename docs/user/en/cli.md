# Command line

The `lammecad` command line checks, exports and compares `.vcad` projects **in read-only mode**. The project is never modified.

- `lammecad check`: runs the checks and returns an exit code depending on the severity (`--fail-on`).
- `lammecad export`: exports a report or the verification (csv, xlsx, pdf or json).
- `lammecad diff`: compares two revisions or two files.

The full syntax, options and exit codes are described in [the CLI reference](../../cli.md).

The power and panel layout checks are indicative. The text, the JSON and the exports remind you of this.
