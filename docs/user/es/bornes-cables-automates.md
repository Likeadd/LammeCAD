# Bornes, cables y autómatas

## Regletas de bornes

- **Generar una regleta de bornes** (`terminal.strip.generate`, parcial).
- **Vista esquema de los bornes** (`terminal.diagram.view`, clic derecho en una regleta del explorador): muestra el folio dibujado de la regleta (bornes, puentes, hilos y cables de cada lado). Si falta o no está al día, primero se crea o actualiza (un paso de deshacer); si no, no se escribe nada.
- **Añadir un borne** (`terminal.add`, parcial) y **Numeración automática de bornes** (`terminal.number.auto`, parcial).
- Los bornes se numeran por nivel; el vínculo borne-símbolo se limita al nivel 1.
- **Puentes en varias filas** (`terminal.bridge.add`): hasta 4 filas a la izquierda y 4 a la derecha por borne (`terminal.capacity`, que también fija el número máximo de hilos por lado, señalado por `terminal.check`). Dos puentes pueden solaparse si usan posiciones distintas.
- **Convertir los puentes enchufables en puentes mecánicos** (`terminal.jumper.convert`): cada uno toma la primera posición libre; los no convertibles se explican en el registro.
- **Numeración de pisos** (`terminal.levels.naming`): primer nombre de piso (1, A, a…) y secuencia. **Renumerar desde aquí** (`terminal.renumber.from`): números bloqueados desde el borne elegido; un número duplicado se rechaza.
- **Métodos de regleta** (`terminal.method.edit`): ajustes por raíz de referencia (X, XP…) aplicados al crear la regleta y a los bornes añadidos; **Actualizar según el método** (`terminal.method.update`) los vuelve a aplicar.
- **Configuraciones de generación** (`terminal.genconfig`): formatos de folio con nombre, uno por defecto.
- **Colocar un borne de la regleta** (`terminal.place`): elige un borne aún no dibujado y lo coloca con un clic, ya vinculado.
- No disponible: conectores (`connector.create`, `connector.pin.assign`).

## Cables

- **Crear un cable** (comando `cable.new`, parcial).
- **Asignar un hilo a un cable** (comando `cable.assign-cores`, parcial). Los extremos de un conductor aún no se conectan a bornes mediante comando.
- La verificación de los cables (conductores, colores IEC) está **À VALIDER** (por validar).
- **Propiedades del cable** (`cable.properties`): designación única, referencia, tipo, número de conductores (al menos los asignados), sección, conductor de protección, longitud, origen y destino (designación de una regleta de bornes, un componente o un autómata); las anomalías del cable se muestran tras la validación.
- No disponible: lista de cables específica (`cable.list.report`, véase [Informes](rapports-catalogue.md)).

## Autómatas

