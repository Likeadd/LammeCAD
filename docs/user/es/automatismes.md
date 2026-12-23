# Automatismos de dibujo

LammeCAD lee las referencias de su base de artículos y las usa para dibujar, dimensionar y comprobar. Las opciones propuestas son una **ayuda**: deben ser validadas por un electricista o una oficina técnica antes de cualquier uso real.

## Una salida de motor en tres datos

Menú **Insertar**, `auto.motor.feeder`:

1. Indique el nombre del motor, su potencia y su arranque: directo, dos sentidos, estrella-triángulo, arrancador suave o variador.
2. LammeCAD muestra la corriente, el disyuntor motor, el contactor o el variador, y la sección del cable.
3. Confirme y haga clic en la hoja: la potencia y el mando se dibujan con sus referencias.

Si conoce la corriente de la placa del motor, introdúzcala: sustituye al valor indicativo de la tabla. Sin fabricante preferido, LammeCAD prefiere una salida completa de una sola marca.

## Todo el esquema desde una lista

Menú **Insertar**, `auto.installation`. Añada sus receptores uno a uno, o lea una tabla Excel o CSV cuyas columnas sean, en orden: nombre, potencia, arranque o uso, corriente, longitud del cable en metros. Las dos últimas son opcionales. El material se elige mientras escribe. Se crea una hoja por motor, con la alimentación de 24 V y la parada de emergencia si las deja marcadas. Un solo deshacer lo retira todo.

La parada de emergencia dibujada corta la alimentación de los mandos. No sustituye un estudio de seguridad de la máquina. Un variador se corta con su contactor de línea; su orden de marcha, sus ajustes y su entrada de seguridad deben completarse según su manual.

### Alumbrado, tomas y calefacción

La columna del arranque acepta también alumbrado, tomas de corriente, calefacción y toma trifásica. LammeCAD elige entonces una protección de 30 mA: un disyuntor diferencial o, si no lo hay, un interruptor diferencial seguido de un disyuntor. Los circuitos se dibujan uno al lado del otro, con bornes, cable y conductor de protección, y se reparten entre las tres fases. Una potencia excesiva para un solo circuito se señala: repártala en varias líneas.

### Longitud del cable y caída de tensión

Introduzca la longitud del cable, en la salida de motor o en la lista: LammeCAD calcula la caída de tensión y aumenta la sección si supera el 5 %, o el 3 % para el alumbrado. La longitud se anota en el cable dibujado. Sin longitud, la sección se calcula solo para la corriente, y la ventana lo recuerda.

## Las propuestas

Menú **Verificación**, `auto.proposals`. La ventana sigue abierta mientras dibuja y señala:

- un disyuntor motor cuyo rango no contiene la corriente del motor;
- un contactor demasiado pequeño, o una bobina alimentada a otra tensión que la suya;
- un cable de motor menor que la sección calculada, o demasiado largo para su sección si se ha introducido su longitud;
- un aparato sin referencia, una bobina sin contacto, un motor sin potencia.

Un botón muestra el aparato en su hoja; el otro corrige, o abre la ventana que permite hacerlo. Todas las correcciones directas se aplican y se deshacen en un solo paso.

## Lo que aporta cada referencia

Al elegir una referencia, su calibre, su rango de ajuste, su tensión de bobina y sus contactos se copian en el aparato. Un valor introducido a mano nunca se sustituye. Para un proyecto anterior: menú **Componentes**, `auto.reference.sync`.

Para terminar un contactor o un relé, seleccione su bobina y luego `auto.device.complete`: cada clic coloca el contacto siguiente, y la herramienta se detiene cuando la referencia no tiene más.

`article.insert` funciona también con una referencia importada sin dibujo: el símbolo sale de su categoría y de sus polos.

## Límites

- Las corrientes proceden de una tabla indicativa (IEC 60947-4-1 anexo G, 4 polos, 50 Hz): la placa del motor prevalece.
- Los calibres y secciones de los circuitos de alumbrado, tomas y calefacción son los valores usuales de la norma francesa NF C 15-100, con cos φ = 1. No se comprueba el número de puntos por circuito.
- La caída de tensión se calcula del cuadro al receptor, cable de cobre, con cos φ = 0,85 para un motor y 1 para un circuito. No se cuentan la caída aguas arriba del cuadro ni la del arranque de un motor.
- Los límites del 5 % y del 3 % son los de una instalación alimentada por la red pública en Francia.
- No se comprueban la coordinación ni el poder de corte.
- El mando de las salidas dibujadas es de 24 V continua.
- Un dato ausente de la ficha de un artículo queda ausente: nunca se adivina.
