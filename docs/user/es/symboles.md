# Símbolos

## Insertar un símbolo

- **Insertar un símbolo** (`symbol.insert`, parcial): coloca un símbolo de la biblioteca en la hoja.
- **Explorar la biblioteca de símbolos** (parcial).
- La biblioteca contiene 581 símbolos en formato JSON, de ellos 421 IEC, 80 ANSI, 50 JIC y 30 ISO.

## Sustituir

- **Sustituir el símbolo** (`symbol.replace`, parcial): cambia el símbolo de un elemento conservando su designación, su componente, su posición y sus hilos. Los terminales se asocian por su nombre; si un terminal conectado ya no existe, la sustitución se rechaza salvo confirmación (los vínculos se desconectan entonces).
- **Sustituir el componente** (`component.replace`): la misma operación sobre todas las ocurrencias de un símbolo en la selección, la hoja o el proyecto, en un paso de deshacer.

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

## Limitaciones

- Los textos de atributo no se posicionan en el editor: la designación y los números de bornes los coloca automáticamente el renderizado; la denominación no se muestra en el símbolo.
- Los símbolos asociados y la familia de aparato se guardan pero la tabla de contactos aún no los aprovecha.
- Los símbolos de usuario utilizados se **guardan en el proyecto** en cada guardado: el proyecto se abre de forma idéntica en otro equipo. Su versión prevalece para ese proyecto; si su biblioteca local tiene otra, no se utiliza y la diferencia se señala en el registro al abrir. Un proyecto que contiene símbolos incrustados no se abre con una versión de LammeCAD anterior a esta función. «Guardar una copia» y la copia de recuperación solo incrustan los símbolos ya presentes en el proyecto.
- Los símbolos no han sido objeto de una revisión normativa por un electricista. Verifique cada símbolo antes de cualquier uso real.
