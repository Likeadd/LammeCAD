# Macros (esquemas tipo)

Una macro es un fragmento de esquema reutilizable, ya cableado y designado, que se coloca con un clic: arranque de motor, circuito de mando, piloto, alimentación… Incluye los símbolos, hilos, textos, formas, componentes (con sus referencias de artículos y propiedades), las regletas de bornes y bornes vinculados, los cables y sus conductores.

**Advertencia**: las macros incluidas son esquemas de principio con artículos `DEMO-…` ficticios; sus valores son orientativos y están marcados «À VALIDER par un électricien/BE avant usage réel» (a validar por un electricista/oficina técnica antes de cualquier uso real).

## Espacio Macros

- Interfaz depurada: botón **Macros** del carril (bajo Símbolos). El panel muestra las miniaturas, un campo de búsqueda (nombre, categoría, descripción; se ignoran acentos y mayúsculas) y el botón ★ que solo conserva los favoritos.
- Interfaz clásica: **Inserción › Insertar una macro** (`macro.insert`, **Ctrl+Shift+M**) sin macro elegida abre el panel en una ventana.
- Doble clic o Enter: inserta la macro; **arrastrar** una miniatura sobre la hoja la coloca en el punto de soltado (valores por defecto de las variables).
- Clic derecho: insertar, añadir/quitar de favoritos, modificar, renombrar, eliminar, exportar. Las **macros iniciales** son de solo lectura (se pueden exportar y luego reimportar la copia para modificarla).

## Macros iniciales

