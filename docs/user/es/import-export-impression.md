# Importación, exportación e impresión

## Importación

- **Importar datos** (`file.import.data`, hecho): equipos, bornes, cables y artículos, desde CSV o Excel. Los archivos se tratan como no fiables.
- La importación se hace en dos tiempos: vista previa exacta de los mensajes y de las acciones, y después aplicación.
- Política «todo o nada»: la importación se aplica por completo o no se aplica.
- La aplicación forma un único paso de deshacer.
- **Importar un dibujo DXF** (`file.import.dxf`, parcial): solo DXF ASCII (todas las versiones). El dibujo se convierte en geometría inerte (líneas, polilíneas, círculos, arcos, elipses, textos, bloques desarrollados) en capas de LammeCAD, en una hoja nueva o existente, ajustado a la hoja o a la escala elegida; nunca un hilo, un símbolo ni un componente. La vista previa da los contadores, las unidades detectadas y los elementos ignorados por tipo (SPLINE, HATCH, SOLID, cotas, espacio papel). Un archivo fuera de los límites de seguridad (tamaño, número de entidades, anidamiento de bloques) se rechaza por completo. Un único paso de deshacer.
- **Importar un proyecto de SEE Electrical Expert** (`file.import.assistant`, parcial): elija su archivo `.seexpprj`. Se crea un proyecto nuevo con las hojas, referencias, números de hilo, reenvíos, bornes, cables, canales de autómata, referencias de material (todas las de un equipo) y revisiones. Los campos del cajetín (designación, cliente, obra, dirección del sitio, empresa) rellenan la información del proyecto; los enlaces de red y de fibra óptica reciben su clase de hilo. También se importan: los firmantes y fechas de cada hoja (el emisor de SEE pasa a ser el aprobador, a verificar), las tensiones con nombre de los potenciales, los topes de las regletas cuando se conoce su código de artículo, los cables apantallados o trenzados y los textos traducidos a otros idiomas (glosario de traducción). Los esquemas se vuelven a dibujar con los símbolos de LammeCAD; un equipo sin equivalente recibe un dibujo simplificado con conexiones exactas. El informe enumera todas las diferencias: léalo antes de crear el proyecto. Las imágenes colocadas en las hojas (una foto o un plano del armario, por ejemplo) se importan sin deformación; compruebe su posición. Una hoja de implantación sin aparatos implantados se importa con sus textos, trazos e imágenes; los aparatos implantados en SEE se importan como símbolos de la hoja, y el armario y los raíles deben rehacerse en LammeCAD. Una imagen en una hoja se mueve, se elimina y se imprime como los demás elementos; no se copia ni se gira. No se importan: dibujos de los símbolos y cajetines de SEE, listas generadas (vuelva a generarlas). Cierre el proyecto en SEE antes de importar. Un electricista debe validar las correspondencias.
- **Importar un formato de dibujo binario propietario** (`file.import.binary-drawing`, pendiente): no soportado, formato con licencia sin documentación pública. Solución alternativa: convertir el archivo a DXF ASCII con una herramienta de terceros cuya licencia posea y utilizar después «Importar un dibujo DXF».
- No disponibles: importación de PDF o imagen; DXF binario; eliminación por importación; borrado de un campo por importación.

## Exportación

- **Exportar los datos** (`file.export.data`, hecho): listas en Excel o CSV. Las celdas están protegidas contra la inyección de fórmulas.
- **Exportar a PDF** (`file.export.pdf`, hecho): formato vectorial, dimensiones de página exactas.
- **Exportar el plano de implantación** (DXF, `layout.export.dxf`, hecho): DXF R12.
- Opciones de PDF: marcadores, enlaces de referencias y **PDF/A-2b** (SkiaSharp). **PDF/A-3b no se ofrece**: SkiaSharp solo produce PDF/A-2b y la identificación del archivo no se reescribe. Un control interno mínimo está cubierto por las pruebas (metadatos XMP, fuentes incrustadas, sin cifrado, enlaces `/F 4`); **no sustituye** una validación con veraPDF.
- No disponibles: DXF binario o versión R2000 y posteriores, SVG y PNG por lotes.

## Impresión

- **Configuración de impresión** (`file.page.setup`, hecho): formato, orientación, escalado y centrado. Cada ajuste forma un paso de deshacer.
- **Vista previa de impresión** (`file.print.preview`, hecho).
- **Imprimir** (`file.print`, parcial): la impresión vectorial no se ha verificado en una impresora real. Las páginas de tamaños distintos no están verificadas en impresión física.
- **Ajustes del cajetín** (`titleblock.settings`, hecho): 2 plantillas integradas.
- Logotipo y revisiones: véase «Logotipo y revisiones del cajetín» más abajo. Editor gráfico de cajetín e imágenes múltiples: véase «Editor de cajetín e imágenes del proyecto» más abajo. No disponible: impresión XPS.

## Logotipo y revisiones del cajetín

