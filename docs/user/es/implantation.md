# Implantación de armarios

## Armario

- **Colocar un armario** (`layout.panel.place`, hecho), **Modificar el armario** (`layout.panel.edit`, hecho): sin dimensiones por defecto; el formulario retoma las dimensiones del último armario.
- **Eliminar el armario** (`layout.panel.delete`, hecho): elimina en cascada los elementos de implantación, en un paso de deshacer.

## Elementos

- **Colocar un componente en la implantación** (`layout.component.place`, hecho): el espacio ocupado procede del artículo asignado (anchura × altura × profundidad en mm, introducidas en la ficha del artículo de la base); sin dimensión de artículo, el espacio ocupado sigue siendo desconocido mientras no se introduzca en el elemento.
- **Añadir un carril DIN** (`layout.rail.add`), **una canaleta** (`layout.duct.add`), **un accesorio** (`layout.accessory.add`): hecho.
- **Añadir una cota** (`layout.dimension.add`, hecho).
- **Girar un elemento** (`layout.item.rotate`, cuarto de vuelta) y **Colocar un elemento sobre un carril** (`layout.item.mount`): hecho. Un carril arrastra sus aparatos al desplazarse.
- **Eliminar un elemento** (`layout.item.delete`, hecho).
- El ajuste se hace primero al carril, luego a los bordes y después a la cuadrícula de 5 mm.

## Comprobación y exportación

- **Comprobar la implantación** (`layout.check`, hecho): comprobación geométrica **orientativa** (19 tipos de anomalías). No se verifica ninguna distancia de aislamiento normativa.
- **Exportar la lista de implantación** (`layout.export`, hecho): Excel, CSV, PDF y PNG con plano.
- **Exportar el plano de implantación** (`layout.export.dxf`, hecho): DXF.
- **Mostrar u ocultar la cuadrícula de implantación** (`layout.grid.toggle`, hecho).
- **Lista «Por colocar»**: enumera todos los objetos del esquema sin colocar (aparatos, regletas de bornes, autómatas, con o sin artículo; la mención «sin artículo» lo indica).

## Sincronización con el esquema

- **Sincronizar con el esquema** (`layout.bom.sync`, hecho): la implantación lee siempre el esquema en directo (designación, artículo, espacio ocupado); el comando no escribe nada. Escribe en el registro el estado: objetos por colocar (con y sin artículo), espacios ocupados desconocidos, elementos huérfanos, y después abre la ventana «Implantación».
- **Elemento huérfano**: si un componente, una regleta de bornes o un autómata se elimina del esquema, su elemento de implantación **nunca se elimina en silencio**: permanece dibujado (marcador «?», color de anomalía) y se señala «Destino ausente». **Eliminar los elementos huérfanos** (`layout.orphans.remove`, hecho) los retira tras confirmación, en un paso de deshacer.

## Disposición automática

- **Disposición automática de la placa** (`layout.auto.arrange`, hecho): ordena los aparatos «Por colocar» sobre carriles de la placa de montaje. El formulario pide la separación, la sección del carril (altura, profundidad: **ningún valor por defecto**, tomada de la última disposición o de un carril ya colocado), una sección de canaleta opcional (vacío = sin canaleta), el orden (designación, o letra de función y luego designación) y una zona opcional que limita la disposición.
- Método: los carriles horizontales existentes se completan primero; el resto se ordena en filas bajo lo existente, cada fila con un carril nuevo centrado sobre el eje de los aparatos, una canaleta antes de la primera fila y después de cada una; una fila llena abre la siguiente.
- Una **vista previa** (informe) enumera lo que se colocará y lo que no cupo con el motivo: espacio ocupado desconocido (artículo ausente del catálogo o sin dimensión), demasiado ancho o demasiado alto para la placa, profundidad útil superada, sin más espacio. Tras confirmar, todo se escribe en **un único paso de deshacer**; si no se puede colocar nada, no se escribe nada.
- **Colocar el aparato seleccionado en la placa (un clic)** (`layout.component.autoplace`, hecho): aplica la última disposición de la sesión al objeto elegido en «Por colocar» (sin última disposición, se abre el formulario).

## Generar la implantación con un clic