| Macro | Contenido |
|---|---|
| Arranque directo de motor | referencias L1/L2/L3, guardamotor, contactor, regleta -X1, cable 4G, motor M 3~, y mando marcha/paro con autorretención en el mismo contactor (referencias 24V/0V) |
| Arranque de motor con variador | referencias L1/L2/L3, guardamotor, variador, regleta -X1, cable 4G, motor M 3~ |
| Mando marcha/paro con autorretención | paro (NC), marcha (NA), contacto 13-14 del contactor, bobina |
| Parada de emergencia | seta NC entre 24V y una referencia de salida (variable `SORTIE`, por defecto 24V-AU) |
| Piloto de señalización | piloto entre 24V y 0V, etiqueta como variable |
| Alimentación 24 V | referencias L1/N, interruptor automático 2P, fuente conmutada, referencias 24V/0V |
| Arranque con inversión de giro (Départ moteur inverseur) | guardamotor, dos contactores (fases L1 y L3 cruzadas), regleta, cable, motor, mando de ambos sentidos con enclavamiento eléctrico |
| Arranque estrella-triángulo (Départ moteur étoile-triangle) | contactores de línea, estrella y triángulo, relé temporizado, motor de seis bornes, mando |
| Arranque con arrancador suave (Départ moteur démarreur progressif) | guardamotor, contactor, arrancador suave, regleta, cable, motor, mando |
| Bomba de elevación (Pompe de relevage) | salida de motor protegida, mando por flotadores, pilotos |
| Alumbrado con telerruptor (Éclairage par télérupteur) | interruptor automático, telerruptor, pulsadores en paralelo, lámparas |
| Parada de emergencia con relé de seguridad (Arrêt d'urgence avec relais de sécurité) | parada de emergencia de dos canales, relé de seguridad, rearme, contactores supervisados |

Estos esquemas son indicativos: hágalos validar por un electricista o una oficina técnica antes de cualquier uso real.

## Insertar una macro

1. Elegir la macro; si tiene variables (potencia, etiqueta, artículos…), un formulario propone sus valores por defecto.
2. El símbolo fantasma sigue al cursor, ajustado a la cuadrícula: **R** / **Shift+R** gira, **M** da la vuelta (simetría), **Esc** cancela.
3. Un clic coloca la macro en **un único paso de deshacer** (Ctrl+Z la quita por completo).

Reglas aplicadas al colocar:

- **Designaciones**: los equipos reciben las siguientes designaciones libres según las reglas de designación del proyecto (una designación «-Q?» o «-KM?» siempre está por asignar). La bobina, los polos y los contactos de un mismo contactor conservan **la misma** designación. Las letras escritas en la macro se conservan cuando precisan la del símbolo («-KM?» en una bobina K da KM1, que pasa a ser el código de función del componente), salvo en esquema ANSI o si el proyecto traduce la letra. Una macro creada sin renumeración conserva sus designaciones si están libres; un componente sin símbolo conserva su designación si está libre (no se renumera).
- **Regletas de bornes**: su designación sigue la misma plantilla que los equipos («-X1» en la macro = regleta X n.º 1 del proyecto: X1 o -X1 según la plantilla). Una regleta existente con esa designación y del mismo tipo (regleta o conector, macho o hembra) recibe los bornes a continuación, numerados tras los suyos; de tipo distinto, se crea una nueva regleta con la siguiente designación libre, con una advertencia. Una designación «-X?» crea siempre una nueva regleta. En la hoja, el primer borne vinculado muestra la denominación completa («-X1:1») y los siguientes su número («:2»).
- **Cables**: designación según la misma plantilla; «-W?» o una ya utilizada toma la siguiente libre; los conductores siguen a los nuevos hilos. La sección puede proceder de una variable (atributo `macro.crossSection` del cable, p. ej. `{{SECTION}}`: número > 0 y ≤ 1000 mm², si no se rechaza); un texto `{{@CABLE}}` (o `{{@CABLE2}}`…) se convierte en la etiqueta del cable generada a partir de la entidad («-W1 H07RN-F 4G2,5 mm²») en el momento de la colocación.
- **Hilos**: colocados sin número; numerados de inmediato si el ajuste «Numerar los hilos automáticamente» está activo — como la herramienta Hilo, este ajuste numera también los demás hilos sin número del proyecto, en el mismo paso de deshacer. Los números de hilo se separan de las uniones y los extremos (pantalla y papel). Los potenciales se recalculan.
- **Referencias**: su etiqueta se conserva, por lo que se unen a los potenciales del mismo nombre del proyecto (L1, 24V…).
- **Artículos**: las referencias se conservan (o se sustituyen por el valor de la variable).

## Crear una macro

1. Seleccionar el fragmento de esquema en la hoja (símbolos, hilos, textos; los bornes y cables vinculados los siguen automáticamente).
2. **Inserción › Crear una macro…** (`macro.create`), también en la minibarra de la selección.
3. Indicar el nombre, la categoría, la descripción, el punto de inserción (esquina inferior izquierda, superior izquierda o centro) y la renumeración de las designaciones.
4. **Variables**: escribir `{{NOM}}` en un texto, una designación, un atributo o una referencia de artículo antes de crear la macro; cada token se convierte en una variable cuyo valor por defecto se introduce. `macro.edit` modifica después las etiquetas y los valores por defecto.

La macro se guarda en `%APPDATA%\LammeCAD\macros` (archivo `.vmacro`); el proyecto no se modifica. `macro.import` y `macro.export` intercambian archivos `.vmacro`; un archivo importado se verifica por completo (tamaño, estructura, referencias) y se rechaza con un mensaje si no es válido.

## Generar hojas desde una tabla

**Inserción › Generar hojas desde una tabla…** (`folio.generate.table`) crea arranques en serie desde un archivo Excel (.xlsx) o CSV.

- Una línea = una macro colocada. La columna **macro** indica el nombre de la macro (biblioteca o macros iniciales); sin esta columna, se pide el nombre y vale para todas las líneas.
- Las demás columnas cuyo encabezado es el nombre de una variable de la macro la rellenan (`DEPART`, `PUISSANCE`, `SECTION`…; se ignoran llaves, mayúsculas y acentos). Una celda vacía conserva el valor por defecto de la macro.
- Colocación automática, no configurable: las macros se colocan una al lado de otra en la zona libre de la hoja (fuera del marco y del cajetín); se crea una hoja nueva cuando la siguiente ya no cabe. La designación sigue las reglas del proyecto.
- Una vista previa enumera las hojas y designaciones que se van a crear y los errores línea por línea (macro desconocida, valor rechazado, macro demasiado grande, fórmula de Excel rechazada). Las líneas con error se ignoran, las demás se generan.
- Todo es un único paso de deshacer. 500 líneas como máximo por generación.

## Generar el proyecto desde una descripción XML

**Insertar › Generar el proyecto desde una descripción XML…** (`project.recipe.run`) crea hojas y macros desde un archivo XML editable (escrito a mano o por otra herramienta). **Guardar una plantilla de descripción XML…** (`project.recipe.template`) escribe un ejemplo de la estructura.

- Raíz `<lammecad-project version="1">`; `<property name="name|client|job" value="…"/>` rellena el proyecto.
- `<group name="…">` agrupa elementos `<folio name="…" title="…">` (el grupo pasa a ser la sección del dossier). Cada `<macro name="…">` se coloca una junto a otra; se crea una hoja de continuación si hace falta. `<var name="…" value="…"/>` fija una variable.
- `<option-point name="…" macro="…"/>` dentro de una macro coloca una submacro en ese punto de opción (la submacro debe llevar el filtro del punto).
- Atributo `option="…"` en un grupo, hoja, macro o punto de opción: el elemento solo se genera si la opción está marcada (proyectos «estándar + opciones»).
- Vista previa con los errores por línea del archivo y un solo paso de deshacer. DTD y entidades rechazadas; 500 hojas y 2 000 macros como máximo.

## Macros del proyecto

Una macro puede **incrustarse en el archivo del proyecto**: viaja con él y permanece idéntica en otro equipo. En el panel Macros, fuente **Proyecto** (al principio de la lista); una macro del proyecto oculta la macro de la biblioteca o inicial del mismo nombre.

- `macro.create.project` crea una macro del proyecto desde la selección (mismos campos que `macro.create`, no se escribe nada en la biblioteca de usuario).
- `macro.project.save` copia la macro elegida (biblioteca o inicial) en el proyecto.
- `macro.delete` retira una macro del proyecto.
- `macro.rename` y `macro.edit` renombran y modifican (categoría, descripción, variables) una macro del proyecto **in situ**: la misma entrada, sin eliminar y volver a crear; las ocurrencias colocadas siguen el nuevo nombre y permanecen «al día» (el nombre, la categoría y la descripción no forman parte de la huella de la macro).
- `macro.replace` (**Reemplazar el contenido de la macro desde la selección**) reemplaza el contenido de una macro del proyecto o de la biblioteca por la selección de la hoja; nombre, categoría, descripción y variables se conservan.
- Creación, adición, reemplazo, cambio de nombre y retirada son pasos de deshacer del proyecto. 32 macros como máximo, 1 MiB cada una; el archivo de proyecto las vuelve a verificar al abrir como un archivo de macro importado y rechaza el contenido no válido.

## Macros multihoja

**Inserción › Crear una macro desde hojas completas…** (`macro.create.folios`) crea una macro desde todo el contenido copiable (sin contenido generado) de varias hojas: introducir los números (`3-5` o `2,4`), el nombre y el destino (proyecto o biblioteca). Una hoja sin contenido copiable se ignora. Los equipos repartidos en varias hojas (bobina en una hoja, contactos en otra) siguen siendo **un único equipo**. El punto de inserción se ajusta en la primera hoja; las demás hojas conservan las mismas coordenadas.

Al insertar, la primera página se coloca en la hoja activa; las siguientes se **crean a continuación** (números desplazados al mínimo, mismo formato y mismo paso de cuadrícula que la hoja de colocación, nombre y título tomados de la macro). Las referencias de hoja, las referencias cruzadas, las designaciones y los números de hilo se recalculan; todo es **un único paso de deshacer**. **Macro desde una selección por hoja.** Cuando solo una parte de cada hoja debe entrar en la macro:

1. en la primera hoja, seleccionar los elementos y luego **Inserción › Añadir la selección de la hoja a la macro en curso** (`macro.sources.add`); la primera hoja añadida es la **página 1**;
2. pasar a la hoja siguiente, seleccionar, volver a añadir (hasta 32 hojas). Añadir una segunda vez la misma hoja **reemplaza** su selección sin cambiar su lugar; **Vaciar las selecciones de la macro en curso** (`macro.sources.clear`) empieza de cero;
3. **Inserción › Crear una macro desde las selecciones memorizadas…** (`macro.create.sources`) pide el nombre, la categoría, la descripción, el punto de inserción, la designación y el destino (proyecto o biblioteca).

Las selecciones memorizadas no se guardan: desaparecen al cerrar el proyecto y una vez creada la macro. Un rechazo (nombre no válido, contenido generado, hoja eliminada) las conserva.

**Símbolo fantasma de colocación.** Para una macro multihoja, el fantasma muestra la **página 1** y una etiqueta «+N hoja(s)» junto al cursor (las páginas siguientes se crean al hacer clic). La etiqueta no tiene ningún efecto sobre la colocación.

## Actualizar las ocurrencias

Una macro colocada desde la interfaz (herramienta de colocación, arrastrar y soltar, `macro.insert`) registra una **ocurrencia vinculada**: nombre de la macro, huella de la versión colocada, hojas, entidades creadas, desplazamiento / giro / simetría de la colocación, valores de las variables, designaciones de los equipos, regletas de bornes y cables. La generación de hojas desde una tabla y las macros colocadas por script sin vínculo (`link` falso) no registran ninguna.

**Actualizar las ocurrencias de la macro** (`macro.occurrences.update`, macro elegida en el panel) reemplaza el contenido de cada ocurrencia cuya versión difiere por la versión actual de la macro, reproducida con los mismos parámetros de colocación, en **un único paso de deshacer**. Se conservan cuando es posible:

- las **designaciones** de los equipos, regletas de bornes y cables (releídas del dibujo: una designación modificada a mano se conserva si está libre); el artículo y los atributos de los componentes;
- los **números de hilo** de igual trazado;
- las **conexiones exteriores**: los hilos exteriores que tocaban un terminal o un extremo de hilo de la ocurrencia siguen conectados si la nueva versión tiene un terminal o un extremo en el mismo punto; si no, se señalan como perdidos;
- los destinos de implantación (`LayoutItem`) de los equipos encontrados.

Los **canales de E/S, bornes y conductores exteriores** que apuntan al contenido de una ocurrencia se **trasladan** a los nuevos símbolos: correspondencia por clave de macro (equipo de la macro, tipo de símbolo, rango por página, Y, X), terminal conservado si existe en el nuevo símbolo, hilo de conductor encontrado por su trazado; el número de vínculos trasladados figura en el informe. Basta un solo vínculo sin correspondencia para rechazar la ocurrencia (no se modifica nada).

El **informe** (panel Resultados) da, por ocurrencia, la actualización o el motivo del rechazo. Una ocurrencia permanece intacta y figura en el informe cuando: una de sus hojas se ha eliminado; un canal de E/S, un borne o un conductor exterior vinculado a su contenido **no tiene ninguna correspondencia** en la nueva versión; un equipo se comparte con contenido exterior; la validación rechaza el resultado. Una ocurrencia cuyo contenido se ha eliminado por completo pierde su vínculo. Si la nueva versión tiene menos páginas, las hojas sobrantes permanecen, vacías, y se señala.

## Variantes, filtros y puntos de opción

- **Variantes, filtros y puntos de opción de la macro** (`macro.smart.edit`): familia de variantes, filtros (separados por «,») y puntos de opción con el formato `nombre@x,y:filtro` (posiciones en mm en el sistema de la macro, separados por «;»).
- **Filtrar las macros** (`macro.filter`): solo las macros con el filtro elegido quedan en el espacio Macros.
- **Cambiar de variante** (`macro.variant`): seleccione un objeto colocado por una macro y elija otra macro de la misma familia. Se conservan la colocación, los valores de las variables y las designaciones con la misma clave; un solo paso de deshacer.
- **Colocar una opción de la macro** (`macro.option.fill`): elija un punto de opción de la ocurrencia seleccionada y luego una macro con el filtro del punto; se coloca en ese punto con la misma rotación y simetría.

## Etiquetas de terminales por instancia

Un símbolo colocado puede llevar sus propias etiquetas de terminales (contactos sucesivos 13-14, 23-24…). En el **Inspector**, sección **Conexiones**, cada terminal tiene una línea «Etiqueta terminal X» modificable: una etiqueta de 16 caracteres como máximo sustituye a la de la definición solo para ese ejemplar (un paso de deshacer); vaciarla restablece la de la definición. La etiqueta de la instancia aparece también en la línea «Terminal …» del inspector y en las líneas de anomalías del panel Resultados («terminal no conectado»…). La definición del símbolo nunca se modifica.

## Limitaciones

- El vínculo de una ocurrencia es una entidad del proyecto (`macroOccurrence`): un proyecto que contiene alguna ya no se abre en una versión anterior del software (tipo de entidad desconocido). 4 000 ocurrencias como máximo por proyecto.
- Una macro multihoja colocada por una versión anterior del software se lee como una macro de una sola hoja (todas las entidades en la hoja de colocación).
- Los equipos de una ocurrencia se encuentran por su designación en la macro y su posición (rango geométrico): una versión que reorganiza en profundidad el equipo puede perder su designación.
- Los autómatas y canales de E/S no se incluyen (su número se señala al crear).
- La miniatura se recalcula al mostrarse (no se almacena ninguna imagen en el archivo).
- La etiqueta `{{@CABLE}}` se escribe al colocar: no sigue una modificación posterior del cable.

## Grabar y reproducir comandos

Distinto de las macros de esquema anteriores: **Herramientas › Grabar comandos** (`macro.record`) anota los comandos que ejecuta (menús, atajos, botones) con su parámetro simple (texto, sí/no, número); vuelva a ejecutarlo para detener y guardar la secuencia en un archivo `.json`. Los clics de dibujo no se graban, y un comando ejecutado mediante un formulario volverá a abrir ese formulario al reproducirse.

**Herramientas › Reproducir comandos grabados** (`macro.run`) reproduce la secuencia de la sesión o un archivo. Un archivo se comprueba (formato, tamaño, comandos conocidos por esta versión) y la lista de comandos se muestra antes de ejecutar nada. Cada comando conserva su propio paso de deshacer; la reproducción se detiene en el primer comando imposible en el estado actual del proyecto. Por seguridad, un texto (ruta de archivo…) o un sí/no leído de un archivo nunca se transmite: el comando vuelve a preguntar; solo se conservan los números. Un comando que falla también detiene la reproducción.
