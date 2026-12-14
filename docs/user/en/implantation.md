# Panel layout

## Enclosure

- **Place an enclosure** (`layout.panel.place`, done), **Edit the enclosure** (`layout.panel.edit`, done): no default dimension; the form reuses the dimensions of the last enclosure.
- **Delete the enclosure** (`layout.panel.delete`, done): deletes the panel layout elements in cascade, in one undo step.

## Elements

- **Place a component in the panel layout** (`layout.component.place`, done): the footprint comes from the assigned part (width × height × depth in mm, entered in the part record of the database); without part dimensions, the footprint remains unknown until it is entered on the element.
- **Add a DIN rail** (`layout.rail.add`), **a cable duct** (`layout.duct.add`), **an accessory** (`layout.accessory.add`): done.
- **Add a dimension** (`layout.dimension.add`, done).
- **Rotate an element** (`layout.item.rotate`, quarter turn) and **Mount an element on a rail** (`layout.item.mount`): done. A rail carries its devices when it is moved.
- **Delete an element** (`layout.item.delete`, done).
- Snapping is done on the rail, then on the edges, then on the 5 mm grid.

## Checking and export

- **Check the panel layout** (`layout.check`, done): **indicative** geometric check (19 types of anomaly). No normative clearance distance is checked.
- **Export the panel layout list** (`layout.export`, done): Excel, CSV, PDF and PNG with drawing.
- **Export the panel layout drawing** (`layout.export.dxf`, done): DXF.
- **Show or hide the panel layout grid** (`layout.grid.toggle`, done).
- **"To place" list**: lists all objects of the schematic not placed (devices, terminal strips, PLCs, with or without a part; the mention "sans article" (no part) flags them).

## Synchronisation with the schematic

- **Synchronise with the schematic** (`layout.bom.sync`, done): the panel layout always reads the schematic live (tag, part, footprint); the command writes nothing. It writes the state to the log: objects to place (with and without a part), unknown footprints, orphan elements, then opens the "Panel layout" window.
- **Orphan element**: if a component, a terminal strip or a PLC is deleted from the schematic, its panel layout element is **never deleted silently**: it remains drawn (marker "?", anomaly colour) and is flagged "Cible absente" (target missing). **Delete orphan elements** (`layout.orphans.remove`, done) removes them after confirmation, in one undo step.

## Automatic arrangement

- **Automatic arrangement of the mounting plate** (`layout.auto.arrange`, done): arranges the devices "To place" on DIN rails of the mounting plate. The form asks for the spacing, the rail section (height, depth: **no default value**, taken from the last arrangement or from an already placed rail), an optional duct section (empty = no duct), the order (tag, or function letter then tag) and an optional zone that bounds the arrangement.
- Method: existing horizontal rails are completed first; the rest is arranged in rows below the existing ones, each row with a new rail centred on the axis of the devices, a duct before the first row and after each one; a full row opens the next one.
- A **preview** (report) lists what will be placed and what did not fit, with the reason: unknown footprint (part absent from the catalogue or without dimension), too wide or too high for the plate, useful depth exceeded, no more room. After confirmation, everything is written in **a single undo step**; if nothing can be placed, nothing is written.
- **Place the selected device on the plate (one click)** (`layout.component.autoplace`, done): applies the last arrangement of the session to the object chosen in "To place" (without a last arrangement, the form opens).

## Generate the layout in one click

- **Generate the layout** (`layout.generate`, button of the same name in the layout window, Equipment group of the Layout menu, done): without an enclosure, placing one is asked first. Each mounting plate then receives the "To place" devices on **DIN TH35-7.5 rails** created as needed, with **a duct before the first row and after each row**, and **a vertical duct on each side** when the plate is empty. The **duct section** depends on the number of devices (up to 8: 40 × 40; 20: 60 × 60; 40: 80 × 80; more: 100 × 80 mm, indicative table to be validated); if the schematic's wires overfill a duct (threshold of "Cable duct fill"), the plate is recomputed with the next section; if everything does not fit, smaller ducts and then no side ducts are tried, and the rest goes to the next plate. Push buttons, pilot lights and HMIs go on the door. A preview (devices, rails, ducts, not placed) is shown before writing; everything, dimensions included, is **a single undo step**.
- **Dimension the equipment** (`layout.dimension.auto`, done): for each row, a chain of dimensions above the devices (left edge of the face, left edge of each device, right edge of the last one, right edge of the face) and, to the right of the view, the rail axes from the top. Steps too small to read at the view scale (less than 4 mm on paper, e.g. adjacent terminals) are dimensioned together. Running it again replaces the previous automatic dimensions; hand-made dimensions are kept.
- The overall enclosure dimensions are placed inside the folio frame.

