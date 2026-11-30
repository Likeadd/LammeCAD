# Tables, circuits and calculations

**Permanent warning**: "Design-aid calculations, to be validated by a competent person". No calculation complies with a standard. The tables are entered without verification against a publication and are **À VALIDER** (to be validated). Every screen and every export displaying a result carries this banner.

## Tables and circuits

- **Tables and circuits window** (`power.boards`, partial): grid, summary per table, anomalies, calculation per circuit.
- **New table** (`power.board.new`), **Edit the table** (`power.board.edit`), **Delete the table** (`power.board.delete`, also deletes its circuits and its single-line diagram pages): done.
- **New circuit** (`power.circuit.new`), **Edit** (`power.circuit.edit`), **Delete** (`power.circuit.delete`): done.
- Each creation, modification or deletion forms an undo step.

## Phase balancing

- **Balance the phases** (`power.balance`, done): preview, then application in one undo step.

## Calculations

- **Network data** (`power.network.settings`, partial): network data, including the short-circuit power. These data are **not saved in the project** (session only). Without input, Icc (short-circuit current), device choice, thermal stress and TN/IT/TT system are "non évaluables" (not assessable).
- **Calculate the circuits** (`power.calc`, partial): cross-section, voltage drop, Icc, thermal stress, protection against faults, choice of circuit breaker, selectivity. Each result indicates its value, its verdict, its reasons and its assumptions, including default values (cmax diversity factor 1.10, to be validated).
- Thermal stress uses a flat 0.1 s for a circuit breaker; it is not assessable for a fuse.

## Single-line diagram

- **Generate the table's single-line diagram** (`sld.generate`, done): idempotent generation; sheets entered by the user are never modified.
- **Multi-table synoptic** (`sld.synoptic.generate`): not available.

## Export

- **Export the balance and the calculation note** (`power.export`, done): Excel and PDF, with the banner.
