# Dibujo y visualización

## Herramientas de dibujo

- **Dibujar un hilo** (`draw.wire`, parcial): hilo ortogonal entre dos puntos de conexión. Los hilos siguen a un símbolo desplazado (véase [Cableado y potenciales](cablage-potentiels.md)).
- **Dibujar una polilínea** (`draw.polyline`, parcial).
- **Bus** (`draw.bus`): trazo grueso ortogonal (1 mm) que representa un haz de conductores, con nombre al final (opcional). Es gráfico: los conductores que salen de él se unen con reenvíos de la misma etiqueta.
- **Seleccionar todo** (`edit.select.all`, parcial) y **Eliminar la selección** (`edit.delete`, parcial, tecla Delete).
- **Desplazar la vista**: clic de rueda mantenido. Un desplazamiento de la vista no modifica el proyecto.
- **Dibujar rápido**: teclas de herramientas (W, S, C, T, N…), repetición del último comando (Enter), últimos símbolos (Shift+S, Ctrl+1 a 9), modo ortogonal (F8), zoom a la selección (Z): véase [Ajustes y atajos de dibujo](parametres.md).

## Cuadrícula y ajuste

- **Mostrar la cuadrícula** (`view.grid.toggle`, F7) y **Ajustar a la cuadrícula** (`view.snap.toggle`, F9): ajustes de vista, conservados de una sesión a otra y nunca guardados en el proyecto. Sin ajuste a la cuadrícula, los terminales y los extremos de hilo siguen ajustándose. La barra de estado indica «AJUSTE: activo» o «inactivo».
- **Reglas graduadas** (`view.rulers.toggle`, Ctrl+R): reglas en mm de la hoja arriba y a la izquierda.

## Edición

- **Cortar**, **Copiar**, **Pegar** (Ctrl+X, Ctrl+C, Ctrl+V): lo pegado sigue al cursor; R y Shift+R giran, M aplica una simetría, un clic lo coloca, Esc cancela. **Pegar en el mismo lugar** (Ctrl+Shift+V) conserva las coordenadas. **Duplicar** (Ctrl+D) pega una copia desplazada dos pasos de cuadrícula sin tocar el portapapeles.
- Los símbolos pegados forman siempre un **equipo nuevo**: un contacto copiado solo no se asocia a la bobina de origen. Una designación libre se conserva (cortar-pegar); en caso contrario se recalcula. Los números de hilo no se copian. Los bornes, cables y autómatas no se copian: se muestra el número de vínculos perdidos.
- **Girar** (R, Shift+R) y **Simetría** (M) transforman la selección; los hilos conectados siguen a los terminales.
- **Cambiar nombre** (F2): designación de un equipo, contenido de un texto o nombre de la hoja si no hay nada seleccionado.
- **Invertir la selección** (Ctrl+Shift+I), **Buscar** (Ctrl+F), **Buscar y reemplazar** (Ctrl+H, vista previa antes de aplicar, un solo paso de deshacer).

## Salidas gráficas

- Exportación a PDF e impresión: véase [Importación, exportación e impresión](import-export-impression.md).

## Renderizado

- El dibujo lo calcula el procesador (Skia). La tarjeta gráfica puede tomar el relevo, en prueba: Ajustes › Dibujo, «Draw with the graphics card». El ajuste se desactiva solo en un escritorio remoto, una máquina virtual o con una tarjeta inadecuada.
- El tema (claro, oscuro, alto contraste) se aplica al lienzo y a los menús.