## Zones

- **Create a zone** (`layout.zone.create`, done): named rectangle (for example "Power") on a face. A zone produces no bill-of-materials line and no overlap; only a protrusion beyond the face is flagged. It is selected by its title bar. A zone can bound the automatic arrangement.

## Footprint and graphics

- Each device is drawn at the **size of the part record** (width, height, depth), with its tag inside. Without part dimensions, the footprint is **unknown**: dotted "?" marker with the tag below it, flagged "Dimension inconnue" (unknown dimension); no value is invented.
- A generic graphic per family (circuit breaker, contactor, relay, terminal strip, power supply, PLC) is drawn from simple primitives; the family comes from the article's view key, otherwise from the words of its family or its designation. It is indicative and omitted when the outline is too small at the scale.

## Printing and PDF of the panel layout sheet

- A panel layout view placed on a sheet is printed and exported to PDF with its dimensions (overall dimensions and entered dimensions) and a **panel layout bill of materials** (tag, type, part, footprint) placed to the right of the views, in the free area of the frame. A table that does not fit is truncated by a line saying so; the export of the panel layout list gives the complete list.

## Multiple plates and multiple doors

- An enclosure has **1 to 16 mounting plates** and **1 to 16 doors** (fields "Number of mounting plates" and "Number of doors" of the enclosure form). All plates have the plate dimensions of the enclosure, all doors its external dimensions.
- Each element, each view and each dimension carries the **index** of its plate or door. A panel layout view shows a single plate or door; the view title names it ("Plaque 2" – plate 2) as soon as the enclosure has several. **Show the enclosure on the sheet** (`layout.view.place`) creates a view for each plate and each door that has none.
- Checks (overlap, clearance, margin, useful depth, rail) apply **plate by plate**: two elements at the same position on two plates do not overlap, and a rail of another plate does not carry the device. An element that designates a missing plate or door is flagged "Élément invalide" (invalid element). The panel layout list shows "Plaque 2" or "Porte 2" (door 2) when the enclosure has several.
- The number of plates or doors cannot be reduced while the one being removed carries an element, a view or a dimension: nothing is deleted silently.
- **Existing files**: a project created before this version is read as an enclosure with one plate and one door; no element is modified on opening. The file only writes the new fields at the next save.

## Automatic arrangement: vertical rails and front face

