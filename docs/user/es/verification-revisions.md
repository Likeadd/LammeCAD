# Verificación y revisiones

## Verificación

- **Verificar el proyecto** (`check.project`, hecho): agrega las comprobaciones del proyecto en un panel.
- **Ajustes de verificación** (`check.settings`, hecho): gravedad y activación de cada regla. Cada cambio forma un paso de deshacer.
- **Detectar designaciones duplicadas** (`check.duplicate.tags`, hecho).
- **Exportar el informe de verificación** (`check.export`, hecho): Excel, CSV, PDF y JSON (`lammecad-check/1`). Un informe obsoleto se recalcula antes de exportar.

## Verificación y conformidad

`check.conformity` (`F6`) lanza las comprobaciones antes de fabricar el armario o la instalación, en los esquemas de potencia y de mando, aunque estén a medio dibujar. Los hallazgos se ordenan por gravedad en la pestaña Verificación; un doble clic lleva al defecto.

- **Bobina en cortocircuito** (error): sus dos bornes en el mismo potencial. **Bobina sin retorno**: un borne conectado y el otro libre.
- **Carga sin protección**: un motor o una carga comparte potencial con un borne de fuente, sin interruptor automático, fusible ni contactor entre ambos. También cuenta un reenvío o un hilo con nombre de fuente (L1, +24 V…), salvo si una protección dibujada alimenta ese potencial.
- **Sección de hilo insuficiente**: sección del hilo (tipo de hilo, p. ej. «1,5 mm²») inferior a la sección habitual para el calibre de la protección (atributo `rating` o `calibre`, p. ej. «16A»). Tabla indicativa, a validar.
- **Masa sin PE** (error): borne de tierra de un aparato sin conectar. **Clase de hilo incoherente**: hilo del potencial PE en otra clase, o hilo de clase PE en otro potencial con nombre.
- También incluidos: cortocircuitos entre potenciales con nombre (fases, neutro, PE), bornes libres, contactos sin bobina o en exceso, conflictos de tensión, hilo verde-amarillo fuera de PE.

Es una verificación lógica del esquema: no sustituye ni a un electricista cualificado ni la NF C 15-100 / IEC 60204-1.

## Simulación del mando

`sim.toggle` (`Ctrl+F6`) pasa al modo Simulación para probar el esquema antes de cablear el armario. Un clic en un pulsador lo acciona mientras se mantiene pulsado el botón del ratón; un interruptor, un selector con enclavamiento, una parada de emergencia o un sensor cambian en cada clic.

- Los hilos con tensión aparecen en rojo, las cargas alimentadas (bobinas, pilotos, motores) enmarcadas en verde, los aparatos accionados y las bobinas excitadas en naranja.
- Una bobina excitada conmuta todos los contactos con la misma referencia, en todos los folios: autoalimentación, enclavamientos y contactos de potencia la siguen.
- Temporizadores: bobina temporizada a la conexión o a la desconexión, retardo leído del atributo `delay` (3 s por defecto), contactos temporizados 55-56 / 57-58 o 65-66 / 67-68…
- Un telerruptor o relé biestable cambia de estado con cada impulso y lo conserva. Una bobina temporizada a la conexión y a la desconexión retarda ambas.
- En potencia, las protecciones se suponen armadas: un motor gira cuando su contactor está cerrado. Un motor trifásico necesita sus tres fases. El contacto 95-96 / 97-98 de un relé de sobrecarga se dispara con un clic. Un conmutador de fuentes se supone en posición I; un limitador de sobretensión o un disparador no deja pasar la corriente.
- Un cortocircuito (fase unida al neutro o a otra fase sin carga) se indica y se muestra en violeta discontinuo; también un esquema que no se estabiliza (relés que oscilan).
- `sim.reset` lo devuelve todo al reposo. La simulación no modifica el proyecto ni se guarda; cualquier cambio del esquema la detiene.

## Revisiones

Una revisión es una instantánea con nombre del proyecto.

- **Crear una revisión** (`project.revision.create`, hecho).
- **Lista de revisiones** (`project.revision.list`, hecho).
- **Comparar revisiones** (`project.revision.compare`, hecho): formato `lammecad-diff/1`.
- **Restaurar una revisión** (`project.revision.restore`, hecho): restauración en un solo paso de deshacer.
- **Eliminar una revisión** (`project.revision.delete`, hecho).

## Extensiones

- **Gestionar las extensiones** (`env.plugins.manage`, parcial): extensiones declarativas (`lammecad-plugin/1`, `lammecad-rules/1`). Una extensión se aprueba por huella; una extensión modificada se desactiva.
- **No se carga ningún código de extensión.** Véase [Limitaciones conocidas](limites.md).

## Limitaciones

- **Reparar el proyecto** (`project.repair`, menú Verificación): busca los vínculos que apuntan a un símbolo o hilo que ya no existe (nivel de borne, canal de autómata, extremo o hilo de un conductor de cable), por ejemplo tras modificar el archivo fuera de LammeCAD. Cada corrección se lista en el registro; tras confirmar, los vínculos se eliminan en un solo paso de deshacer. No se cambia nada más (referencias, direcciones, números): las demás anomalías siguen señaladas por la verificación.
- **Registro de eventos** (`help.log.open`, menú Ayuda): todo lo que aparece en el panel Registro, más los errores inesperados, también se escribe en « events.log » (carpeta de ajustes, `%APPDATA%\LammeCAD`), de una sesión a otra; pasados 2 MB el archivo pasa a ser « events.1.log ». Útil para el soporte.
- Fusión de revisiones, ignorar un hallazgo y comparación gráfica superpuesta no disponibles.
- El historial de deshacer no es persistente: tras reabrir el proyecto, solo la revisión permite volver atrás.
