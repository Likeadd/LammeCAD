# Expediente eléctrico completo

Un expediente agrupa, en este orden: **portada, índice, esquemas, regletas de bornes, cables e hilos, implantación, lista de materiales**. LammeCAD gestiona las hojas (crear, numerar, ordenar por sección) y genera automáticamente la portada, el índice y las hojas finales; la exportación a PDF respeta la estructura.

## Gestionar las hojas

Comandos del menú Inserción y Edición, y del menú contextual de una hoja en el explorador de proyecto. Cada uno es **un único paso de deshacer**.

- **Nueva hoja** (`folio.add`): una ventana propone el tipo — hojas de dibujo (esquema multifilar, unifilar, sinóptico, implantación, autómata, fluido, otro) u hojas generadas (portada, lista de hojas, lista de materiales, plano de bornas, lista de cables, lista de hilos) — y luego el nombre y la posición (al final o después de la hoja activa).
- **Insertar una hoja antes / después** (`folio.insert.before`, `folio.insert.after`): inserta junto a la hoja actual. Se toma el número vecino si está libre; si no, las hojas siguientes se desplazan 1. La nueva hoja permanece en la sección explícita de su vecina.
- **Duplicar la hoja** (`folio.duplicate`): copia formato, cajetín, sección y contenido justo después de la hoja. Los equipos copiados son equipos nuevos (designaciones recalculadas en caso de conflicto, como al pegar). Una hoja **generada** (expediente, cuadros) no se duplica: se regenera.
- **Subir / Bajar la hoja** (`folio.move.up`, `folio.move.down`): intercambia la hoja con su vecina; los números libres (huecos) se conservan.
- **Arrastrar y soltar en el explorador**: arrastrar una hoja sobre otra la coloca en ese lugar (después del destino al bajar, antes al subir) **y la ordena en la sección del destino**; arrastrarla sobre el nombre de una sección la coloca **al final de esa sección**. La misma lógica de números que subir / bajar (los números siguen siendo los de las posiciones; en modo automático, renumeración inmediata), **un único paso de deshacer**. Una colocación que no cambia ni el lugar ni la sección no escribe nada.
- **Eliminar la hoja** (`folio.delete`): elimina la hoja y su contenido (nunca la última hoja del proyecto).
- **Renumerar las hojas** (`folio.renumber`): números de 1 a n en el orden actual.

## Numeración

El **número** de una hoja es un entero (sirve para el orden, las referencias y la impresión). El **número mostrado** (cajetín, explorador, índice, marcadores PDF) se deriva de él:

- **Prefijo y cifras**: en Ajustes del proyecto (`file.project.properties`), «Prefijo de numeración de hojas» (p. ej. `E-`) y «Cifras del número de hoja» (0 a 4: 2 da 01, 02…). El número 2 se muestra «E-02».
- **A partir de una hoja** (`folio.renumber.from`): asigna su número a la hoja elegida y numera las siguientes con el paso deseado (100, 110, 120…). Las hojas anteriores no cambian; la numeración automática queda desactivada.
- **Índice**: `folio.number.set` añade un índice al número calculado (hoja 2, índice «a»: «2a»).
- **Número libre**: el mismo diálogo acepta un número mostrado libre («Anexo 1») que sustituye al número calculado.
- **Modo**: «libre» (por defecto, comportamiento histórico: se conservan los huecos, `folio.renumber` renumera a petición) o «automático» (insertar, duplicar, mover y eliminar renumeran de inmediato de 1 a n en el mismo paso de deshacer).

El número mostrado se utiliza **en todas partes**: cajetín, explorador, índice, marcadores PDF, informe «Lista de hojas» (columna «N.º»; el número de orden sigue disponible, columna «N.º de orden»), **pie de página de impresión**, **textos de las referencias cruzadas** (bajo la bobina, bajo los contactos, tablas de contactos, referencias de potencial, informes, listas de E/S, planos de regletas) y enlaces PDF de las referencias. «Ir a» acepta el número mostrado (`E-02`, `2a`) y la ubicación `/E-02.3`, así como el número de orden (`2`, `/2.3`). El **cálculo** de las referencias (hoja y columna de la casilla) no cambia: solo cambia el texto. Con la numeración por defecto, los textos son idénticos a los de antes.

Los números de hilo y las designaciones no dependen del número mostrado.

## Secciones

La **sección** de una hoja es: la que usted le asigna (`folio.section.set`); si no, la de su tipo (portada, esquemas, regletas de bornes, implantación, lista de materiales); si no, la de su grupo para una hoja generada (cables e hilos, índice…). Una sección libre («Potencia», «Mando») se clasifica entre los esquemas. Se introduce el nombre de una sección integrada («Regletas de bornes») o su nombre libre; vacío restablece la sección automática.

El explorador de proyecto agrupa las hojas por sección, en el orden del expediente; el índice tiene una columna «Sección».

## Generar el expediente

Espacio «Informes» del carril (mosaicos «Expediente completo» y «Actualizar el expediente») y menú Informes.

