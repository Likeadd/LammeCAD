# Bornes, cables y autómatas

## Regletas de bornes

- **Generar una regleta de bornes** (`terminal.strip.generate`, parcial).
- **Añadir un borne** (`terminal.add`, parcial) y **Numeración automática de bornes** (`terminal.number.auto`, parcial).
- Los bornes se numeran por nivel; el vínculo borne-símbolo se limita al nivel 1.
- No disponibles: puentes entre bornes (`terminal.bridge.add`), puentes de conexión (`terminal.jumper.add`), reordenación (`terminal.reorder`), vista esquema de los bornes (`terminal.diagram.view`), conectores (`connector.create`, `connector.pin.assign`).

## Cables

- **Crear un cable** (comando `cable.new`, parcial).
- **Asignar un hilo a un cable** (comando `cable.assign-cores`, parcial). Los extremos de un conductor aún no se conectan a bornes mediante comando.
- La verificación de los cables (conductores, colores IEC) está **À VALIDER** (por validar).
- **Propiedades del cable** (`cable.properties`): designación única, referencia, tipo, número de conductores (al menos los asignados), sección, conductor de protección, longitud, origen y destino (designación de una regleta de bornes, un componente o un autómata); las anomalías del cable se muestran tras la validación.
- No disponible: lista de cables específica (`cable.list.report`, véase [Informes](rapports-catalogue.md)).

## Autómatas

- **Asistente de entradas/salidas** (`plc.io.wizard`, parcial).
- **Direccionamiento automático** (`plc.address.auto`, parcial). Los formatos de direccionamiento son configurables. El formato «Posición» escribe las direcciones como estación : rack : tarjeta : canal (campos `{R}`, `{M}` y `{C}`).
- **Importar entradas/salidas** (`plc.io.import`, parcial): columnas Dirección, Señal (mnemónico), Comentario, Tipo (DI, DO, AI, AO) y Autómata (opcional). Los canales son los de las tarjetas ya creadas: una dirección desconocida se rechaza. Los conflictos (tipo distinto, dirección duplicada, valor sustituido, señal ya asignada a otro canal) se escriben en el registro; un solo paso de deshacer.
- **Configurador de autómata** (`plc.configure`, `plc.configure.new`): marca, referencia de la CPU, tarjetas introducidas por su referencia (designación y canales completados desde la base de artículos o las tarjetas ya usadas; si no, canales a introducir: `DI16`, `DO8`, `DI8 DO8`, `AI4`), y luego mnemónico y comentario de cada canal (se puede pegar una columna de Excel). «Aplicar» crea o actualiza el autómata, sus tarjetas, las direcciones, una hoja de configuración (bastidor y tabla de tarjetas) y una hoja por tarjeta (16 canales por hoja) en un solo paso de deshacer. Cada canal con nombre recibe un símbolo de canal al que se conectan sensores y actuadores; los canales sin mnemónico se dibujan como «reserva». El cableado añadido en estas hojas se conserva en cada actualización (`plc.folios.cards`). Los símbolos de canal son símbolos normales del proyecto: verificados, localizables y desplazables (su posición se conserva). Un canal sin mnemónico no se señala como anomalía. Al eliminar el autómata se retiran también sus hojas dibujadas y sus símbolos de canal; una lista de E/S ya generada en hojas (`plc.io.generate`) se actualiza con él.
- La biblioteca contiene 40 modelos de autómata genéricos (`assets/plc`). No se incluye ningún dato de fabricante.
- No disponibles: asignación de una entrada/salida (`plc.io.assign`), añadir módulo (`plc.module.add`), lista de E/S (`plc.io.list.report`), verificación (`plc.io.check`), referencias cruzadas (`plc.io.cross.reference`), vínculo de símbolo (`plc.symbol.link`), vínculo de programa (`plc.program.link`).
