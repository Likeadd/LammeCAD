# Dibujo rápido

Funciones para trazar un esquema de forma rápida y limpia. Cada una es **un único paso de deshacer** (`edit.undo`). Los atajos son los predeterminados; se cambian en `env.shortcuts.config` y la lista completa está en [Atajos de teclado](raccourcis.md).

## Colocar un símbolo sobre un hilo

Con la herramienta **Insertar un símbolo** (`symbol.insert`), el símbolo fantasma que sobrevuela un hilo adopta la orientación del hilo (contacto, bobina, borne, fusible…); al hacer clic, el hilo se **corta bajo el símbolo** y sus dos mitades se conectan a los terminales de paso. Un contacto de tres polos corta un hilo por polo. Un número de hilo introducido permanece en la primera mitad; si la numeración automática de hilos está activa, los hilos se renumeran de inmediato, **en el mismo paso de deshacer** que la colocación.

- **Alt** mantenido durante el clic coloca el símbolo sin cortar el hilo.
- **Ajustes › Dibujo › «Cortar el hilo al colocar un símbolo sobre él»** (clave de ajuste draw.insert.onwire) desactiva el corte para todas las colocaciones; el comando `draw.insert.onwire.toggle` alterna el ajuste (sin atajo por defecto). El ajuste se guarda en las preferencias de interfaz (nunca en el proyecto).
- Un símbolo cuyo terminal cae sobre un terminal existente se engancha primero a él (los terminales tienen prioridad sobre cualquier otro punto de ajuste).
- Solo se corta un hilo ortogonal, y únicamente si los dos terminales de paso caen sobre el mismo segmento.

## Ajuste a la cuadrícula independiente

- `view.snap.toggle` (`F9`): cuadrícula para hilos y formas (comportamiento histórico).
- `view.snap.symbols.toggle` (`Shift+F9`): cuadrícula para el **material** (colocación y desplazamiento de símbolos). Desactivada, el símbolo se coloca libremente, pero sus terminales siguen ajustándose a terminales, extremos de hilos y puntos medios vecinos.
- `view.snap.text.toggle` (`Ctrl+F9`): cuadrícula para los textos.

Tecla rápida **`G`** (`view.snap.quick`): activa o desactiva el ajuste a la cuadrícula, como `F9`, y muestra un breve mensaje en la barra de estado («Cuadrícula: activada, paso 5 mm»). Mantenida más de 0,4 s, solo actúa mientras se pulsa: al soltarla vuelve el estado anterior.

**`Mayús+G`** (`view.grid.step.next`): paso de cuadrícula siguiente del folio activo (1 / 2,5 / 5 / 10 mm), guardado con el folio y anulable. La cuadrícula mostrada se aclara sola al alejar el zoom.

**Ajuste al centro de las columnas del marco** (`view.snap.frame.toggle`, sin atajo por defecto): al colocar o mover un símbolo, el punto de inserción se cala en el centro de la columna (y fila) del marco más cercana, a menos de un paso de cuadrícula. Desactivado por defecto.

Los tres ajustes se guardan en las preferencias de interfaz (nunca en el proyecto). Si la cuadrícula general (`F9`) está desactivada, no se aplica ninguna cuadrícula.

## Hilos múltiples

**Hilos múltiples** (`draw.wire.multi`, `Shift+W`) traza de un solo gesto un juego de conductores paralelos: **L1 L2 L3**, **L1 L2 L3 N**, **L1 L2 L3 N PE** o **L+ M**. El formulario pide el juego y el **paso** (1 a 100 mm, 5 mm por defecto; 10 mm para coincidir con los polos de un contactor tripolar).

El gesto es el de la herramienta Hilo (codos en L, `Ctrl` = primero vertical, clic sobre un terminal o `Enter` para terminar, `Esc` para cancelar). El primer conductor sigue al cursor, los demás se desplazan **a la izquierda del sentido de trazado** y los codos permanecen paralelos. Cada conductor recibe la clase de hilo de su función (potencia, neutro, PE, mando CC +, 0 V) y el color IEC 60757 de esa clase; los conductores creados quedan seleccionados. Las clases y los colores son convenciones de dibujo: **À VALIDER** (por validar) por la oficina técnica.

## Repetir a paso constante

**Repetir a paso constante…** (`edit.repeat.array`, `Ctrl+Shift+D`) copia la selección N veces (1 a 200) con un paso horizontal y vertical en mm (propuesta: anchura de la selección más un paso de cuadrícula). Las designaciones en conflicto reciben los siguientes números libres según las reglas del proyecto (`-K1` → `-K2`, `-K3`…), como al pegar. Los **bornes** cuyo nivel apunta a un símbolo repetido se reproducen para cada copia, en la misma regleta, con el **número incrementado** (`5` → `6`, `7`…: el número final, en el primer número libre de la regleta; `X-9` → `X-10`). Un número sin cifra final (`PE`, `N`) da una copia sin número, que se señala. Las copias quedan seleccionadas. Para una copia simple desplazada, `edit.duplicate` (`Ctrl+D`); para reinsertar el último símbolo, `symbol.last` (`Shift+S`).

