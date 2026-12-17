# Novedades

## Versión en desarrollo (después de 0.2.1)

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
