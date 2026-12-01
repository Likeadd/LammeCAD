# Ajustes y atajos de dibujo

## Ventana «Ajustes»

Apertura: **Ajustes…** (`settings.open`, Ctrl+Comma) o menú ⚙ de la barra superior. La ventana permanece abierta mientras trabaja: **cada ajuste se aplica y se guarda al instante** (sin botón «Aplicar»). El campo de búsqueda filtra los ajustes de todas las secciones (se ignoran mayúsculas y acentos). El botón ↺ de una línea restablece el valor por defecto del ajuste; **Restablecer la sección** restablece toda la sección visible. **Importar…** y **Exportar…** intercambian un archivo JSON de ajustes (ajustes y atajos) entre dos instalaciones; un archivo ilegible no cambia nada, los valores rechazados se ignoran uno a uno.

| Sección | Ajustes |
|---|---|
| Dibujo | mostrar la cuadrícula, ajuste a la cuadrícula, ajuste a objetos, reglas graduadas, paso de cuadrícula de los nuevos proyectos (mm), modo ortogonal, color de los hilos trazados (código IEC 60757), numeración automática de los hilos trazados, altura del texto introducido (mm), visualización de designaciones, números de hilo, nombres de terminales, referencias, puntos de unión y marcadores de bornes no conectados |
| Proyecto (nuevos proyectos) | formato de hoja (A4 a A0), orientación, cajetín (estándar o ampliado), regla de designación, numeración de hilos, marco de las hojas (banda de columnas numeradas arriba, por defecto, o columnas y filas en los cuatro lados; modificable después con `view.frame.style`, sin efecto sobre las columnas ni las referencias), formato de las referencias (`/6.9`, `6-9` o `6.9`; modificable después por proyecto en los ajustes de designación, los proyectos existentes conservan `/6.9`); alturas de las designaciones, de los números de hilo y de los números de bornes (mm, de 1 a 10) **del proyecto abierto**, aplicadas en pantalla, en la impresión y en las exportaciones, reversibles con Ctrl+Z |
| Interfaz | presentación Depurada / Clásica, dock de herramientas, tarjeta de propiedades, minibarra, barra de estado, etiquetas del carril, idioma (en el próximo arranque), enlace a la ventana **Apariencia** (`appearance.open`), restablecimiento del dock |
| Archivos | guardado automático (activado, intervalo de 30 a 1 800 s), número de copias de seguridad conservadas por proyecto, carpeta por defecto de apertura y guardado, base de artículos actual (abrir una base, cargar la base inicial), carpeta de las bibliotecas de símbolos (información) |
| Atajos | editor de atajos (véase más abajo) |

Los ajustes de la sección **Proyecto**, el paso de cuadrícula y el color de hilo no modifican los proyectos existentes: el formato, el paso de cuadrícula, el cajetín y las reglas de designación se escriben en cada **nuevo** proyecto (propiedades del proyecto, modificables después); un proyecto nuevo sigue «sin modificar». La numeración automática de un hilo trazado es una operación de deshacer aparte.

## Teclas de dibujo rápido

Estas teclas están activas cuando el foco no está ni en un campo de texto ni en una lista o un árbol (donde sirven para la entrada y la navegación). Los atajos con Ctrl siguen activos en todas partes, salvo Ctrl+A, C, V, X, Y, Z y Ctrl+1 a 9 en un campo de texto.

| Tecla | Comando |
|---|---|
| W | Hilo (`draw.wire`) |
| S | Símbolo: búsqueda en el cursor (`symbol.insert`), Enter coloca el símbolo elegido |
| Shift+S | Insertar el último símbolo (`symbol.last`) |
| Ctrl+1 a Ctrl+9 | Insertar el símbolo reciente n.º 1 a 9 (`symbol.recent.1` a `symbol.recent.9`) |
| C | Nuevo cable (`cable.new`) |
| T | Texto (`draw.text`) |
| N | Designar todo el proyecto (`tag.auto`) |
| B | Añadir bornes (`terminal.add`, requiere una regleta de bornes) |
| Esc | Herramienta de selección (`draw.select`): cancela la herramienta en curso y después vacía la selección |
| Enter | Repetir el último comando (`edit.repeat`): solo sobre un lienzo vacío (herramienta de selección, nada seleccionado); en caso contrario Enter valida la herramienta en curso |
| R, Shift+R, M | Girar, girar en sentido inverso, simetría: sobre la selección o sobre el símbolo que se está colocando |
| F8 | Modo ortogonal (`view.ortho.toggle`) para Línea y Polilínea; los hilos son siempre ortogonales |
| F7, F9 | Cuadrícula, ajuste a la cuadrícula |
| Z | Zoom a la selección (`view.zoom.selection`); sin selección: zoom extendido |
| Ctrl+0 | Zoom extendido (`view.zoom.fit`) |
| Ctrl+D | Duplicar, copia desplazada dos pasos de cuadrícula (`edit.duplicate`) |
| Shift+F1 | Guía rápida imprimible (`help.shortcuts.sheet`) |

La barra espaciadora mantenida sigue sirviendo para desplazar la vista (con el botón izquierdo); por tanto no es un comando. «Referencia» no tiene tecla: las referencias se calculan, no existe herramienta de colocación.

## Editor de atajos

Sección **Atajos** de los ajustes, o **Configurar los atajos** (`env.shortcuts.config`): lista con búsqueda de todos los comandos (título, menú, identificador o atajo). Haga clic en la casilla de un comando y pulse la combinación; Retroceso quita el atajo, Esc abandona. Si la tecla ya pertenece a otro comando, el editor lo indica y propone **Reemplazar** (el otro comando pierde su tecla) o **Cancelar**. Las teclas Esc (reservada a la herramienta de selección) y Alt+F4 no son asignables. ✕ quita el atajo, ↺ restablece el original, **Restablecer todo** restablece todos los atajos. **Importar…** y **Exportar…** intercambian un perfil JSON; los comandos desconocidos, los atajos mal formados y los conflictos se ignoran y se cuentan. El dock, las descripciones emergentes, los menús y la guía rápida muestran siempre el atajo real.

Atajos por defecto: véase [Atajos de teclado](raccourcis.md).
