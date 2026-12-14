# Símbolos

## Insertar un símbolo

- **Insertar un símbolo** (`symbol.insert`, parcial): coloca un símbolo de la biblioteca en la hoja.
- **Explorar la biblioteca de símbolos** (parcial).
- La biblioteca contiene 581 símbolos en formato JSON, de ellos 421 IEC, 80 ANSI, 50 JIC y 30 ISO.

## Sustituir

- **Sustituir el símbolo** (`symbol.replace`): cambia el símbolo de un elemento conservando su designación, su componente, su posición y sus hilos. Los terminales se asocian por su nombre; si un terminal conectado ya no existe, la sustitución se rechaza salvo confirmación (los vínculos se desconectan entonces). Una ventana muestra los símbolos por su dibujo; primero aparecen los que conservan los hilos conectados.
- **Sustituir el componente** (`component.replace`): la misma operación sobre todas las ocurrencias de un símbolo en la selección, la hoja o el proyecto, en un paso de deshacer.

## Bibliotecas de símbolos

Una **biblioteca** es una colección de símbolos, bloques y macros. Cada proyecto elige las suyas: solo se propone su contenido en las listas y en la búsqueda.

- **Abrir**: `symbol.bases` (espacio Símbolos del carril, menú ≡ Inserción); para cambiar rápido, el botón situado arriba del panel Biblioteca.
- **Bibliotecas incluidas**: IEC, ANSI, JIC e ISO, de solo lectura. **Biblioteca personal**: sus símbolos, bloques y macros, en este equipo (no se ha movido nada). **Nueva biblioteca**: una por cliente, oficio o máquina. **Biblioteca compartida**: una carpeta de red o sincronizada que todo el equipo lee y amplía.
- **Casilla**: activa la biblioteca en el proyecto abierto (un paso de deshacer). Las flechas fijan la prioridad: con el mismo identificador gana la biblioteca más alta. La elección puede guardarse para los proyectos nuevos.
- **Contenido**: elegir Símbolos, Bloques o Macros y luego insertar, modificar o renombrar, copiar o mover a otra biblioteca, eliminar; Ctrl o Mayús + clic para tomar varios. La comparación muestra las diferencias entre dos bibliotecas.
- **Retirar** una biblioteca local aparta sus archivos en la carpeta `_retirees`; una compartida solo se olvida. Los símbolos ya utilizados siguen guardados en el proyecto.
- **Actualizar los símbolos del proyecto** (`symbol.project.update`): toma la versión de las bibliotecas tras confirmar. Un símbolo cuyo terminal conectado ha cambiado se deja igual y se señala.
- **Bloques y macros**: `block.create` y `macro.create` guardan en la biblioteca predeterminada; si hay varias bibliotecas suyas activas, el formulario permite elegir otra. Con el mismo nombre gana la biblioteca más alta.
- Un bloque o una macro **lleva consigo los símbolos personales** que faltan en la biblioteca de destino; un símbolo ya presente nunca se sustituye.
- Las macros iniciales siguen a la biblioteca IEC, cuyos símbolos utilizan. Cópielas en una biblioteca suya para modificarlas.
- En la carpeta de una biblioteca: símbolos en la raíz, subcarpetas `blocs` y `macros`.

## Modificar el dibujo de un símbolo colocado

`symbol.edit.drawing` (clic derecho sobre el símbolo) abre el editor. El destino es **solo este proyecto** o una biblioteca; una casilla sustituye todas las ocurrencias idénticas del proyecto. Un símbolo incluido nunca se modifica: lo sustituye una copia.

## Enlace y ficha técnica

- **Enlace** (`component.link.set`): dirección http(s) o documento (PDF, imagen, Word, Excel, DXF…). Un documento de la carpeta del proyecto se guarda con ruta relativa. `component.link.open` lo abre; un documento pide confirmación y un programa siempre se rechaza.
- **Ficha técnica** (`component.datasheet.open`): abre la dirección guardada en el artículo asignado.

## Crear o modificar un símbolo (editor de símbolos)

