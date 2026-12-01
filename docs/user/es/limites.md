# Limitaciones conocidas

## Normas y cálculos

- **Ningún cálculo cumple una norma.** Las tablas se introdujeron de memoria y están marcadas «À VALIDER par un électricien ou un bureau d'études» (por validar por un electricista o una oficina técnica). Los casos de prueba son cálculos manuales no verificados frente a una publicación.
- Factor de simultaneidad cmax 1,10 por defecto (a validar).
- Los datos de red (potencia de cortocircuito) no se guardan en el proyecto.
- Los símbolos y la tabla de designación ANSI no han sido revisados por un electricista.
- La comprobación de implantación es geométrica, sobre umbrales introducidos, sin valor normativo.

## Funciones no disponibles

- Cierre de proyecto, guardado automático, copia y restauración de seguridad, propiedades del proyecto.
- Cortar, copiar, pegar, duplicar, buscar y reemplazar, cambiar nombre, invertir la selección.
- Conmutación de la cuadrícula y del ajuste, panel de capas, mosaico y cascada de ventanas, paleta de comandos.
- Embarrado, corte de hilo, seguimiento de hilo, colores de hilo, longitud de los hilos.
- Editor de símbolos, sustitución de símbolo, bloques.
- Macros: no hay macros en varias hojas (potencia y mando deben estar en la misma hoja), no hay macro almacenada en el proyecto, no se actualizan las ocurrencias ya colocadas, no hay grabación de comandos (`macro.record`); los autómatas y los canales de E/S no se incluyen (véase [Macros](macros.md)).
- Conectores, puentes, puentes de conexión, vista esquema de los bornes.
- Creación de informe personalizado, sinóptico multicuadro.
- Zonas, disposición automática, distancias de aislamiento.
- Unidades, norma de dibujo, rutas y ajustes generales (parámetros).
- Actualización, ayuda de búsqueda, tutorial, novedades.
- Reparación de proyecto.
- Importación de DXF, PDF o imagen; formatos propietarios.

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

## Extensiones

- Las extensiones declarativas no cargan ningún código. Las extensiones de código no están previstas antes de una versión estable (véase la decisión ADR-0014).
