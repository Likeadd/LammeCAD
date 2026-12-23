# Automatismos de dibujo

LammeCAD lee las referencias de su base de artículos y las usa para dibujar, dimensionar y comprobar. Las opciones propuestas son una **ayuda**: deben ser validadas por un electricista o una oficina técnica antes de cualquier uso real.

## Una salida de motor en tres datos

Menú **Insertar**, `auto.motor.feeder`:

1. Indique el nombre del motor, su potencia y su arranque: directo, dos sentidos, estrella-triángulo, arrancador suave o variador.
2. LammeCAD muestra la corriente, el disyuntor motor, el contactor o el variador, y la sección del cable.
3. Confirme y haga clic en la hoja: la potencia y el mando se dibujan con sus referencias.

Si conoce la corriente de la placa del motor, introdúzcala: sustituye al valor indicativo de la tabla. Sin fabricante preferido, LammeCAD prefiere una salida completa de una sola marca.

## Todo el esquema desde una lista

Menú **Insertar**, `auto.installation`. Añada sus motores uno a uno, o lea una tabla Excel o CSV cuyas columnas sean, en orden: nombre, potencia, arranque, corriente. El material se elige mientras escribe. Se crea una hoja por salida, con la alimentación de 24 V y la parada de emergencia si las deja marcadas. Un solo deshacer lo retira todo.

La parada de emergencia dibujada corta la alimentación de los mandos. No sustituye un estudio de seguridad de la máquina. La alimentación de los variadores no se corta con esta parada.

## Las propuestas

Menú **Verificación**, `auto.proposals`. La ventana sigue abierta mientras dibuja y señala:

- un disyuntor motor cuyo rango no contiene la corriente del motor;
- un contactor demasiado pequeño, o una bobina alimentada a otra tensión que la suya;
- un cable menor que la sección calculada;
- un aparato sin referencia, una bobina sin contacto, un motor sin potencia.

Un botón muestra el aparato en su hoja; el otro corrige, o abre la ventana que permite hacerlo. Todas las correcciones directas se aplican y se deshacen en un solo paso.

## Lo que aporta cada referencia

Al elegir una referencia, su calibre, su rango de ajuste, su tensión de bobina y sus contactos se copian en el aparato. Un valor introducido a mano nunca se sustituye. Para un proyecto anterior: menú **Componentes**, `auto.reference.sync`.

Para terminar un contactor o un relé, seleccione su bobina y luego `auto.device.complete`: cada clic coloca el contacto siguiente, y la herramienta se detiene cuando la referencia no tiene más.

`article.insert` funciona también con una referencia importada sin dibujo: el símbolo sale de su categoría y de sus polos.

## Límites

- Las corrientes proceden de una tabla indicativa (IEC 60947-4-1 anexo G, 4 polos, 50 Hz): la placa del motor prevalece.
- No se comprueban la coordinación, el poder de corte, la caída de tensión ni la longitud del cable.
- El mando de las salidas dibujadas es de 24 V continua.
- Un dato ausente de la ficha de un artículo queda ausente: nunca se adivina.
