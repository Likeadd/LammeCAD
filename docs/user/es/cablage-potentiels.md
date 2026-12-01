# Cableado y potenciales

## Hilos

- **Dibujar un hilo** (`draw.wire`, parcial): hilo ortogonal.
- **Designación automática de hilos** (`wire.number.auto`): véase [Designación y referencias cruzadas](reperage.md).
- **Retención de cableado**: un hilo sigue a un símbolo desplazado. Limitación: los hilos en T sobre un hilo retenido no lo siguen.
- **Clases de hilos (tensiones)**: Alt+1 Potencia, Alt+2 Mando CA, Alt+3 Mando CC +, Alt+4 0 V CC, Alt+5 Neutro, Alt+6 PE, Alt+7 Alta tensión, Alt+8 Señal/bus, Alt+0 automático. Sin selección, la tecla elige la clase de la herramienta Hilo y la activa; con hilos seleccionados, asigna la clase a **todo su potencial** (un paso de deshacer). En automático, un hilo trazado desde un hilo clasificado toma su clase. Cada clase tiene su color, su grosor y su trazo en pantalla, en la impresión y en el PDF (PE a trazos, señal punteada); la clase actual se muestra al pie de la hoja. **Comprobar las clases de hilos** (`wire.class.check`) señala los potenciales que mezclan clases (24 V conectado a 230 V…). Colores modificables por proyecto (`wire.class.<id>.color` en #RRGGBB, `.width`, `.dash`); colores por defecto habituales, a validar por su oficina técnica. La exportación XML de intercambio aún no transporta la clase.
- **Designación manual de un hilo** (`wire.number.manual`, F2 sobre un hilo): el número lo lleva el **potencial**; se escribe y se bloquea en todos sus hilos. Un número ya bloqueado en otro potencial se rechaza; un valor vacío devuelve el potencial a la numeración automática, que nunca modifica un número bloqueado.
- **Cortar un hilo en dos** (`wire.break`, herramienta): clic sobre el hilo = corte en el punto de captura, las dos partes permanecen en el mismo potencial; Shift+clic = corte con una separación de un paso de cuadrícula (dos potenciales, la 2.ª parte pierde su número). Se rechaza en un extremo o un codo. Un conductor de cable asignado al hilo permanece en la 1.ª parte (se avisa).
- **Trazar un hilo** (`wire.trace`): resalta todos los miembros del potencial del hilo, en todas las hojas, y los enumera en el registro; Esc borra el trazado. No se escribe nada en el proyecto.
- **Asignar un color de hilo** (`wire.color.assign`): código IEC 60757 (BK BN RD OG YE GN BU VT GY WH PK TQ GNYE), sobre los hilos seleccionados o todo su potencial. Verde-amarillo fuera de un potencial PE: advertencia (regla de verificación «cable.wire-protective-color»). Tabla **À VALIDER** (por validar) por un electricista/oficina técnica.
- **Calcular la longitud de los hilos** (`wire.length.calc`): estimación **orientativa, no conforme**, nunca guardada: distancia de Manhattan entre los centros de los elementos de implantación de los dos extremos (mismo armario, misma cara) + una reserva por extremo (150 mm por defecto, ajuste de proyecto «wire.length.reserve»). No se tienen en cuenta canaletas ni recorridos. **À VALIDER** (por validar) por un electricista/oficina técnica antes de cualquier uso real.

## Potenciales

- Los potenciales se **calculan** a partir de las uniones y los terminales; nunca se introducen ni se guardan como dato del proyecto.
- Las anomalías relacionadas con los potenciales aparecen en el panel Resultados.
- Los potenciales abarcan los aparatos de varios terminales.

## Limitaciones

- **Dibujar un embarrado** (`draw.bus`) aún no está disponible.
- El color de un hilo aún no se refleja en el trazo.