- The form of the **automatic arrangement** chooses the **face** (mounting plate or front face), the **index** of the plate or door, the **direction of the rails** (horizontal or vertical) and, with a zone, to arrange only the **devices assigned to the zone**.
- **Vertical rails**: devices are stacked along rails placed vertically, arranged in columns following the existing ones; the vertical rails already placed are completed before new ones are created. Same algorithm as the horizontal rails (gaps, margins, useful depth, vertical ducts).
- **Front face**: pushbuttons, indicator lights and HMIs (family read from the article's view key, otherwise from its family or designation) are arranged in a grid on the chosen door, without rail, duct or depth check; those that do not fit are listed with the reason. Without an explicit choice of objects, the plate arrangement no longer takes these front-face devices (they await their door arrangement).

## Zones linked to devices

- Zone membership is either **assigned** (command `layout.zone.assign`: select the zone and placed devices, or an object from the "To place" list, then run the command; running it again removes the devices already assigned) or **calculated** (the centre of a placed device's footprint is inside the zone). Membership is the union of the two; the assignment, which may target a device not yet placed, is stored in the attribute "zone.members" of the zone (no migration).
- Used as a **filter**: "Only devices assigned to the zone" in the automatic arrangement places these devices in the zone and leaves the others.

## Cable duct fill

- The **fill rate** of each cable duct is displayed below it in the view (red above the threshold), given in the log by **Check the panel layout** (`layout.check`) and flagged "Goulotte trop remplie" (duct too full) above the threshold.
- **Attaching wires**: for each link between two devices (or terminal strips) placed on the same plate, an orthogonal L-shaped path connects the footprint centres (two variants; the one crossing the most ducts is kept); the wire is counted in **all the cable ducts that this path crosses**. Two devices aligned without a duct between them: wire not attached (counted in the summary). **Manual attachment**: select a duct then **Wire → duct…** (`layout.duct.attach`), enter the wire number as shown on the schematic (re-running it with the same number detaches the wire). A wire attached to at least one duct of its plate or door uses **only** those ducts (the L-shaped path no longer applies to it); a wire without a number cannot be attached. The attachment is stored in the attribute "duct.wires" of the duct (no migration).
- The fill rate is also **printed and exported to PDF** under each duct, with the same value as on screen.
- **Wire section**: that of the connection line when known (cable core); otherwise the **assumed section** from the settings (1.5 mm² by default), flagged in the log ("dont N de section supposée" – N of them with an assumed section). The **outer diameter** comes from the table `assets/wires/conductor-outer-diameters.json` (field `source`, mention "À VALIDER par un électricien/BE avant usage réel"). The table section immediately above is taken for an intermediate section; beyond the table, the wire is ignored and counted as "diamètre inconnu" (unknown diameter).
- Rate = Σ π·d²/4 of the wires / (height × depth of the duct, walls ignored). **Duct fill settings** (`layout.ductfill.settings`): threshold (70 % by default, usual value to be validated) and assumed section, saved in the project settings. **No rate is presented as compliant with a standard**: indicative calculation to be validated by an electrician or a design office.
- Estimated wire lengths also exist (`wire.length.calc`): they refuse two ends on two different plates or doors. When the wire uses a duct (manual attachment or L-shaped path), the length follows the path end → duct → end (Manhattan distances, + the reserve per end), and the log line is marked "estimée via N goulotte(s)" (estimated via N duct(s)): indicative value, never less than the direct path.

## Changing an element's plate or door

- **Change plate/door…** (`layout.item.sheet`): select one or more elements of the view, choose the destination plate or door (of the same enclosure, which must exist). The position in mm on the face is kept; a rail carries the devices placed on it, a device left without its rail is detached. A single undo step; the checks and fill rates are recalculated (verify overruns and overlaps on the destination face). Dimensions are not moved.

## Enclosure: plates, side views, drilling, thermal

- **Plates of different sizes** (`layout.plate.size`, **Plate size**): plate 1 has the enclosure's dimensions; each plate 2 to 16 can get its own width × height (at most the enclosure's). Checks, view, automatic arrangement and the placement tool use the size of the plate concerned; an element sticking out of a smaller plate is reported "Outside the face". Storage: enclosure attributes "plate.size.N". Doors keep the enclosure's dimensions.
- **Wire length between two plates/doors**: set a **link point** per plate/door (`layout.sheet.link`, **Link point**): position in face millimetres of a hinge or cable gland, plus an added passage length (default 0). A wire between two plates/doors of the same enclosure goes through each one's link point: length = Manhattan distance device → point + passage + point → device + allowance per end, marked **estimated** ("estimated via the link point"). Without a point on one of the two, the row stays "not computable": no value is invented. Storage: enclosure attributes "link.F.N" / "link.P.N" and "link.gap". Entered values without a normative source: to be validated by an electrician/engineering office before real use.
- **Side views** (`layout.view.side`, **Side views**): places the left, right and top views on the layout sheet (same scale, side by side). Depths come from the articles (or entered dimensions): plate at the back, door at the front; left view: back on the left; right view: front on the left; top view: back at the top. An element whose depth is unknown **is not drawn**: it is marked "?" and counted in the legend. The plate's position in the enclosure is not known: by default it is aligned top left (stated in the legend); the enclosure attribute "plate.offset" ("x;y" in mm) shifts it. The views print and export to PDF like the others.
- **Door drilling**: the cut-out of each device, terminal strip or PLC placed on a door is **read from the article** (characteristic "Perçage" or "Découpe": "22.5" or "Ø22.5 mm" = round; "30 x 40" or "92 × 138 mm" = rectangular), centred on the device footprint (assumption to be validated). Missing or unreadable characteristic, or unknown footprint: row **reported**, no default value. **Drilling plan** (`layout.view.drilling`): one view per door with the cut-outs at their position and size, "?" for devices without a known cut-out. **Export drilling** (`layout.drilling.export`): Excel, CSV or PDF (plan on page 1), with the source and the warning as a banner.
- **Simplified thermal estimate** (`layout.thermal`, `layout.thermal.settings`, `layout.thermal.export`): **non-compliant estimate, to be validated by an electrician/engineering office before real use** (neither IEC/TR 60890 nor IEC 61439-1 § 10.10). Each device's **power loss** is read from the article (characteristic "Puissance dissipée", "Pertes" or "Dissipation", in W, multiplied by the quantity) and summed per enclosure; an article without a value is reported and the sum becomes a lower bound ("≥"). The **temperature rise** is only estimated when the user enters the exchange coefficient **k** (W/(m²·K), taken from the enclosure maker's documentation, no default) and the mounting (floor-standing or wall-mounted): ΔT = P / (k × A), A = outer surface 2·(W·H + W·D + H·D) minus the faces that do not exchange (bottom; bottom and back when wall-mounted), steady state, natural convection. Worked example: 800 × 2,000 × 400 mm floor-standing enclosure, k = 5.5, P = 300 W: A = 5.12 m², ΔT = 300 / 28.16 = 10.65 K. Order of magnitude only.
- **Ventilation and cooling** (in `layout.thermal.settings`): also enter the ambient temperature and the maximum inside temperature (°C). The thermal estimate then says whether natural convection is enough, otherwise the minimum airflow of a filter fan (m³/h) and the minimum power of an air conditioner (W). Balance used: heat removed through the enclosure Qe = k × A × (Tmax − Tamb); air conditioner ≥ P − Qe; fan ≥ 2.985 × (P − Qe) / (Tmax − Tamb), where 2.985 = 3,600 / (1.2 × 1,005) for air around 20 °C at sea level. When the ambient air is hotter than the inside maximum, only air conditioning is offered. Worked example: P = 1,000 W, k × A = 11 W/K, 25 °C ambient, 35 °C maximum: Qe = 110 W, air conditioner ≥ 890 W or fan ≥ 266 m³/h. Altitude, humidity and filter clogging are not taken into account: to be validated by an electrician/engineering office.
- Side views and the drilling plan are stored as layout views with the "projection" member: **file format v4** (a v3 file opens unchanged; a v4 file is refused by an earlier version of the software).

