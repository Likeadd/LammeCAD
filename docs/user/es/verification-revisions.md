# Verificación y revisiones

## Verificación

- **Verificar el proyecto** (`check.project`, hecho): agrega las comprobaciones del proyecto en un panel.
- **Ajustes de verificación** (`check.settings`, hecho): gravedad y activación de cada regla. Cada cambio forma un paso de deshacer.
- **Detectar designaciones duplicadas** (`check.duplicate.tags`, hecho).
- **Exportar el informe de verificación** (`check.export`, hecho): Excel, CSV, PDF y JSON (`lammecad-check/1`). Un informe obsoleto se recalcula antes de exportar.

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

- **Reparar el proyecto** (`project.repair`) no está disponible.
- Fusión de revisiones, ignorar un hallazgo y comparación gráfica superpuesta no disponibles.
- El historial de deshacer no es persistente: tras reabrir el proyecto, solo la revisión permite volver atrás.