- **Asistente de entradas/salidas** (`plc.io.wizard`, parcial).
- **Direccionamiento automático** (`plc.address.auto`, parcial). Los formatos de direccionamiento son configurables. El formato «Posición» escribe las direcciones como estación : rack : tarjeta : canal (campos `{R}`, `{M}` y `{C}`). En una tarjeta mixta, los canales se numeran seguidos (8 entradas y luego 8 salidas: la primera salida es el canal 8), para que dos canales nunca tengan la misma dirección.
- **Referenciar los cables origen/destino** (`cable.tag.ends`): el cable seleccionado, o todos los cables, toma la referencia «origen/destino» a partir de las referencias de sus extremos (p. ej. ARMARIO/BOMBA); una referencia ya usada recibe «-2». Se deshace en un solo paso.
- **Controles antes de la entrega** (`check.project`): la verificación del proyecto señala, como información, los cables sin longitud y los canales de autómata asignados sin comentario.
- **Importar entradas/salidas** (`plc.io.import`, parcial): columnas Dirección, Señal (mnemónico), Comentario, Tipo (DI, DO, AI, AO) y Autómata (opcional). Los canales son los de las tarjetas ya creadas: una dirección desconocida se rechaza. Los conflictos (tipo distinto, dirección duplicada, valor sustituido, señal ya asignada a otro canal) se escriben en el registro; un solo paso de deshacer.
- **Configurador de autómata** (`plc.configure`, `plc.configure.new`): marca, referencia de la CPU, tarjetas introducidas por su referencia (designación y canales completados desde la base de artículos o las tarjetas ya usadas; si no, canales a introducir: `DI16`, `DO8`, `DI8 DO8`, `AI4`), y luego mnemónico y comentario de cada canal (se puede pegar una columna de Excel). «Aplicar» crea o actualiza el autómata, sus tarjetas, las direcciones, una hoja de configuración (bastidor y tabla de tarjetas) y una hoja por tarjeta (16 canales por hoja) en un solo paso de deshacer. Cada canal con nombre recibe un símbolo de canal al que se conectan sensores y actuadores; los canales sin mnemónico se dibujan como «reserva». El cableado añadido en estas hojas se conserva en cada actualización (`plc.folios.cards`). Los símbolos de canal son símbolos normales del proyecto: verificados, localizables y desplazables (su posición se conserva). Un canal sin mnemónico no se señala como anomalía. Al eliminar el autómata se retiran también sus hojas dibujadas y sus símbolos de canal; una lista de E/S ya generada en hojas (`plc.io.generate`) se actualiza con él.
- La biblioteca contiene 40 modelos de autómata genéricos (`assets/plc`). No se incluye ningún dato de fabricante.
- **Bastidores de ampliación**: en el configurador, la columna «Bastidor» coloca una tarjeta en el bastidor principal (0) o en uno de ampliación (1, 2…); su posición se escribe entonces «1.3». Dos tarjetas no pueden ocupar el mismo emplazamiento del mismo bastidor.
- **Bornes comunes**: cada folio de tarjeta dibuja, tras los canales, las bornes comunes: «M» para las entradas digitales, «L+» y «M» para la alimentación de las salidas digitales, «M ana» para los canales analógicos. Esta marcación es genérica (IEC 61131-2): compruebe el conexionado real en el manual de la tarjeta.
- **Lista de materiales**: la referencia de cada tarjeta introducida en el configurador entra en la lista de materiales (marca «autómata:tarjeta»).
- **Vincular el símbolo a una entrada/salida** (`plc.symbol.link`): seleccione un símbolo del esquema y elija el canal en la lista; mismas comprobaciones que `plc.io.assign`.
- **Referencias cruzadas de E/S** (`plc.io.cross.reference`): para cada canal, la dirección, el nombre simbólico, la ubicación del símbolo del canal y todos los usos del aparato conectado (bobina, contactos) con su folio.columna; en el registro, y exportación Excel/CSV cuando se indica un archivo.
- **Vincular un programa de autómata** (`plc.program.link`): elija la tabla de símbolos exportada por su software de programación (CSV o Excel, columnas Nombre, Dirección, Comentario). «%IX0.0», «%I0.0», «I0.0» y «E0.0» se reconocen como el mismo canal; marcas, temporizadores y bloques se ignoran. Las diferencias (dirección ausente del proyecto o del programa, nombre o comentario distinto) se escriben en el registro y el programa propone tomar los nombres del autómata. La ruta del archivo se guarda en el autómata: volver a lanzar la orden repite la comparación. Un solo paso de deshacer.

## Accesorios, construcción de cables y tensiones

- **Accesorios de regleta** (`terminal.accessories`): topes, placas finales o marcadores añadidos una vez por regleta con bornes en la lista de materiales (p. ej. `2*TOPE; 1*PLACA`). Sin regleta elegida en el explorador, el valor es el predeterminado del proyecto; «-» en una regleta: ningún accesorio.
- **Construcción del cable**: en las propiedades del cable, estándar, apantallado, pares trenzados o pares trenzados apantallado. Aparece en las listas de cables.
- **Tensión del potencial** (`wire.class.voltage`): da una tensión con nombre (p. ej. +24VDC) al potencial de los hilos seleccionados; el potencial debe tener nombre. La tensión sigue al nombre del potencial y aparece en las listas de hilos y señales. La verificación del proyecto señala dos tensiones distintas unidas en un mismo potencial.
