# Cuadros, circuitos y cálculos

**Advertencia permanente**: «Cálculos de ayuda al diseño, a validar por una persona competente». Ningún cálculo cumple una norma. Las tablas se introducen sin verificación frente a una publicación y están **À VALIDER** (por validar). Toda pantalla y toda exportación que muestre un resultado lleva este aviso.

## Cuadros y circuitos

- **Ventana de cuadros y circuitos** (`power.boards`, parcial): cuadrícula, balance por cuadro, anomalías, cálculo por circuito.
- **Nuevo cuadro** (`power.board.new`), **Modificar el cuadro** (`power.board.edit`), **Eliminar el cuadro** (`power.board.delete`, elimina también sus circuitos y sus páginas de esquema unifilar): hecho.
- **Nuevo circuito** (`power.circuit.new`), **Modificar** (`power.circuit.edit`), **Eliminar** (`power.circuit.delete`): hecho.
- Cada creación, modificación o eliminación forma un paso de deshacer.

## Equilibrado de fases

- **Equilibrar las fases** (`power.balance`, hecho): vista previa y aplicación en un solo paso de deshacer.

## Cálculos

- **Datos de red** (`power.network.settings`, parcial): datos de red, incluida la potencia de cortocircuito. Estos datos **no se guardan en el proyecto** (solo en la sesión). Sin entrada, Icc, elección del dispositivo, solicitación térmica y régimen TN/IT/TT son «no evaluables».
- **Calcular los circuitos** (`power.calc`, parcial): sección, caída de tensión, Icc, solicitación térmica, protección contra defectos, elección del interruptor automático, selectividad. Cada resultado indica su valor, su veredicto, sus razones y sus hipótesis, incluidos los valores por defecto (factor cmax 1,10, a validar).
- La solicitación térmica utiliza 0,1 s a tanto alzado para un interruptor automático; no es evaluable para un fusible.

## Esquema unifilar

- **Generar el unifilar del cuadro** (`sld.generate`, hecho): generación idempotente; las hojas introducidas por el usuario nunca se modifican.
- **Sinóptico multicuadro** (`sld.synoptic.generate`): no disponible.

## Exportación

- **Exportar el balance y la memoria de cálculo** (`power.export`, hecho): Excel y PDF, con el aviso.
