# Informes y catálogo de artículos

## Informes

- **Lista de materiales** (`report.bom`, parcial): agrupación, totales, comparación antes/después (`report.bom.compare`). Un precio desconocido queda vacío.
- **Plantillas de informe** (`report.run`, parcial): 16 plantillas, entre ellas cables, bornes, E/S, hilos y hojas.
- **Listas de cableado y de compra** (`report.run`): lista de compra valorada por proveedor, cables por ubicación, tipos de cable con longitud total, lista de cableado (un hilo por línea, ambos extremos, ordenada por número de hilo) y etiquetas de marcado de hilo (una etiqueta en cada extremo).
- **Definiciones de informe** (`report.definition.load`, parcial): formato `lammecad-report/1`. Para crear una sin escribir JSON: **Crear un informe personalizado** (`report.custom.create`). Elija el título y los datos (componentes, hilos, cables, bornes, E/S, lista de materiales…), luego las columnas (identificadores separados por comas, rellenados con todos los campos; « attr.nom » para un atributo), la ordenación, la agrupación y los totales (suma de las columnas numéricas). El informe se abre al instante en la ventana Informes y puede guardarse en un archivo para cargarlo en otro proyecto.
- **Insertar un informe como hojas** (`report.insert`, parcial): una advertencia señala que el texto añadido a mano en una hoja generada se elimina al regenerarla.
- **Exportar** (`report.export`): Excel (`.xlsx`, hecho) y CSV (hecho). Las celdas están protegidas contra la inyección de fórmulas.

## Hojas finales del expediente

Para un expediente completo (portada, índice, clasificación por sección, numeración 1 a n, marcadores PDF jerárquicos), véase [Expediente eléctrico completo](dossier.md): `report.dossier.generate`.

Espacio «Informes» del carril (mosaicos «Final de expediente» y «Actualizar») y menú Informes.

- **Generar las hojas finales del expediente** (`report.endfolios.generate`): elegir los tipos, la ubicación (al final del proyecto o después de la hoja cuyo número se indica) y el formato (A3 apaisado por defecto, A4, A2). Las hojas llevan el marco y el cajetín del proyecto.
  - **Lista de hojas**: número, denominación, tipo, revisión de todas las hojas, incluidas las generadas.
  - **Plano de regleta de bornes**: uno por regleta, con paso de 6 mm (60 bornes por hoja A3). Regleta (una caja por nivel, números, «RES.» de las reservas, puentes unidos por puntos con referencia de página). Por encima (aguas arriba) y por debajo (aguas abajo), cuatro bandas a partir de la regleta: n.º de hilo, conductor (n.º y color), cable (llave: designación, tipo, sección) y referencia (destino con su ubicación «/hoja.columna», texto vertical de 2,5 mm; una designación desconocida se escribe «—»).
  - **Lista de materiales**: una línea por artículo (designaciones completas en varias líneas, hoja, denominación, referencia, fabricante, cantidad), según la base de artículos.
  - **Lista de cables**: designación, tipo/sección, número de conductores, longitud si se conoce, origen, destino.
  - **Designaciones de hilos**: número de hilo, origen (extremo más aguas arriba del esquema: hoja, columna, fila), destino, sección/color, cable/conductor, hoja; «—» cuando el hilo no está conectado.
- Las tablas se reparten en tantas hojas como sea necesario; la cabecera se repite en cada hoja.
- **Actualizar las hojas generadas** (`report.endfolios.update`): regenera las hojas ya generadas sin duplicarlas (páginas añadidas o eliminadas, nuevas regletas, números de hoja renumerados). Una generación o una actualización es **un único paso de deshacer**; no se escribe nada si todo está ya actualizado.
- Las hojas generadas se identifican en el explorador con el icono de engranaje. Se exportan a PDF y se imprimen como las demás hojas; su contenido no se cuenta en los informes.
- **Una hoja generada nunca se sobrescribe si se ha modificado a mano** (contenido añadido, movido o eliminado): la operación se rechaza y se enumeran las hojas afectadas. Entonces se puede **desvincular** el grupo: sus hojas pasan a ser hojas dibujadas normales (conservadas tal cual) y se generan hojas nuevas.
- Numeración: **las hojas dibujadas nunca se renumeran** (las designaciones y números de hilo `{F}` y las referencias siguen siendo correctas). Las hojas generadas toman números libres: en el hueco que sigue a la hoja elegida si es lo bastante grande; si no, al final del proyecto (un mensaje lo indica). En la actualización, cada página conserva su número; las páginas añadidas toman los siguientes números libres. El formato (A3, A4, A2) elegido en la generación se conserva en la actualización.
- Limitaciones: los niveles de un mismo borne comparten sus conexiones (como máximo dos destinos por borne, luego «+n»); la lista de hojas es una tabla simple sin columnas de revisiones A/B/C; un puente que cambia de página solo tiene una referencia de página; sin barra de progreso (unos 1,5 s para 2 000 hilos). Desvincular un grupo modificado: la hoja y su contenido conservan sus identificadores, el contenido generado pasa a la capa «0» y se genera un grupo nuevo. El contenido de las hojas generadas no se ve afectado por «Buscar y reemplazar». Sin revisión normativa; maquetación verificada mediante renderizado ráster, no en pantalla.

## Explorador de datos

- **Explorador de datos** (`window.data.explorer`, hecho): listas, búsqueda, ordenación, doble clic para abrir, modificación masiva con vista previa.
- **Ir a un elemento** (`window.goto`, Ctrl+G, hecho): por número de hoja o por elemento.
- **Ir al elemento vinculado** (`window.goto.related`, Ctrl+Shift+G): desde un símbolo, un borne, una regleta, un cable o un elemento de implantación, abre la otra vista del mismo objeto (esquema, regleta, implantación); elección en una lista si hay varias.

