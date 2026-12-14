# Instalar LammeCAD

LammeCAD funciona en Windows de 64 bits. No es necesario instalar ningún runtime .NET: está incluido.

## Instalador (recomendado)

1. Ejecute `LammeCAD-<version>-setup.exe`. La instalación se hace **para el usuario actual**, sin derechos de administrador (carpeta `%LOCALAPPDATA%\Programs\LammeCAD`).
2. Elija el idioma (francés o inglés) y confirme.
3. LammeCAD aparece en el menú Inicio; se propone un acceso directo en el escritorio.

Los archivos `.vcad` (proyectos), `.vlib` (bibliotecas) y `.vtb` (cajetines) se asocian a LammeCAD con su icono. Un doble clic en un archivo `.vcad` lo abre; en un archivo `.vlib`, abre esa base de artículos en lugar de la actual (como «Abrir una base de artículos»); en un archivo `.vtb`, importa el cajetín en el nuevo proyecto (como «Importar un cajetín»). Un archivo no válido o inexistente muestra un mensaje con el motivo, sin modificar nada. Cada doble clic abre una nueva ventana de LammeCAD.

## Versión portátil

Descomprima `LammeCAD-<version>-win-x64-portable.zip` donde quiera y ejecute `LammeCAD.exe`. La subcarpeta `cli` contiene la herramienta de línea de comandos lammecad.exe (véase [Línea de comandos](cli.md)).

## Actualización

Ayuda › **Buscar actualizaciones…** (`help.update.check`, también en Configuración › General) consulta las versiones publicadas en GitHub (github.com/Likeadd/LammeCAD/releases). Si existe una versión más reciente, LammeCAD muestra sus notas y propone instalarla:

**Al iniciar**, LammeCAD busca por sí mismo una nueva versión (como máximo una vez al día, sin ningún mensaje si está al día o sin conexión). Si se publica una versión más reciente, propone: **Descargar e instalar ahora** (la aplicación se cierra, se actualiza y se reinicia; antes se propone guardar el proyecto no guardado), **Más tarde** (se vuelve a proponer en el próximo inicio) u **Omitir esta versión** (ya no se propone al iniciar; el comando del menú Ayuda la sigue proponiendo). El progreso de la descarga se muestra en el registro. Para dejar de buscar al iniciar: Ayuda › Buscar actualizaciones al iniciar (`help.update.auto`) o Configuración › General.

1. se descarga el archivo adecuado: el instalador para una copia instalada, el zip portátil para una copia portátil;
2. su tamaño y su huella SHA-256 se comparan con los publicados por GitHub; ante cualquier diferencia, la actualización se cancela;
3. LammeCAD propone guardar el proyecto, se cierra, aplica la actualización y se reinicia.

No hace falta desinstalar: el instalador sustituye la instalación existente en la misma carpeta, y la versión portátil copia los archivos nuevos sobre la carpeta anterior (los archivos que haya añadido se conservan). La versión portátil debe estar en una carpeta con permiso de escritura. En caso de error se muestra un mensaje y el registro « update.log » se escribe en la carpeta temporal `LammeCAD-update`.

La búsqueda requiere que las versiones estén publicadas en un repositorio público de GitHub: un repositorio privado responde «ninguna versión encontrada».

## Aviso de Windows SmartScreen

Los paquetes actuales **no están firmados**: Windows puede mostrar «Windows protegió su PC». Elija «Más información» y luego «Ejecutar de todas formas» si obtuvo el paquete de una fuente de confianza.

## Desinstalación

Configuración de Windows, Aplicaciones, LammeCAD, Desinstalar. Las asociaciones de archivos se eliminan; sus proyectos y su configuración (`%LOCALAPPDATA%\LammeCAD`) nunca se borran.