- **Generar el expediente** (`report.dossier.generate`): elegir las hojas finales deseadas (planos de regletas, lista de materiales, lista de cables, designaciones de hilos) y el formato. La **portada** y el **índice** se generan siempre. Una confirmación recuerda que **todas** las hojas se ordenan por sección y se renumeran de 1 a n. Las hojas de implantación y los esquemas existentes se incluyen en el índice. Todo ello es **un único paso de deshacer**.
- **Ordenar las hojas de cada sección por número mostrado** (opción del formulario, «No» por defecto): antes de la numeración 1 a n, las hojas dibujadas de una misma sección se ordenan por número mostrado en **orden natural** (2 antes que 10, `E-2` antes que `E-10`); las hojas generadas quedan después. La ordenación lee el número mostrado **antes** de la renumeración: un número derivado del orden (sin número libre) cambia en cada renumeración, por lo que repetir la ordenación puede reordenar una mezcla de números libres y calculados; con números libres, el resultado es estable.
- **Plano de regleta de bornes con pisos**: un borne de varios niveles ocupa **una columna de 6 mm por piso**; hilos, conductores, cables y destinos de cada piso se leen en su columna, bajo una línea «Piso» que da el nombre del piso. Un **puente que cambia de página** se dibuja hasta el borde de la página (trazo y referencia `P1 → 2`), continúa en el borde de la página siguiente (`← 1 P1`) y atraviesa las páginas intermedias.
- **Actualizar el expediente** (`report.dossier.update`): regenera las hojas ya generadas (páginas añadidas o eliminadas, nuevas hojas dibujadas, nuevo cliente, nueva fecha), reclasifica y renumera. No se escribe nada si el expediente está actualizado.
- **Portada**: nombre del proyecto, cliente, asunto, dirección, autor, fecha del día de la generación, índice de revisión actual (si la tabla de revisiones no está vacía) y descripción del proyecto, según las propiedades del proyecto. El **logotipo** es el del cajetín (el cajetín «completo» muestra uno); la portada no vuelve a dibujar ningún logotipo.
- **Lista de materiales**: una línea por artículo, agrupada por fabricante y luego referencia, con designaciones completas, hojas, denominación de la base de artículos, cantidad (con «m» para los artículos al metro). Un artículo ausente de la base se enumera con «(artículo desconocido)»; no se omite nada (equipos, bornes, cables, autómatas, elementos de implantación, accesorios). Un símbolo sin artículo no es material y no figura en ella.
- Como todas las hojas generadas, la portada y las tablas **nunca se sobrescriben si se han modificado a mano**: la operación se rechaza y se enumeran las hojas; se pueden **desvincular** (pasan a ser hojas normales). Una portada desvinculada ya no se actualiza; si existe una portada desvinculada (o modificada a mano), «Generar el expediente» **pregunta**: *Sí* la sustituye por una nueva portada generada (la antigua se elimina con su contenido), *No* la conserva y no genera una nueva portada, *Cancelar* no escribe nada. Nunca un duplicado silencioso.
- La opción **«Ordenar las hojas de cada sección por número mostrado»** del formulario es un **ajuste del proyecto** (guardado con la generación, en el mismo paso de deshacer): «Actualizar el expediente» la aplica después sin volver a preguntar.
- Para generar solo hojas finales **sin** renumerar las hojas dibujadas, utilice los comandos de [final de expediente](rapports-catalogue.md#hojas-finales-del-expediente).

## Variantes

Una **variante** es una versión de un mismo armario: 4 kW o 7,5 kW, con o sin opción. Todas permanecen en un solo proyecto.

- **Crear**: `variant.manage` (menú Revisiones) y después Nueva variante. Duplicar conserva las ausencias y el material de una variante existente.
- **Presencia**: clic derecho en un símbolo, un hilo o una hoja y después `variant.assign`. Sin ajuste, un elemento está presente en todas; una hoja ausente se lleva su contenido.
- **Material**: `variant.article` da otro material al equipo seleccionado, solo en la variante activa. La misma referencia conserva su material común en las demás.
- **Elegir**: botón «Variante: …» de la barra de estado, o la ventana. Los elementos ausentes se atenúan en las hojas y siguen siendo seleccionables.
- **Lo que sigue a la variante activa**: impresión, PDF, DXF, XML, listas, lista de materiales, hojas generadas, controles del armario y verificación. Una misma referencia usada en dos variantes distintas no es un duplicado.
- **Comparar**: la ventana muestra las diferencias de materiales entre dos variantes y las exporta.
- **Separar**: `variant.extract` escribe una variante en su propio proyecto.
- **Cajetín**: la variable `VARIANTE` muestra el nombre de la variante activa.

Conviene saber:

- Un elemento dibujado, copiado o duplicado está presente en todas hasta que se ajuste su presencia.
- Los números de hoja no cambian: una variante puede tener números ausentes. La renumeración general de las hojas generadas queda entonces suspendida.
- Después de cambiar de variante, actualice las hojas de listas generadas (menú Informes).
- El explorador, la búsqueda y el contenido de las vistas de armario en pantalla muestran siempre todo el proyecto.

## Exportación a PDF

La exportación a PDF (`file.export.pdf`) con la opción «marcadores» produce un esquema **Sección › hoja**: un marcador por sección (portada, índice, esquemas, secciones libres, regletas de bornes, cables e hilos, implantación, lista de materiales), en el orden del expediente, y debajo de cada uno las hojas «3 – Mando del motor» (número mostrado y título). Los enlaces de referencias cruzadas y la opción PDF/A siguen disponibles.

Metadatos del PDF: **título** = nombre del proyecto, **autor** = autor del proyecto, **asunto** = cliente – asunto.

## Limitaciones

- Las columnas «Hoja» de los demás informes (hilos, anomalías, referencias cruzadas) siguen siendo el número de orden entero (ordenación y filtros numéricos).
- Un enlace PDF de referencia solo se reconoce si el número mostrado citado es el de una hoja exportada; dos hojas con el mismo número mostrado llevan a la primera.
- La ordenación por número mostrado no afecta a las hojas generadas, que siguen a las hojas dibujadas de su sección.
- Un plano de regleta con pisos admite menos bornes por página (6 mm × número de pisos por borne); a partir de 4 pisos, los niveles siguientes se leen en la 4.ª columna.
