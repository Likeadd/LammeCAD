# Novedades

## Próxima versión

- **Longitud del cable y caída de tensión**: la sección de los cables dibujados tiene en cuenta su longitud, en la salida de motor y en el esquema desde una lista. Un cable de motor demasiado largo se señala en las propuestas.

## 0.5.0

- **Automatismos guiados por la referencia**: salida de motor asistida (`auto.motor.feeder`), esquema completo desde la lista de motores, alumbrado, tomas y calefacción (`auto.installation`), propuestas corregidas con un clic (`auto.proposals`), contactos restantes de un aparato (`auto.device.complete`), datos de las referencias copiados en el esquema (`auto.reference.sync`). Véase [Automatismos de dibujo](automatismes.md).
- **Inicio**: la aplicación se publica precompilada y sin idiomas no utilizados.
- **Esquemas tipo**: la salida con variador tiene su contactor de línea y su mando marcha/paro; los textos de las salidas inversora y estrella-triángulo ya no se superponen.

## 0.4.0

- **Archivos DWG**: importación de un dibujo (`file.import.dxf`) y exportación de las hojas (`file.export.dwg`), sin otro programa.
- **Taller en línea**: su archivo se abre directamente (`file.open.web`), con el cajetín, los cables y las secciones de los hilos; no hace falta cuenta.
- **Tarjeta gráfica**: dibujo acelerado en prueba, que se activa en Ajustes › Dibujo.
- **Primeros pasos**: un panel acompaña el primer esquema y muestra las zonas de la pantalla, los automatismos y los ajustes útiles; se abre en cada inicio hasta marcar «Do not show at launch» (`help.gettingstarted.toggle`). La ayuda (`F1`) se muestra en una ventana de LammeCAD, con búsqueda y la página [Su primer esquema](premiers-pas.md).
- **Un comienzo más sencillo**: la **vista simple** (Simple view) reduce los menús, la barra y el carril a lo esencial; está activa en el primer inicio y **Show everything** devuelve todos los comandos (`view.simple.toggle`). **Proyecto de ejemplo** de cuatro folios para explorar sin riesgo (`file.sample`).
- **Esquemas tipo**: seis macros iniciales más (inversión de giro, estrella-triángulo, arrancador suave, bomba de elevación, telerruptor, relé de seguridad). La simulación admite telerruptores, relés biestables y doble temporización.
- **Como en un programa profesional de esquemas**: marcas de error en el folio durante la verificación continua (rojo error, naranja advertencia); salto por referencia cruzada contacto ↔ bobina y entre reenvíos de folio, Ctrl+Mayús+X (`tag.xref.goto`, una bobina recorre sus contactos); hoja de cálculo del proyecto (referencias, hilos, bornes, cables) con orden, filtro y modificación masiva en un solo paso de deshacer (`window.data.table`).
- **Regletas**: puentes en varios rangos (izquierda/derecha), conversión de puentes enchufables (`terminal.jumper.convert`), renumeración desde un borne (`terminal.renumber.from`), numeración de niveles (`terminal.levels.naming`), hilos por lado (`terminal.capacity`), métodos por raíz (`terminal.method.edit`, `terminal.method.update`), configuraciones de hojas de regleta (`terminal.genconfig`), colocar un borne de la regleta (`terminal.place`).
- **Artículos**: etiquetas de terminales por canal, comprobar y aplicar (`article.pins.check`, `article.pins.apply`), inserción por artículo (`article.insert`).
- **Designación**: orden de los aspectos IEC 81346 (`tag.aspects.settings`), selector en árbol de función o ubicación (`tag.aspect.pick`), vista por aspecto (`tag.aspect.view`).
- **Macros**: familias de variantes, filtros y puntos de opción (`macro.smart.edit`, `macro.filter`, `macro.variant`, `macro.option.fill`); generación de un proyecto desde una descripción XML con opciones (`project.recipe.run`).
- **Exportación**: selección a Excel (`file.export.selection`) y configuraciones de exportación con nombre (`file.export.config.save`, `file.export.config.run`).
- **Implantación**: generación automática (`layout.generate`), cotas del material (`layout.dimension.auto`), canaletas dimensionadas según los hilos, necesidad de ventilación o climatización en el balance térmico.
- **Autómatas**: bastidores de extensión, bornes comunes en los folios de tarjetas, tarjetas en la lista de materiales, vínculo de un símbolo con un canal (`plc.symbol.link`), referencias cruzadas de E/S (`plc.io.cross.reference`), comparación con una tabla de símbolos del programa (`plc.program.link`).
- **Símbolos**: posición de la referencia y de los números de bornes ajustable en el editor.
- **Informes**: informe personalizado creado mediante formulario (`report.custom.create`).
- **Regletas**: vista esquema de una regleta (`terminal.diagram.view`).
- **Verificación**: reparación de vínculos a un símbolo o hilo desaparecido (`project.repair`).
- **Ayuda**: registro de eventos (`help.log.open`), búsqueda en la ayuda (`help.search`), tutorial guiado (`help.tutorial.start`), informar de un problema (`help.report.issue`).
- **Visualización y ajustes**: barra de herramientas ocultable (`view.toolbar.toggle`), actualizar (`view.refresh`), unidades de visualización mm o pulgadas (`env.units.set`), norma de dibujo del proyecto (`env.standards.set`).
- **Catálogo de material**: ya no se incluye ningún artículo de fabricante, la base inicial está vacía; importe el archivo oficial del fabricante (BMEcat, Excel, CSV). Sus bases existentes no cambian. **Ayuda**: licencias completas de terceros (`help.license.thirdparty`).

## 0.2.1

- Cuadros de mensaje y componentes de terceros en el idioma de la interfaz.

## 0.2.0

- Búsqueda e instalación de actualizaciones desde las versiones publicadas (`help.update.check`).