## Catálogo de artículos

- El catálogo es un archivo `.vlib`. Contiene 342 artículos **ficticios** (prefijo `DEMO-`) suministrados como ejemplo. No son referencias reales de fabricante.
- **Actualizar la biblioteca** (`library.update`, parcial): actualiza las referencias del proyecto desde el catálogo, tras una vista previa; un plan obsoleto se rechaza. La biblioteca de símbolos no se ve afectada.
- **Importar un catálogo de fabricante (BMEcat)** (`catalog.import.bmecat`): lee un archivo BMEcat 1.2 o 2005 (ETIM incluido) en flujo, sin DTD ni entidad externa, con tamaño limitado. Elegir la regla de fusión: *solo añadir*, *actualizar* (añade y fusiona, conservando símbolos, canales, precios e implantación locales) o *reemplazar* (sobrescribe por completo). «Analizar» muestra el informe (añadidos, actualizados, sin cambios, ignorados con el motivo, advertencias). Los artículos importados llevan `Statut = À VALIDER` y la clase ETIM, las características (nombre, valor, unidad) y la ficha técnica http(s). El **precio** (`ARTICLE_PRICE` / `PRODUCT_PRICE`, tipo `net_customer`, si no `net_list`, `gros_list`, `nrp`; escalón sin límite inferior o ≤ 1) se divide por la cantidad base `PRICE_QUANTITY`; un precio en una divisa distinta de la del catálogo se **ignora** (nunca se convierte), y sin divisa de catálogo la divisa leída se señala en el informe. El **peso** y las **dimensiones** (`ARTICLE_LOGISTIC_DETAILS`: `WEIGHT`, `WIDTH`, `HEIGHT`, `DEPTH`; metros y kilogramos según BMEcat, atributo `unit` opcional: mm, cm, m, in; g, kg, t, lb) se convierten a mm y kg; las dimensiones solo se retienen si las tres cotas son válidas (`LENGTH` nunca se asigna a otra cota). Todo valor ilegible o fuera de límites se ignora con una advertencia: no se inventa nada. La familia procede de la tabla `assets/etim/etim-classes-familles.json` (**entregada vacía, por completar y validar**; una clase ausente de la tabla deja la familia vacía).
- La importación es una **versión del catálogo**: archivo guardado antes de escribir, reversible mediante «Volver a una versión del catálogo» (no con Ctrl+Z).
- **Importación CSV/Excel**: cualquier columna puede convertirse en una característica libre (opción «Atributo:…» en el asistente); columna «Artículos asociados» con el formato `[n*]REF; …`.
- **Artículos asociados**: artículos *sugeridos* (p. ej. contactor → bloque auxiliar), distintos de los accesorios contados de oficio. Figuran en la ficha del artículo (ventana del catálogo) y en la tarjeta de propiedades; al asignar un artículo, LammeCAD propone añadirlos a la referencia del componente (y por tanto a la lista de materiales), en el mismo paso de deshacer.
- Las escrituras del catálogo no pasan por el historial de deshacer del proyecto.

### Elegir el material

- **Doble clic en un símbolo** (herramienta Selección) o Alt+Enter: se abre la ventana «Propiedades del componente». Permite cambiar el nombre (designación), las referencias y sus cantidades, el código de función, la función y la ubicación. «Guardar» lo escribe todo en un solo paso de deshacer. El doble clic en otro objeto abre el inspector.
- **Añadir…** (junto a las referencias) o **Elegir el material** (`component.article.choose`, ficha de propiedades, clic derecho, módulo Componentes): ventana de selección.
  - Arriba: escribir una referencia o palabras clave. Una referencia que no está en el catálogo puede usarse tal cual.
  - Izquierda: categorías (interruptores automáticos, guardamotores, relés, contactores, variadores, bornes, cables, canaletas, armarios…) con su número de artículos. La categoría y el número de polos proceden del símbolo seleccionado cuando se conocen.
  - Centro: criterios propios de la categoría (polos, calibre, curva, tensión de bobina, sección, dimensiones…). Solo se ofrecen valores compatibles con las demás elecciones.
  - Un material con una característica desconocida desaparece en cuanto se elige ese criterio.
- **Catálogo incluido**: unas 10 300 referencias de WAGO, Doepke y Fibox recogidas en la web, **POR VALIDAR** antes de un uso real, además de la base inicial (Schneider, Siemens, ABB, Legrand…). Se añaden una sola vez a la base articles.vlib; un artículo existente nunca se modifica y uno eliminado no vuelve. `catalog.starter` añade de nuevo las referencias que falten.
- No se incluye ninguna canaleta y los únicos cables son latiguillos prefabricados: importar el catálogo oficial del fabricante (`catalog.import.bmecat`, Excel o CSV).

### Conectividad del artículo

- Cada canal de un artículo puede llevar las marcas de bornes del aparato (A1, A2; 13, 14, 23, 24 para dos contactos) y un canal puede marcarse como maestro.
- **Insertar por artículo** (`article.insert`): coloca con un clic el símbolo maestro del artículo elegido, referenciado, con el artículo y sus marcas de pines.
- **Comprobar las marcas de pines** (`article.pins.check`, también en la verificación del proyecto) y **Aplicar las marcas del artículo** (`article.pins.apply`, un paso de deshacer).

## Limitaciones

- La creación de un informe personalizado (`report.custom.create`) no está disponible.
- La edición visual de las columnas de la lista de materiales no está disponible.
- Una tarjeta de E/S no puede llevar un artículo.
- Las ventanas de informes no se han verificado en pantalla.