- **Generar la implantación** (`layout.generate`, botón del mismo nombre en la ventana de implantación, grupo Equipamiento del menú Implantación, hecho): sin armario, primero se pide colocar uno. Después cada placa de montaje recibe los aparatos «Por colocar» sobre **carriles DIN TH35-7,5** creados según el espacio necesario, con **una canaleta antes de la primera fila y después de cada fila**, y **una canaleta vertical a cada lado** cuando la placa está vacía. La **sección de las canaletas** depende del número de aparatos (hasta 8: 40 × 40; 20: 60 × 60; 40: 80 × 80; más: 100 × 80 mm, tabla orientativa a validar); si los hilos del esquema llenan demasiado una canaleta (umbral del llenado de canaletas), la placa se recalcula con la sección siguiente; si no cabe todo, se prueban canaletas más pequeñas y luego sin canaletas laterales, y el resto pasa a la placa siguiente. Pulsadores, pilotos e IHM van en la puerta. Se muestra una vista previa antes de escribir; todo, cotas incluidas, es **un solo paso de deshacer**.
- **Acotar el material** (`layout.dimension.auto`, hecho): para cada fila, una cadena de cotas encima de los aparatos (borde izquierdo de la cara, borde izquierdo de cada aparato, borde derecho del último, borde derecho de la cara) y, a la derecha de la vista, los ejes de los carriles desde arriba. Los intervalos demasiado pequeños para leerse a la escala de la vista (menos de 4 mm en papel, p. ej. bornas contiguas) se acotan juntos. Volver a ejecutarla sustituye las cotas automáticas anteriores; las cotas añadidas a mano se conservan.
- Las cotas totales del armario se colocan dentro del marco del folio.

## Zonas

- **Crear una zona** (`layout.zone.create`, hecho): rectángulo con nombre (por ejemplo «Potencia») sobre una cara. Una zona no produce ni línea de lista de materiales ni solapamiento; solo se señala una salida de la cara. Se selecciona por su banda de título. Una zona puede limitar la disposición automática.

## Espacio ocupado y gráficos

- Cada aparato se dibuja con el **tamaño de la ficha del artículo** (anchura, altura, profundidad), con su designación dentro. Sin dimensión de artículo, el espacio ocupado es **desconocido**: marcador punteado «?» con la designación debajo, señalado «Dimensión desconocida»; no se inventa ningún valor.
- Se dibuja un gráfico genérico por familia (interruptor automático, contactor, relé, regleta de bornes, alimentación, autómata) a partir de primitivas simples; la familia procede de la clave de vista del artículo, si no de las palabras de su familia o de su denominación. Es orientativo y se omite cuando la huella es demasiado pequeña a la escala.

## Impresión y PDF de la hoja de implantación

- Una vista de implantación colocada en una hoja se imprime y se exporta a PDF con sus cotas (cotas totales y cotas introducidas) y una **lista de materiales de implantación** (designación, tipo, artículo, espacio ocupado) colocada a la derecha de las vistas, en la zona libre del marco. Una tabla que no cabe se trunca con una línea que lo indica; la exportación de la lista de implantación da la lista completa.

## Varias placas y varias puertas

- Un armario tiene de **1 a 16 placas de montaje** y de **1 a 16 puertas** (campos «Número de placas de montaje» y «Número de puertas» del formulario de armario). Todas las placas tienen las dimensiones de placa del armario, todas las puertas sus dimensiones exteriores.
- Cada elemento, cada vista y cada cota lleva el **índice** de su placa o de su puerta. Una vista de implantación muestra una sola placa o puerta; el título de la vista la nombra («Placa 2») en cuanto el armario tiene varias. **Mostrar el armario en la hoja** (`layout.view.place`) crea una vista para cada placa y cada puerta que no la tenga.
- Las comprobaciones (solapamiento, separación, margen, profundidad útil, carril) se aplican **placa por placa**: dos elementos en la misma posición en dos placas no se solapan, y un carril de otra placa no soporta el aparato. Un elemento que designa una placa o una puerta ausente se señala «Elemento no válido». La lista de implantación indica «Placa 2» o «Puerta 2» cuando el armario tiene varias.
- No se puede reducir el número de placas o de puertas mientras la que se retira lleve un elemento, una vista o una cota: no se elimina nada en silencio.
- **Archivos existentes**: un proyecto creado antes de esta versión se lee como un armario de una placa y una puerta; no se modifica ningún elemento al abrir. El archivo solo escribe los nuevos campos en el siguiente guardado.

## Disposición automática: carriles verticales y cara frontal

