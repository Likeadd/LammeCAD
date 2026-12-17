# Designación y referencias cruzadas

## Designación automática

- **Designación automática** (`tag.auto`, hecho): numeración secuencial, por hoja, hoja-columna, IEC 81346, ANSI y JIC.
- Ajustes de designación (`tag.settings`): plantillas de designación, con indicación de los campos no definidos. Una plantilla no válida se rechaza.
- **Nuevo proyecto** (esquema secuencial): la plantilla «-{L}{N}» se escribe en el proyecto (convención de designación de producto IEC 81346: -Q1, -KM1, -X1). Un proyecto existente sin plantilla guardada conserva «{L}{N}» (Q1, K1); la plantilla sigue siendo modificable en `tag.settings` y solo vale para el esquema secuencial (otro esquema elegido después recupera su propia plantilla).
- Designación de una selección (`tag.auto.selection`), borrado (`tag.clear`), bloqueo y desbloqueo (`tag.lock`, `tag.unlock`).
- **Renumerar las designaciones de la hoja** (`tag.renumber.sheet`): recalcula las designaciones de la hoja activa; una designación bloqueada no cambia.
- El cambio de nombre de una designación se propaga a las referencias cruzadas.
- **Asignar una designación** (`component.tag.assign`): asocia los símbolos seleccionados al equipo de una designación existente o nueva (lista editable); los componentes que quedan sin símbolo se eliminan en el mismo paso de deshacer.
- **Propiedades del componente** (`component.edit.properties`, Alt+Enter): designación (producto «−»), código de función, artículo, función «=» y ubicación «+» (IEC 81346). Con selección múltiple, los valores distintos se muestran como «(varios)» y solo se escriben los campos modificados.
- **Modificar los atributos** (`component.attribute.edit`): cuadrícula clave/valor del componente y del símbolo; clave no vacía (64 caracteres como máximo, única), valor de 4 096 caracteres como máximo, valor vacío = atributo eliminado. Función, ubicación, bloqueo y artículo siguen reservados a sus propios comandos.
- La tabla de designación ANSI está **À VALIDER** (por validar) por un electricista.

## Aspectos IEC 81346

- **Orden de los aspectos** (`tag.aspects.settings`): función y luego ubicación (=F+L-) o al revés. Los prefijos son los de la norma («=», «+», «-»). Vuelva a designar para aplicarlo.
- **Elegir una función o una ubicación** (`tag.aspect.pick`): propone en árbol los valores ya usados (niveles separados por «.») o uno nuevo, para todos los aparatos seleccionados en un paso.
- **Vista por aspecto** (`tag.aspect.view`): aparatos ordenados por función o ubicación, nivel por nivel, en el registro.

## Referencias cruzadas

- Referencias bobina/contactos y referencias de potencial, recalculadas en cada cambio.

## Limitaciones

- **Renumerar por hoja** (`tag.renumber.sheet`) aún no está disponible. La designación manual de un hilo (`wire.number.manual`) se describe en [Cableado y potenciales](cablage-potentiels.md).
- Las referencias cruzadas se recalculan por completo en cada cambio (sin actualización incremental).

- **Reiniciar la numeración de referencias** (`component.number.reset`, menú Componentes) renumera desde el principio de cada familia todas las referencias no bloqueadas del proyecto; antes se indica cuántas cambiarán, un paso de deshacer.
