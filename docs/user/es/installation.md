# Instalar VoltCAD

VoltCAD funciona en Windows de 64 bits. No es necesario instalar ningún runtime .NET: está incluido.

## Instalador (recomendado)

1. Ejecute `VoltCAD-<version>-setup.exe`. La instalación se hace **para el usuario actual**, sin derechos de administrador (carpeta `%LOCALAPPDATA%\Programs\VoltCAD`).
2. Elija el idioma (francés o inglés) y confirme.
3. VoltCAD aparece en el menú Inicio; se propone un acceso directo en el escritorio.

Los archivos `.vcad` (proyectos), `.vlib` (bibliotecas) y `.vtb` (cajetines) se asocian a VoltCAD con su icono. Un doble clic en un archivo `.vcad` lo abre; en un archivo `.vlib`, abre esa base de artículos en lugar de la actual (como «Abrir una base de artículos»); en un archivo `.vtb`, importa el cajetín en el nuevo proyecto (como «Importar un cajetín»). Un archivo no válido o inexistente muestra un mensaje con el motivo, sin modificar nada. Cada doble clic abre una nueva ventana de VoltCAD.

## Versión portátil

Descomprima `VoltCAD-<version>-win-x64-portable.zip` donde quiera y ejecute `VoltCAD.exe`. La subcarpeta `cli` contiene la herramienta de línea de comandos voltcad.exe (véase [Línea de comandos](cli.md)).

## Aviso de Windows SmartScreen

Los paquetes actuales **no están firmados**: Windows puede mostrar «Windows protegió su PC». Elija «Más información» y luego «Ejecutar de todas formas» si obtuvo el paquete de una fuente de confianza.

## Desinstalación

Configuración de Windows, Aplicaciones, VoltCAD, Desinstalar. Las asociaciones de archivos se eliminan; sus proyectos y su configuración (`%LOCALAPPDATA%\VoltCAD`) nunca se borran.
