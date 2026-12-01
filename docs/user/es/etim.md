# Modelo ETIM (clases)

LammeCAD **no incluye ningún dato ETIM**: las clases y sus descripciones las distribuye ETIM International previo registro. Para mostrar la descripción de la clase ETIM de los artículos y filtrar por clase, importe el archivo que usted mismo haya descargado.

## Importar el modelo

Catálogo de artículos → **Importar un modelo ETIM…** (`catalog.import.etim`) y elija la exportación **CSV** del modelo.

- Formato admitido: CSV (separador `;`, tabulación o `,` detectado en la cabecera, UTF-8, comillas admitidas). El formato XML del modelo no se lee.
- Columnas: se lee la cabecera; la columna del **código de clase** (`EC` + 6 cifras) y la de la **descripción** se reconocen por su nombre. Sin cabecera, una primera línea que empiece por un código de clase se lee como «código ; descripción». Si no se reconocen las columnas, la importación se rechaza y el mensaje muestra la cabecera leída.
- El archivo se trata como no fiable: tamaño y longitud de línea limitados, sin entidades externas. Una línea no válida (código mal formado, descripción vacía, duplicado con otra descripción) se **omite y se indica** en el registro con su número; las demás líneas se importan.
- Una nueva importación **sustituye** al modelo anterior (se pide confirmación). El modelo se guarda en la base de artículos (`.vlib`); nunca se escribe en los proyectos `.vcad`.

## Uso

- La columna **Clase ETIM** del catálogo muestra «código — descripción»; si el modelo no conoce la clase, solo el código.
- El filtro **Clase ETIM** lista las clases presentes en los artículos.
- Sin modelo importado, un mensaje lo indica en la parte superior del catálogo: las clases leídas de los catálogos BMEcat (véase [Informes y catálogo de artículos](rapports-catalogue.md)) siguen mostrándose, sin descripción.

El modelo no determina la familia de los artículos: esta procede de la tabla `etim-classes-familles.json` (pendiente de validar).
