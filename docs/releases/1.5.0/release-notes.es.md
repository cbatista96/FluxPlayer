# FluxPlayer 1.5.0

### Destacados

- **La lista sigue cuando un archivo falla.** El motivo aparece debajo del título y la reproducción continúa con el siguiente.
- **Los ajustes que se guardaban sin efecto ahora se aplican.** Salida de vídeo, escalado, codificación de subtítulos, carpetas, texto grande, lectura en voz y búsqueda de actualizaciones hacen lo que indican.
- **Teclado y contraste.** Tab llega a todos los botones de la ventana principal, y el alto contraste está en Apariencia.
- **Vídeo más estable.** Detener o cambiar un vídeo con subtítulos ya no congela la ventana, y los subtítulos ya no parpadean con el equipo cargado.

### Añadido

- Si un archivo de la lista falla, el motivo aparece en rojo debajo del título y la reproducción sigue con el siguiente. Si no queda ninguno válido, la lista termina.
- El alto contraste está en Ajustes → General → Apariencia, separado de los temas, y funciona sobre el tema claro o el oscuro.
- Tab llega a todos los botones de la ventana principal. Espacio, Intro y las flechas actúan sobre el botón marcado.
- Las ventanas de herramientas se pueden reducir hasta 480 px de alto; lo que no cabe se desplaza.
- Los ajustes que se guardaban sin efecto ahora se aplican: salida y escalado de vídeo, cursor limitado en pantalla completa, codificación de subtítulos, carpetas de listas y grabaciones, carpeta temporal, texto grande, lectura en voz de mensajes y subtítulos, velocidad y volumen de voz, y búsqueda de actualizaciones. Comprobar ahora, en Acerca de, avisa si hay una versión más nueva en GitHub y no la descarga ni la instala.

### Capturas

<img src="../../screenshots/es/mica-dark.png" width="1100" alt="Mica oscuro con el reproductor activo">

<img src="../../screenshots/es/mica-light.png" width="1100" alt="Mica claro">

<img src="../../screenshots/es/music.png" width="1100" alt="Modo música y lista de reproducción">

<img src="../../screenshots/es/equalizer.png" width="800" alt="Ecualizador gráfico">

### Cambiado

- Unas 635 frases que seguían en inglés ahora salen en español.
- La página del proyecto y las notas de 1.4.0 ahora tienen la misma cobertura en inglés y español, con capturas de los cuatro temas.
- La guía para publicar en GitHub y en Microsoft Store está en `docs/GITHUB-RELEASE.md`.

### Corregido

- Cambiar o detener un vídeo con subtítulos recién abierto ya no congela la ventana varios segundos.
- Los subtítulos ya no parpadean cuando el equipo va cargado.
- El reproductor obedece la última orden al pausar mientras abre, quitar filas de la lista o interrumpir una repetición A–B.
- Cerrar una ventana que aún se está abriendo ya no provoca un error.
- El botón Restablecer del ecualizador se ve entero en español, y el minirreproductor se lee con el tema claro.

**Firma del instalador.** Unsigned / Sin firma. Comprueba el archivo con `SHA256SUMS.txt`.