- **Logotipo**: `titleblock.logo.set` (menú Inserción) guarda una imagen PNG o JPEG (2 MiB y 8192 px como máximo) **en el proyecto**; `titleblock.logo.remove` la quita. El logotipo se muestra en el cajetín integrado `full` (elegido con `titleblock.settings` o `titleblock.insert`) y en todo cajetín importado que contenga una celda de imagen (campo «image.logo»). Aparece en pantalla, en el PDF y en la impresión; el DXF recibe un marco vacío y el texto «logo».
- **Nueva revisión**: `titleblock.revision.new` añade una línea (índice A, B, C…, fecha `aaaa-mm-dd`, autor, descripción). Opción «Trasladar el índice a las hojas modificadas»: solo las hojas cuyo contenido ha cambiado desde la revisión anterior toman el nuevo índice (todas la primera vez). El cajetín `full` muestra el índice de la hoja y las 3 últimas revisiones; los campos `revision.N.index|date|author|description` (N = 1 a 6) están disponibles para un cajetín importado.
- Todo es reversible en un paso (Ctrl+Z).

## Editor de cajetín e imágenes del proyecto

- **Abrir**: `titleblock.design` (menú Inserción, «Editor de cajetín…»). Se elige un cajetín del proyecto (modificado in situ, su identificador no cambia), un cajetín integrado (**copiado** con un nuevo identificador, por ejemplo `extended-perso`: el integrado nunca se modifica) o un cajetín en blanco.
- **Dibujar**: herramientas Selección, Etiqueta, Campo, Imagen, Línea y Marco. Todo se ajusta a la cuadrícula de 1 mm y permanece dentro del marco del cajetín. Seleccionar: clic; mover: arrastrar; redimensionar: tiradores en los extremos de una línea y en las esquinas de una imagen; flechas: 1 mm (Shift: 5 mm); Delete: eliminar; Esc: abandonar un arrastre; rueda: zoom; botón central (o Espacio + arrastrar): panorámica. Un arrastre cuenta como un único paso de deshacer.
- **Propiedades** de una celda: etiqueta, campo (lista de campos con el **valor real** del proyecto: proyecto, hoja, entradas del cajetín, revisiones, variables, imágenes), altura del texto, negrita, alineación, longitud máxima, posición o marco de la imagen. El cajetín tiene además su anchura, su altura, sus distancias a los bordes de la hoja, su identificador (minúsculas, cifras y «-»; fijado una vez guardado) y su nombre. Los valores no válidos se enumeran bajo las propiedades y bloquean el guardado.
- **Deshacer / Rehacer** (botones, Ctrl+Z / Ctrl+Y en la vista previa): historial propio del editor, independiente del del proyecto mientras no se guarde nada.
- **Guardar**: el cajetín se convierte en una definición incrustada en el proyecto (un paso de deshacer del proyecto); después se asigna con `titleblock.insert` o `titleblock.settings`. **Exportar (.vtb)** produce el archivo de intercambio, tras la misma validación que la importación. Cerrar con modificaciones sin guardar pide confirmación.
- **Imágenes múltiples**: `titleblock.images` («Imágenes del proyecto…») gestiona hasta 8 imágenes (logotipo del cliente, logotipo de la empresa, certificación…): añadir, renombrar, reemplazar, eliminar (rechazado mientras una celda o el logotipo del proyecto la utilice; se enumeran los cajetines afectados). Una celda de imagen designa su imagen mediante el campo «image.<nombre>»; el nombre tiene de 1 a 32 letras, cifras o «_» y es único; «image.logo» sigue siendo el logotipo del proyecto (`titleblock.logo.set`). Renombrar una imagen actualiza las celdas de los cajetines del proyecto; reemplazar conserva el nombre, por lo que las celdas la siguen. Una celda cuya imagen no existe permanece vacía (marco punteado en el editor). Comandos: `titleblock.image.add`, `titleblock.image.rename`, `titleblock.image.replace`, `titleblock.image.remove`.
- Limitaciones: un solo elemento seleccionado a la vez, sin copiar/pegar celdas, sin rotación de texto; una celda de texto se redimensiona mediante la altura de su texto. La ventana no se ha verificado en pantalla en una sesión interactiva.

## Firmantes, documentos adjuntos y traducción

- **Firmantes** (`folio.signatures`, `titleblock.signatures`): dibujado, verificado y aprobado por, con sus fechas. Los valores del proyecto se aplican a todas las hojas; una hoja puede sustituirlos. Campos del cajetín: titleblock.drawnBy, titleblock.drawnDate, titleblock.checkedBy, titleblock.checkedDate, titleblock.approvedBy, titleblock.approvedDate.
- **Documentos adjuntos** (`file.attachment.add`, `file.attachment.export`, `file.attachment.remove`): manuales, actas de ensayo o planos de proveedor guardados en el archivo de proyecto (12 MB por archivo, 96 MB y 32 archivos en total). LammeCAD no los abre; los conserva y los vuelve a guardar. No se añaden al PDF del dossier.
- **Traducción** (`file.translation.export`, `file.translation.import`, `file.translation.language`): exporte los textos del proyecto (textos libres, títulos de hoja, descripción) a una tabla CSV, rellene las columnas fr, en, de, es, guárdela como «CSV UTF-8» y vuelva a importarla. Se señalan los textos ausentes del proyecto. Una tabla mal formada se rechaza entera. El idioma de salida traduce la impresión, el PDF y el DXF; la edición conserva siempre el texto original.