- El formulario de **disposición automática** elige la **cara** (placa de montaje o cara frontal), el **índice** de la placa o de la puerta, el **sentido de los carriles** (horizontales o verticales) y, con una zona, disponer solo los **aparatos asignados a la zona**.
- **Carriles verticales**: los aparatos se apilan a lo largo de carriles colocados en vertical, ordenados en columnas a continuación de lo existente; los carriles verticales ya colocados se completan antes de crear otros. Mismo algoritmo que los carriles horizontales (separaciones, márgenes, profundidad útil, canaletas verticales).
- **Cara frontal**: los pulsadores, pilotos e IHM (familia leída de la clave de vista del artículo, si no de su familia o su denominación) se ordenan en cuadrícula sobre la puerta elegida, sin carril ni canaleta ni comprobación de profundidad; los que no caben se enumeran con el motivo. Sin elección explícita de objetos, la disposición de la placa ya no toma estos aparatos de cara frontal (esperan su disposición de puerta).

## Zonas vinculadas a los aparatos

- La pertenencia a una zona es **asignada** (comando `layout.zone.assign`: seleccionar la zona y aparatos colocados, o un objeto de la lista «Por colocar», y lanzar el comando; volver a lanzarlo retira los aparatos ya asignados) o **calculada** (el centro de la huella de un aparato colocado está dentro de la zona). La pertenencia es la unión de ambas; la asignación, que puede referirse a un aparato aún no colocado, se almacena en el atributo «zone.members» de la zona (sin migración).
- Utilizada como **filtro**: «Solo los aparatos asignados a la zona» en la disposición automática coloca esos aparatos en la zona y deja los demás.

## Llenado de las canaletas

- La **tasa de llenado** de cada canaleta se muestra bajo ella en la vista (en rojo por encima del umbral), se indica en el registro mediante **Comprobar la implantación** (`layout.check`) y se señala «Canaleta demasiado llena» por encima del umbral.
- **Asignación de los hilos**: para cada conexión entre dos aparatos (o regletas de bornes) colocados en la misma placa, un camino ortogonal en L une los centros de huella (dos variantes, se elige la que atraviesa más canaletas); el hilo se cuenta en **todas las canaletas que ese camino atraviesa**. Dos aparatos alineados sin canaleta entre ellos: hilo no asignado (contado en el resumen). **Asignación manual**: seleccionar una canaleta y después **Hilo → canaleta…** (`layout.duct.attach`), introducir el número de hilo tal como se muestra en el esquema (volver a lanzarlo con el mismo número desvincula el hilo). Un hilo asignado al menos a una canaleta de su placa o puerta utiliza **únicamente** esas (el camino en L ya no se le aplica); un **hilo sin número** se asigna por su identificador de conexión «@…» (mostrado entre paréntesis en el registro de **Calcular la longitud de los hilos**, que se introduce en lugar del número). La asignación se almacena en el atributo «duct.wires» de la canaleta (sin migración).
- La tasa de llenado también se **imprime y se exporta a PDF** bajo cada canaleta, con el mismo valor que en pantalla.
- **Sección del hilo**: la de la línea de conexión cuando se conoce (conductor de cable); si no, la **sección supuesta** de los ajustes (1,5 mm² por defecto), señalada en el registro («de ellos N de sección supuesta»). El **diámetro exterior** procede de la tabla `assets/wires/conductor-outer-diameters.json` (campo `source`, mención «À VALIDER par un électricien/BE avant usage réel»). Para una sección intermedia se toma la sección tabulada inmediatamente superior; más allá de la tabla, el hilo se ignora y se cuenta «diámetro desconocido».
- Tasa = Σ π·d²/4 de los hilos / (altura × profundidad de la canaleta, paredes ignoradas). **Ajustes del llenado de canaletas** (`layout.ductfill.settings`): umbral (70 % por defecto, valor habitual a validar) y sección supuesta, guardados en los ajustes del proyecto. **Ninguna tasa se presenta como conforme a una norma**: cálculo orientativo a validar por un electricista o una oficina técnica.
- Las longitudes de hilo estimadas existen además (`wire.length.calc`): rechazan dos extremos en dos placas o dos puertas distintas. Cuando el hilo utiliza una canaleta (asignación manual o camino en L), la longitud sigue el recorrido extremo → canaleta → extremo (distancias de Manhattan, + la reserva por extremo) y la línea del registro se marca «estimada a través de N canaleta(s)»: valor orientativo, nunca inferior al recorrido directo.

## Cambiar un elemento de placa o de puerta

- **Cambiar de placa/puerta…** (`layout.item.sheet`): seleccionar uno o varios elementos de la vista, elegir la placa o la puerta de destino (del mismo armario, que debe existir). La posición en mm de la cara se conserva; un carril arrastra los aparatos colocados sobre él, un aparato que queda sin su carril se desvincula. Un único paso de deshacer; las comprobaciones y las tasas de llenado se recalculan (verificar desbordamientos y solapamientos en la cara de destino). Las cotas no se desplazan.