## Panel layout window

- The commands **Assign to zone**, **Duct fill…**, **Change plate/door…** and **Wire → duct…** have their button in the panel layout window, in addition to the menu.

## Limits

- Clearance distance checking (`layout.clearance.check`) not available; the checks remain geometric on entered thresholds, **neither IEC 61439 nor clearance distance**.
- Reports (not yet implemented): plates of different dimensions in the same enclosure; manual attachment of a wire without a number; wire length between two plates or doors.
- The automatic arrangement performs no thermal calculation and does not optimise accessibility.

## Doors, side views and cut-outs

- **Door size**: a door can be smaller than the cabinet (width × height in mm). If not set, it keeps the cabinet size. The overflow check, the drilling plan and the exports use this size.
- **Side and top views**: each device gets a depth dimension and a position dimension (at most 12 per series; beyond that, a note says so).
- **Cut-out rotation**: the cut-out follows the device rotation (at 90° and 270°, width and height are swapped). A cut-out extending beyond its door is flagged. The exported drilling plan adds the columns "Rotation (°)", "Placed cut-out (mm)" and "Door dimensions (mm)".
- **Door position**: a door smaller than the cabinet is placed on the front face (X from the left edge, Y from the top edge of the cabinet, in mm, top-left corner of the door). If not set, it stays at the top left (0; 0), as before. A door that would extend beyond the cabinet is refused, including when it is enlarged later. The top and side views draw the devices of each door at its place (two doors side by side no longer overlap); the front view and the drilling plan of a placed door carry the note "Porte n en (x ; y) mm". The exported drilling plan adds "Door position (mm)" and "Centre in the cabinet (mm)". The position is a cabinet setting, removed with the door when the number of doors is reduced.
- **Door overlap**: two placed doors (own position or size) whose rectangles overlap are reported by the layout check ("Portes qui se chevauchent") without preventing the file from opening; **Door size** and **Door position** refuse to create a new overlap, and the side and top views draw the outline of each placed door at its position.
- **Cut-out offset**: if the article has the characteristic "Décalage découpe" (or "Décalage perçage") in the form "dx;dy" in mm (X to the right, Y downwards, device not rotated), the cut-out centre is shifted by that amount from the device centre and the offset turns with the device. Without this characteristic, the cut-out stays centred. An unreadable value is flagged (cut-out not placed), never ignored. Take the value from the manufacturer's data sheet and have it validated.