- **Nuevo símbolo** (`symbol.editor.new`): mosaico «Nuevo símbolo» del espacio Símbolos del carril, clic derecho en la biblioteca o menú ≡ Inserción. Abre el editor con un símbolo vacío.
- **Modificar una copia del símbolo** (`symbol.editor.copy`, clic derecho «Modificar una copia…»): copia cualquier símbolo (incluido o de usuario) con un identificador `user.…` libre. Un símbolo incluido nunca se modifica ni se sustituye.
- **Modificar el símbolo de usuario** (`symbol.editor.edit`, clic derecho «Modificar…»): solo para un símbolo `user.…`.
- **Herramientas**: selección, línea, polilínea (doble clic, clic derecho o Enter para terminar), rectángulo, círculo, arco (centro, inicio, fin en sentido horario), texto, terminal, punto de inserción. Cuadrícula mostrada con paso de 1 mm (5 mm resaltado), imantación a elegir 0,5 / 1 / 2,5 / 5 mm, rueda = zoom, botón central o Espacio + arrastrar = panorámica, «Encuadrar» = ver todo. El origen (punto de inserción) es la cruz azul.
- **Terminales**: siempre colocados sobre la cuadrícula de conexión de 5 mm (una selección que contiene un terminal se desplaza de 5 en 5 mm). Identificador, etiqueta de borne (A1, 13…), posición y tipo se ajustan en la pestaña **Propiedades**.
- **Propiedades**: coordenadas, radio, ángulos, texto, altura, relleno y grosor de la primitiva seleccionada; una entrada no válida se rechaza.
- **Metadatos**: identificador (`user.…`, único), nombre en francés e inglés, categoría, norma, tipo (bobina, contacto NA, NC, conmutado, contacto de potencia…: controla la tabla de contactos bajo la bobina), letra de designación, familia de aparato, símbolos asociados (informativo), palabras clave, punto de inserción.
- **Atajos del editor** (propios de su ventana, con el mismo significado que en la hoja): Ctrl+Z / Ctrl+Y deshacer / rehacer, Ctrl+C / Ctrl+X / Ctrl+V, Ctrl+A seleccionar todo, Delete, R giro de 90°, M simetría, Esc (abandona el trazado y luego herramienta de selección), Ctrl+S guardar, Ctrl+0 encuadrar.
- **Anomalías**: lista actualizada con cada modificación (terminal fuera de la cuadrícula de 5 mm, terminal duplicado, primitiva vacía, símbolo demasiado grande, identificador no válido o ya en uso, número de terminales del rol…). Un clic selecciona el elemento defectuoso. **Guardar** se rechaza mientras quede un error; un terminal heredado de un símbolo incluido sobre la cuadrícula de 2,5 mm es solo una advertencia mientras no se mueva.
- **Vista previa**: la designación («-K1») y los números de bornes los coloca automáticamente LammeCAD, como en la hoja; la casilla «Vista previa designación y bornes» los muestra.
- **Símbolo ya utilizado en el proyecto abierto**: al guardar, cada terminal conectado (hilo, borne, conductor de cable, canal de autómata) debe conservarse; si desaparece, o si se mueve mientras un hilo termina en él, el guardado se **rechaza** con la lista de los hilos afectados. En caso contrario LammeCAD pregunta si se deben actualizar las ocurrencias (todas siguen el identificador del símbolo).
- **Biblioteca de usuario**: `%APPDATA%\LammeCAD\symbols` (un archivo `.vsym` por símbolo, escritura atómica). El símbolo aparece de inmediato en la biblioteca (miniatura) y en la búsqueda rápida (S).
- **Importar símbolos** (`symbol.user.import`): un `.vsym` o un lote `.json` (`lammecad-symbols/1`, 1 000 símbolos como máximo). Los archivos se comprueban por completo; un identificador ya presente rechaza todo el lote.
- **Exportar símbolos** (`symbol.user.export`): el símbolo de usuario seleccionado (`.vsym`) o todos (`.json`). **Eliminar el símbolo de usuario** (`symbol.user.delete`): rechazado si se utiliza en el proyecto abierto.
- **Posición de la designación y de los números de bornes**: en los metadatos, «Posición de la designación» (x;y, en mm en el sistema del símbolo) fija el punto inferior derecho de la designación; en las propiedades de un borne, «Posición del número» fija el punto inferior izquierdo de su número. Vacío: colocación automática. La vista previa del editor, la pantalla, la impresión, el PDF y el DXF usan la misma posición, desplazada, girada y reflejada con el símbolo. Renombrar un borne conserva la posición de su número.

## Limitaciones

- La denominación no se muestra en el símbolo.
- Los símbolos asociados y la familia de aparato se guardan pero la tabla de contactos aún no los aprovecha.
- Los símbolos de usuario utilizados se **guardan en el proyecto** en cada guardado: el proyecto se abre de forma idéntica en otro equipo. Su versión prevalece para ese proyecto; si su biblioteca local tiene otra, no se utiliza y la diferencia se señala en el registro al abrir. Un proyecto que contiene símbolos incrustados no se abre con una versión de LammeCAD anterior a esta función. «Guardar una copia» y la copia de recuperación solo incrustan los símbolos ya presentes en el proyecto.
- Los símbolos no han sido objeto de una revisión normativa por un electricista. Verifique cada símbolo antes de cualquier uso real.