## Armario: placas, laterales, taladrado, térmica

- **Placas de dimensiones distintas** (`layout.plate.size`, **Tamaño de placa**): la placa 1 tiene las dimensiones del armario; cada placa 2 a 16 puede recibir su anchura × altura (como máximo las del armario). Las comprobaciones, la vista, la disposición automática y la herramienta de colocación utilizan el tamaño de la placa correspondiente; un elemento que sobresale de una placa más pequeña se señala «Fuera de la cara». Almacenamiento: atributos «plate.size.N» del armario. Las puertas conservan las dimensiones del armario.
- **Longitud de hilo entre dos placas/puertas**: ajustar un **punto de enlace** por placa/puerta (`layout.sheet.link`, **Punto de enlace**): posición en mm de la cara de una bisagra o de un pasacables, más una longitud de paso añadida (por defecto 0). Un hilo entre dos placas/puertas de un mismo armario pasa por el punto de enlace de cada una: longitud = distancia de Manhattan aparato → punto + paso + punto → aparato + reserva por extremo, marcada **estimada** («estimada a través del punto de enlace»). Sin punto ajustado en una de las dos, la línea sigue «no calculable»: no se inventa ningún valor. Almacenamiento: atributos «link.F.N» / «link.P.N» y «link.gap» del armario. Valores introducidos, sin fuente normativa: a validar por un electricista/oficina técnica antes de cualquier uso real.
- **Vistas laterales** (`layout.view.side`, **Vistas laterales**): coloca en la hoja de implantación las vistas izquierda, derecha y superior (misma escala, una junto a otra). Las profundidades proceden de los artículos (o de las dimensiones introducidas): placa al fondo, puerta delante; vista izquierda: fondo a la izquierda; vista derecha: frente a la izquierda; vista superior: fondo arriba. Un elemento cuya profundidad es desconocida **no se dibuja**: se marca con «?» y se cuenta en la leyenda. La posición de la placa en el armario no se conoce: por defecto está alineada arriba a la izquierda (indicado en la leyenda); el atributo «plate.offset» del armario («x;y» en mm) la desplaza. Las vistas se imprimen y se exportan a PDF como las demás.
- **Taladrado de puerta**: el recorte de cada aparato, regleta de bornes o autómata colocado en una puerta se **lee del artículo** (característica «Taladrado» o «Recorte»: «22,5» o «Ø22,5 mm» = redondo; «30 x 40» o «92 × 138 mm» = rectangular), centrado sobre la huella del aparato (hipótesis a validar). Característica ausente, ilegible o espacio ocupado desconocido: línea **señalada**, ningún valor por defecto. **Plano de taladrado** (`layout.view.drilling`): una vista por puerta con los recortes en su posición y con sus dimensiones, «?» para los aparatos sin recorte conocido. **Exportar taladrado** (`layout.drilling.export`): Excel, CSV o PDF (plano en la página 1), con la fuente y la advertencia en un banner.
- **Estimación térmica simplificada** (`layout.thermal`, `layout.thermal.settings`, `layout.thermal.export`): **estimación no conforme, a validar por un electricista/oficina técnica antes de cualquier uso real** (ni IEC/TR 60890 ni IEC 61439-1 § 10.10). La **potencia disipada** de cada aparato se lee del artículo (característica «Potencia disipada», «Pérdidas» o «Disipación», en W, multiplicada por la cantidad) y se suma por armario; un artículo sin valor se señala y la suma pasa a ser una cota inferior («≥»). El **calentamiento** solo se estima si el usuario indica el coeficiente de intercambio **k** (W/(m²·K), a tomar de la documentación del fabricante del armario, sin valor por defecto) y el modo de instalación (suelo o pared): ΔT = P / (k × A), A = superficie exterior 2·(L·H + L·P + H·P) menos las caras que no intercambian (inferior; inferior y trasera en instalación mural), en régimen estable y con convección natural, sin ventilación ni climatización. Ejemplo calculado a mano: armario 800 × 2 000 × 400 mm en suelo, k = 5,5, P = 300 W: A = 5,12 m², ΔT = 300 / 28,16 = 10,65 K. Solo orden de magnitud.
- **Ventilación y climatización** (en `layout.thermal.settings`): indique además la temperatura ambiente y la temperatura interior máxima (°C). La estimación térmica indica entonces si basta la convección natural; si no, el caudal mínimo de un ventilador con filtro (m³/h) y la potencia mínima de un climatizador (W). Balance utilizado: calor evacuado por la envolvente Qe = k × A × (Tmax − Tamb); climatizador ≥ P − Qe; ventilador ≥ 2,985 × (P − Qe) / (Tmax − Tamb), con 2,985 = 3 600 / (1,2 × 1 005) para aire a unos 20 °C al nivel del mar. Si el aire ambiente está más caliente que el máximo interior, solo se propone climatización. Ejemplo calculado a mano: P = 1 000 W, k × A = 11 W/K, 25 °C ambiente, 35 °C máximo: Qe = 110 W, climatizador ≥ 890 W o ventilador ≥ 266 m³/h. No se tienen en cuenta la altitud, la humedad ni el ensuciamiento de los filtros: a validar por un electricista/oficina técnica.
- Las vistas laterales y el plano de taladrado se guardan como vistas de implantación con el miembro «projection»: **formato de archivo v4** (un archivo v3 se abre sin cambios; un archivo v4 es rechazado por una versión anterior del software).

