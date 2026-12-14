# Device tags and cross-references

## Automatic tagging

- **Automatic tagging** (`tag.auto`, done): sequential numbering, per sheet, sheet-column, IEC 81346, ANSI and JIC.
- Tagging settings (`tag.settings`): tag templates, with indication of undefined fields. An invalid template is refused.
- **New project** (sequential scheme): the template "-{L}{N}" is written into the project (designation convention produced by IEC 81346: -Q1, -KM1, -X1). An existing project without a saved template keeps "{L}{N}" (Q1, K1); the template remains editable in `tag.settings` and applies only to the sequential scheme (another scheme chosen afterwards uses its own template).
- Tagging of a selection (`tag.auto.selection`), clearing (`tag.clear`), locking and unlocking (`tag.lock`, `tag.unlock`).
- **Renumber the tags of the sheet** (`tag.renumber.sheet`): recalculates the tags of the active sheet; a locked tag does not change.
- Renaming a device tag is propagated to the cross-references.
- **Assign a device tag** (`component.tag.assign`): attaches the selected symbols to the device of an existing or new tag (editable list); the components left without a symbol are deleted in the same undo step.
- **Component properties** (`component.edit.properties`, Alt+Enter): device tag (shown as "−"), function code, part, function "=" and location "+" (IEC 81346). In multi-selection, differing values are shown as "(divers)" (various) and only modified fields are written.
- **Edit attributes** (`component.attribute.edit`): key/value grid of the component and the symbol; key not empty (64 characters at most, unique), value of 4,096 characters at most, empty value = attribute removed. Function, location, lock and part remain reserved to their own commands.
- The ANSI tagging table is **À VALIDER** by an electrician.

## Cross-references

- Coil/contact cross-references and potential cross-references, recalculated at every change.

## Limits

- **Renumber by sheet** (`tag.renumber.sheet`) is not yet available. Manual tagging of a wire (`wire.number.manual`) is described in [Wiring and potentials](cablage-potentiels.md).
- Cross-references are recalculated in full at every change (no incremental update).

- **Reset tag numbering** (`component.number.reset`, Components menu) renumbers all the project's unlocked tags from the start of each family; the number of tags that will change is shown first, one undo step.
