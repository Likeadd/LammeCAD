# Su primer esquema

Esta página es para quien nunca ha usado LammeCAD. Al final tendrá un pulsador que enciende un piloto, con sus designaciones. La interfaz existe en francés y en inglés; aquí se citan los nombres en inglés.

## El panel «Getting started»

Al iniciar, el panel **Getting started** (`help.gettingstarted.toggle`) aparece a la derecha de la hoja. Tiene cuatro pestañas:

- **Draw**: los pasos del primer esquema. Se marcan solos.
- **Screen**: haga clic en una línea y la zona queda enmarcada en la ventana.
- **Automatic**: lo que LammeCAD hace por usted.
- **Settings**: los ajustes útiles al principio.

Marque **Do not show at launch** cuando ya no lo necesite. Para volver a verlo: menú **Help**, **Getting started**. El ajuste está también en **Settings**, sección **General**.

## Vista simple y proyecto de ejemplo

En el primer inicio, LammeCAD solo muestra los comandos útiles para empezar. **Show everything**, al final del menú, los devuelve todos; **Simple view**, en el menú **View**, hace lo contrario (`view.simple.toggle`). Incluso en la vista simple, `Ctrl+K` encuentra todos los comandos.

Para ver un proyecto terminado, abra **Sample project** desde la pantalla de inicio o el menú **File** (`file.sample`): alimentación y seguridad, bomba, cinta transportadora, alumbrado. Puede modificarlo todo; nada se guarda sin su acuerdo.

## Palabras que conviene conocer

| Palabra | Qué es |
|---|---|
| Folio | Una hoja del proyecto |
| Símbolo | El dibujo de un aparato: pulsador, relé, motor |
| Terminal | El extremo de un símbolo, donde llega un hilo |
| Designación | El nombre del aparato: S1, K1, M1 |
| Regleta | La fila de bornes que une el armario con el exterior |
| Cajetín | El marco al pie de la hoja: título, cliente, fecha |

## Dibujar

1. Pulse `S`, escriba «button», elija un símbolo y haga clic en la hoja (`symbol.insert`).
2. Coloque un piloto debajo del mismo modo. `Esc` detiene la colocación.
3. Haga clic en el terminal inferior del pulsador y luego en el superior del piloto: el hilo termina solo (`draw.wire`, tecla `W`, para elegir los codos).
4. Pulse `N`: cada aparato recibe su designación (`tag.auto`). Para cambiar una, haga clic en el aparato y modifique **Tag** en las propiedades.
5. Guarde con `Ctrl+S` (`file.save`).

¿Un error? `Ctrl+Z` deshace tantas veces como haga falta (`edit.undo`).

## Cómo hacer para…

- **Girar un símbolo**: `R`. Reflejarlo: `M`.
- **Añadir un folio**: menú **Insert**, nuevo folio (`folio.add`). Con las fases ya trazadas: folio de potencia (`folio.add.power`). Con 24 V y 0 V: folio de mando (`folio.add.control`).
- **Trazar tres fases a la vez**: `Mayús+W` (`draw.wire.multi`).
- **Añadir el contacto de un relé**: seleccione la bobina y pulse `Mayús+C` (`contact.from.coil`).
- **Ver toda la hoja**: `Ctrl+0`. Zoom: la rueda del ratón.
- **Encontrar un comando**: `Ctrl+K` y escriba lo que busca.
- **Entregar el esquema a alguien**: menú **File**, exportar a PDF (`file.export.pdf`).

## Lo que LammeCAD hace por usted

- **Numerar los hilos**: `Mayús+N` (`wire.number.auto`). Los hilos unidos entre sí llevan el mismo número.
- **Buscar errores**: `F6` (`check.conformity`). Un doble clic lleva al defecto.
- **Probar el esquema**: `Ctrl+F6` (`sim.toggle`). Haga clic en el pulsador: el piloto se enciende.
- **Preparar el armario**: generar la implantación (`layout.generate`).
- **Crear el dossier**: menú **Reports**, generar el dossier (`report.dossier.generate`).

Los controles y los cálculos son indicativos. Haga validar un esquema real por un electricista o una oficina técnica.

## Para ir más lejos

- [Dibujo rápido](dessin-rapide.md)
- [Símbolos](symboles.md)
- [Bornes, cables y autómatas](bornes-cables-automates.md)
- [Atajos de teclado](raccourcis.md)
