# Drawing automation

LammeCAD reads the references of your article base and uses them to draw, size and check. The choices it offers are an **aid**: they must be validated by an electrician or a design office before any real use.

## A motor feeder in three entries

**Insert** menu, **Assisted motor feeder…** (`auto.motor.feeder`):

1. Enter the motor name, its power and its starting method: direct, reversing, star-delta, soft starter or variable speed drive.
2. LammeCAD shows the current, the motor circuit breaker, the contactor or the drive, and the cable cross-section.
3. Confirm, then click on the sheet: the power and control circuits are drawn with their references.

If you know the current on the motor nameplate, enter it: it replaces the indicative value of the table. With no preferred manufacturer, LammeCAD prefers a complete feeder of a single brand.

## The whole schematic from a list

**Insert** menu, **Schematic from the list of loads…** (`auto.installation`). Add your loads one by one, or read an Excel or CSV table whose columns are, in order: name, power, starting method or use, current, cable length in metres. The last two are optional. The equipment is chosen as you type. **Draw the schematic** creates one sheet per motor, with the 24 V supply and the emergency stop if you keep them ticked. A single undo removes everything.

The emergency stop drawn cuts the supply of the control circuits. It does not replace a safety study of the machine. A variable speed drive is cut by its line contactor; its run command, settings and safety input remain to be completed from its manual.

### Lighting, sockets and heating

The **Starting method or use** column also accepts lighting, sockets, heating and three-phase socket. LammeCAD then chooses a 30 mA protection: a residual current breaker, otherwise a residual current switch followed by a circuit breaker. The circuits are drawn side by side, with terminals, cable and protective conductor, and spread over the three phases. Too much power for one circuit is reported: split it into several lines.

### Cable length and voltage drop

Enter the cable length, in the assisted motor feeder or in the list: LammeCAD calculates the voltage drop and increases the cross-section if it exceeds 5 %, or 3 % for lighting. The length is written on the cable drawn. Without a length, the cross-section is calculated for the current only, and the window says so.

## Suggestions

**Check** menu, **Suggestions for the schematic…** (`auto.proposals`). The window stays open while you draw and reports:

- a motor circuit breaker whose range does not include the motor current;
- a contactor that is too small, or a coil supplied at a voltage other than its own;
- a motor cable smaller than the calculated cross-section, or too long for its cross-section if its length is entered;
- a device without a reference, a coil without a contact, a motor without a power.

**Show** displays the device on its sheet. The button on the right corrects, or opens the window that lets you do it. **Apply all** corrects in a single undo step.

## What each reference brings

As soon as you choose a reference, its rating, setting range, coil voltage and contacts are copied to the device. A value you typed yourself is never replaced. For an older project: **Components** menu, **Copy the reference data to the schematic** (`auto.reference.sync`).

To finish a contactor or a relay, select its coil, then **Place the remaining contacts of the device** (`auto.device.complete`): each click places the next contact, and the tool stops when the reference has none left.

**Insert by article** (`article.insert`) also works with a reference imported without a drawing: the symbol comes from its category and its poles.

## Limits

- The currents come from an indicative table (IEC 60947-4-1 annex G, 4 poles, 50 Hz): the motor nameplate takes precedence.
- The ratings and cross-sections of lighting, socket and heating circuits are the usual values of the French standard NF C 15-100, for cos φ = 1. The number of points per circuit is not checked.
- The voltage drop is calculated from the board to the load, copper cable, with cos φ = 0.85 for a motor and 1 for a circuit. The drop upstream of the board and the drop while a motor starts are not counted.
- The limits of 5 % and 3 % are those of an installation supplied by the public network.
- Coordination and breaking capacity are not checked.
- The control circuits of the feeders drawn use 24 V DC.
- Data missing from an article sheet stays missing: it is never guessed.
