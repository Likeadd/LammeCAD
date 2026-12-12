# Limitaciones conocidas

## Normas y cálculos

- **Ningún cálculo cumple una norma.** Las tablas se introdujeron de memoria y están marcadas «À VALIDER par un électricien ou un bureau d'études» (por validar por un electricista o una oficina técnica). Los casos de prueba son cálculos manuales no verificados frente a una publicación.
- Factor de simultaneidad cmax 1,10 por defecto (a validar).
- Los datos de red (potencia de cortocircuito) no se guardan en el proyecto.
- Los símbolos y la tabla de designación ANSI no han sido revisados por un electricista.
- La comprobación de implantación es geométrica, sobre umbrales introducidos, sin valor normativo.

## Funciones no disponibles

- Embarrado, vista esquema de los bornes, distancias de aislamiento.
- Trabajo simultáneo de varias personas en el mismo proyecto, armario en 3D, conexión ERP o PDM.
- Grabación de comandos (`macro.record`).
- Enlace con un programa de autómata.
- Creación gráfica de un informe.
- Elección de las unidades y de la norma de dibujo.
- Mosaico y cascada de ventanas.
- Reparación de proyecto; comprobación de actualizaciones, búsqueda en la ayuda, tutorial.
- Importación de PDF y formatos de dibujo binarios propietarios.

## Parcial y no verificado en pantalla

- Las ventanas WPF (cuadros, asistente de E/S, informes, implantación) se han probado por lógica, pero no se han verificado en pantalla.
- Temas: no se han verificado el renderizado del marco WPF ni el lector de pantalla (Narrador).
- La impresión no se ha verificado en una impresora real.
- El renderizado es por software; el renderizado por GPU no está disponible.

## Idiomas

- Interfaz en francés e inglés. Los mensajes de cálculo, de excepciones y de exportaciones siguen en francés.
- La traducción al inglés no ha sido revisada por un hablante nativo.
- La documentación existe en francés, inglés, alemán y español (`docs/user/en`, `docs/user/de`, `docs/user/es`).
- La interfaz en alemán y en español no está disponible.
- El cambio de idioma surte efecto al reiniciar.
- Los cuadros de mensaje y los menús de los paneles siguen el idioma elegido. Los cuadros de diálogo de Windows (abrir, guardar, imprimir, elegir carpeta) permanecen en el idioma de Windows.

## Extensiones

- Las extensiones declarativas no cargan ningún código. Las extensiones de código no están previstas antes de una versión estable (véase la decisión ADR-0014).
