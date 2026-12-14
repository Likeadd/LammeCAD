# Primeros pasos

## Proyecto

- **Al iniciar**, la ventana se abre maximizada y la pantalla de inicio pide crear o abrir un proyecto. Un proyecto nuevo debe guardarse en el ordenador antes de empezar; cerrar la pantalla de inicio cierra LammeCAD. Un proyecto abierto con doble clic omite esta pantalla; una copia de recuperación de un proyecto nunca guardado debe guardarse primero (si se rechaza, vuelve la pantalla de inicio).
- **Tamaño de pantalla**: cada ventana cabe en la pantalla que la muestra (nunca más grande, nunca en parte fuera de la pantalla); una ventana demasiado alta desplaza su contenido. En una pantalla poco alta (menos de 700 puntos una vez aplicada la escala de la interfaz, por ejemplo 1366 × 768 al 125 % o 1024 × 600), los paneles apilados pasan a pestañas de un mismo panel: Propiedades, Biblioteca y Vista previa a la derecha, Explorador, Historial y Capas a la izquierda. Una disposición guardada tiene prioridad.
- **Nuevo proyecto** (`file.new`, parcial) y **Abrir un proyecto** (`file.open`, parcial): un proyecto es un archivo `.vcad` (base de datos SQLite).
- **Guardar** (`file.save`) y **Guardar como** (`file.save.as`): escritura atómica (archivo temporal y luego sustitución), verificación de integridad al abrir.
- **Abrir en solo lectura** (`file.open.readonly`): no es posible ninguna modificación (banner arriba, «(solo lectura)» en el título); la navegación, la búsqueda, la exportación y la impresión siguen siendo posibles. Un proyecto ya abierto en otro lugar se ofrece en solo lectura; un archivo de solo lectura en el disco se abre así automáticamente. **Guardar** pasa entonces por **Guardar como**: la copia guardada es modificable y el original nunca se sobrescribe.
- **Lista de proyectos recientes** (parcial).
- El proyecto aún no se puede cerrar con un comando específico, ni guardar automáticamente ni respaldar de emergencia (véase [Limitaciones conocidas](limites.md)).

## Deshacer y rehacer

- **Deshacer** (`edit.undo`, Ctrl+Z) y **Rehacer** (`edit.redo`, Ctrl+Y, parcial).
- Cada acción de modificación forma un paso de deshacer. Deshacer restaura exactamente el estado anterior.
- El historial de deshacer no se conserva entre dos sesiones.

## Visualización

- Acercar y alejar con la rueda del ratón (`view.zoom.in`, `view.zoom.out`, parcial).
- Ajustar a la hoja (`view.zoom.fit`, parcial).
- Desplazar la vista: clic de rueda mantenido (parcial).

## Idioma y tema

- **Elegir el idioma** (`env.language.set`): francés o inglés. El idioma se aplica en el **próximo arranque**. El inglés cubre solo la interfaz; los mensajes de cálculo, de excepciones y de exportaciones siguen en francés.
- **Elegir el tema** (`view.theme.toggle`): el botón recorre claro, oscuro, alto contraste y sistema. Todavía no existe un selector directo.

## Dónde están los comandos

Los comandos están agrupados en menús, entre ellos «Informes», «Catálogo de artículos», «Cuadros y circuitos» e «Implantación». Cada comando tiene un identificador de registro (p. ej. `power.balance`), indicado entre paréntesis en esta documentación.

## Disposiciones de trabajo y paneles

- **Disposición de trabajo** (`window.workspace.preset`, menú Ventana): «Edición esquemática», «Implantación de armario» (abre la ventana de implantación), «Verificación» y «Cableado». Las hojas abiertas y el proyecto no cambian.
- **Disposiciones personales**: `window.workspace.save`, `window.workspace.load`, `window.workspace.delete`; `window.workspace.reset` restablece la disposición por defecto. Los nombres `schematic`, `layout`, `verification` y `wiring` están reservados.
- **Mostrar u ocultar un panel**: `window.panel.explorer`, `window.panel.history`, `window.panel.layers`, `window.panel.results`, `window.panel.properties`, `window.panel.library`, `window.panel.preview` (menú Ventana).

## Interfaz depurada (carril y dock)

En el primer arranque, LammeCAD se abre con la interfaz **depurada**; sus disposiciones guardadas no se modifican. La elección se hace en Vista › Interfaz (`view.interface.set`): «Depurada» o «Clásica» (paneles anclados, dos filas de dominios, barra de estado). Las disposiciones «Edición esquemática», «Implantación de armario», «Verificación» y «Cableado» se basan en paneles anclados y pasan a la presentación clásica.

- **Barra superior**: proyecto y hoja activos (un clic cambia el nombre de la hoja, `folio.rename`), indicador de guardado (verde: guardado; naranja: modificado), búsqueda `tools.search` (Ctrl+K), deshacer / rehacer, apariencia, menú «≡» que contiene todos los menús.
- **Carril** (`window.space.toggle`): Proyecto, Símbolos, Bornes, Cables, Autómatas, Implantación, Informes, Control. Un clic abre el panel flotante del espacio; un segundo clic o Esc lo cierra. Los mosaicos lanzan comandos existentes del registro.
- **Dock de herramientas**: selección, símbolo, hilo, cable, texto, designación; la herramienta activa aparece resaltada. El botón «+» añade o quita cualquier comando del registro que tenga icono; un clic derecho sobre un botón lo mueve o lo quita; `view.dock.reset` restablece las herramientas por defecto.
- **Minibarra contextual** junto a la selección, **tarjeta de propiedades** arriba a la derecha («Todas las propiedades» abre el inspector completo), **posición, zoom y cuadrícula** abajo a la izquierda.
- **Opciones** (menú Vista › Interfaz): `view.dock.toggle`, `view.card.toggle`, `view.minibar.toggle`, `view.statusbar.toggle`, `view.rail.labels.toggle`. Todo sigue accesible con Ctrl+K y mediante el menú «≡».