## Contacto desde una bobina

Seleccione la bobina (o uno de los contactos) de un equipo designado y después **Colocar un contacto del equipo…** (`contact.from.coil`, `Shift+C`). La lista propone un contacto por tipo (NA, NC, conmutado, potencia) tomado de la biblioteca de la norma de la bobina, con el número ya colocado y la capacidad declarada (atributo `contacts`, p. ej. `2NO+1NF`); un tipo cuya capacidad se ha alcanzado ya no se propone, un tipo sin capacidad declarada sigue propuesto. El contacto se coloca como un símbolo normal (giro `R`, simetría `M`, corte de un hilo sobrevolado), pero **se une al equipo**: designación heredada, referencia cruzada bobina/contactos actualizada.

**Etiquetas de terminales de contactos sucesivos** (IEC 60445 / EN 50005): la cifra de orden (orden del contacto entre los contactos auxiliares del equipo) precede a la cifra de función de la definición: primer NA `13-14`, segundo NA `23-24`, luego NC `31-32`, conmutado `41-42-44`…; contactos de potencia: los polos se suceden (`1-2`, `3-4`, `5-6`…). Las etiquetas las lleva el **símbolo colocado** (atributos `pin.label.<broche>`), la definición de la biblioteca nunca se modifica; se reflejan en pantalla, en papel, en la tabla de contactos bajo la bobina y en las listas de conexiones. El primer contacto conserva las etiquetas de su definición. Convención de numeración: **À VALIDER** (por validar) por la oficina técnica.

## Alinear y distribuir

Sobre una selección de símbolos, textos y formas (los hilos conectados a los terminales siguen):

| Comando | Atajo |
|---|---|
| Alinear a la izquierda (`edit.align.left`) | `Alt+Shift+Left` |
| Alinear a la derecha (`edit.align.right`) | `Alt+Shift+Right` |
| Alinear arriba (`edit.align.top`) | `Alt+Shift+Up` |
| Alinear abajo (`edit.align.bottom`) | `Alt+Shift+Down` |
| Centrar horizontalmente (`edit.align.center.h`) | `Alt+Shift+H` |
| Centrar verticalmente (`edit.align.center.v`) | `Alt+Shift+V` |
| Distribuir horizontalmente (`edit.distribute.h`) | `Alt+Shift+J` |
| Distribuir verticalmente (`edit.distribute.v`) | `Alt+Shift+K` |

La alineación se hace sobre la envolvente de la selección; la distribución iguala los espacios entre envolventes (al menos tres elementos, los extremos no se mueven). El contenido generado se rechaza.

## Numeración y designación en directo

Ya disponibles: `wire.number.auto` y la opción «numerar los hilos al trazar» numeran los potenciales (un potencial fusionado recibe un solo número); la designación automática al colocar y al pegar sigue las reglas del proyecto (`tag.settings`). Los hilos colocados por una macro, un pegado o un corte sobre símbolo siguen las mismas reglas.

## Macros del proyecto

Véase [Macros](macros.md): `macro.create.project` y `macro.project.save` incrustan una macro en el archivo del proyecto; allí se describen las macros multihoja, la actualización de ocurrencias, la sustitución y el cambio de nombre.

## Dibujar más rápido

- **Hilo desde un borne**: con la herramienta de selección, un clic en un borne libre inicia un hilo; el clic siguiente (otro borne, un hilo o un punto) lo termina con un trazado ortogonal que rodea los símbolos. Esc lo abandona. Un borne ya conectado se selecciona como antes.
- **Guías de alineación**: al colocar o mover un símbolo, líneas de puntos unen sus bornes con los bornes alineados de otros símbolos.
- **Favoritos en las cifras**: `1` a `9` colocan el n-ésimo símbolo favorito de la biblioteca (clic derecho en un símbolo, Añadir a favoritos); `Ctrl+1` a `Ctrl+9` siguen siendo los símbolos recientes, `Intro` repite el último símbolo colocado (referencia siguiente asignada automáticamente), `S` abre la búsqueda rápida.
- **Folios modelo**: `folio.add.power` crea un folio con las barras L1, L2, L3, N y PE; `folio.add.control` un folio con 24 V arriba y 0 V encima del cajetín. Las barras son hilos numerados (número bloqueado) de la clase de hilo correspondiente.
- Ya disponibles: contacto colocado desde la bobina (`contact.from.coil`, `Shift+C`), hilos múltiples (`Shift+W`), colocación sobre un hilo que lo corta, unión al terminar un hilo sobre otro, copiar y pegar con renumeración de referencias.