## Panel de implantación

- Los comandos **Asignar a la zona**, **Llenado de canaletas…**, **Cambiar de placa/puerta…** e **Hilo → canaleta…** tienen su botón en la ventana de implantación, además del menú.
- Los comandos de la sección «Armario: placas, laterales, taladrado, térmica» también tienen su botón.

## Limitaciones

- La comprobación de las distancias de aislamiento (`layout.clearance.check`) no está disponible; las comprobaciones siguen siendo geométricas sobre umbrales introducidos, **ni IEC 61439 ni distancia de aislamiento**.
- La disposición automática no realiza ningún cálculo térmico y no optimiza la accesibilidad.
- Aplazado de P26: dimensiones propias de las puertas (solo las placas las tienen), vistas laterales de varias placas en profundidad, cotas en las vistas laterales, giro de un recorte de puerta, estimación térmica según IEC/TR 60890 (constantes tabuladas no reproducidas), ventilación y climatización.

## Puertas, vistas laterales y recortes

- **Tamaño de puerta**: una puerta puede ser más pequeña que el armario (ancho × alto en mm). Si no se indica, conserva el tamaño del armario. El control de desbordamiento, el plano de taladrado y las exportaciones usan este tamaño.
- **Vistas lateral y superior**: cada aparato recibe una cota de profundidad y una cota de posición (12 como máximo por serie; por encima, una leyenda lo indica).
- **Rotación de los recortes**: el recorte sigue la rotación del aparato (a 90° y 270°, ancho y alto se intercambian). Un recorte que sobresale de su puerta se señala. El plano de taladrado exportado añade las columnas «Rotación (°)», «Recorte colocado (mm)» y «Dimensiones de la puerta (mm)».
- **Posición de puerta**: una puerta más pequeña que el armario se coloca en la cara frontal (X desde el borde izquierdo, Y desde el borde superior del armario, en mm, esquina superior izquierda de la puerta). Si no se indica, queda arriba a la izquierda (0; 0), como antes. Una puerta que sobresaldría del armario se rechaza, también cuando se agranda después. Las vistas superior y laterales dibujan los aparatos de cada puerta en su sitio (dos puertas una al lado de otra ya no se superponen); la vista frontal y el plano de taladrado de una puerta colocada llevan la leyenda «Porte n en (x ; y) mm». El plano de taladrado exportado añade «Posición de la puerta (mm)» y «Centro en el armario (mm)». La posición es un ajuste del armario, que se retira con la puerta al reducir el número de puertas.
- **Solapamiento de puertas**: dos puertas colocadas (posición o tamaño propios) cuyos rectángulos se solapan son señaladas por la comprobación de implantación («Portes qui se chevauchent») sin impedir abrir el archivo; **Tamaño de puerta** y **Posición de puerta** rechazan crear un nuevo solapamiento, y las vistas laterales y superior dibujan el contorno de cada puerta colocada en su posición.
- **Desplazamiento del recorte**: si el artículo tiene la característica «Décalage découpe» (o «Décalage perçage») con el formato «dx;dy» en mm (X hacia la derecha, Y hacia abajo, aparato sin girar), el centro del recorte se desplaza en esa medida respecto al centro del aparato y el desplazamiento gira con el aparato. Sin esta característica, el recorte queda centrado. Un valor ilegible se señala (recorte no colocado), nunca se ignora. Tome el valor de la ficha del fabricante y hágalo validar.
