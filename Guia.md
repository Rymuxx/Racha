# Racha 2

**Abre Racha y luego tu juego.** La captura automática está activada al abrir la aplicación. Cuando reconozca el juego, aparecerá un aviso con la tecla que guarda los últimos segundos o minutos. Puedes minimizar Racha y jugar.

## Cómo guardar una jugada

1. Comprueba en la parte superior la tecla y la duración. Racha conserva ambas al actualizar. En una instalación nueva se usan F8 y 30 segundos. En **Ajustes → Captura** puedes elegir entre 30 segundos y 20 minutos, en pasos de 30 segundos.
2. En modo **Juegos · Automático**, verás **Esperando un juego** hasta que haya una ventana de juego compatible. Racha también busca juegos que ya estén abiertos. El motor de captura se apaga cuando no hay partidas.
3. Pulsa tu tecla de guardado para crear un MP4 sin interrumpir la partida. Si aún no se ha llenado el búfer, se guarda lo disponible. Si el atajo está ocupado, el aviso y la bandeja indican una combinación alternativa.
4. Si minimizas el juego, Racha intenta pausar el búfer y lo reanuda al volver. Al cerrar el juego, tienes 15 segundos para guardar la última jugada. Cambiar a otro juego puede iniciar una nueva captura y vaciar el búfer anterior.

El botón de pausa de la barra superior suspende la detección y vacía el búfer. Minimizar Racha mantiene la detección en la bandeja de Windows. La **X** cierra la aplicación. Para abrirla automáticamente al iniciar sesión, marca **Ajustes → Captura → Iniciar con Windows en la bandeja**. Deja el ejecutable en una ubicación estable si usas esta opción.

## Qué se graba

- En automático se captura la ventana del juego. Inicialmente solo se incluye el audio de ese juego. El micrófono y el cursor empiezan apagados. En **Captura** puedes incluir el sonido de todo el sistema, mezclar el micrófono predeterminado o desactivar el audio.
- Racha identifica juegos localmente por su ejecutable, el tipo de ventana y la carpeta de instalación. Si no reconoce uno, entra en **Añadir juego** y selecciona su ventana o el archivo .exe del juego. La próxima vez lo detectará automáticamente.
- Si Racha detecta una aplicación por error, pausa la detección, añádela y pulsa **Excluir**. También puedes marcar **Detectar solo los juegos que añada a esta lista**.
- Si un juego bloquea la captura de ventana, intenta usar el modo de pantalla completa sin bordes. Sigue disponible la captura manual de ventana o pantalla. La de pantalla incluye el escritorio y las notificaciones del monitor elegido.

## Imagen estirada y calidad

En **Ajustes → Vídeo y calidad** puedes cambiar cómo se graba el juego sin alterar los ajustes de tu monitor.

| Opción | Resultado |
| --- | --- |
| Original del juego | Mantiene la proporción. Con resolución automática, conserva el tamaño de la fuente. |
| 16:9 · Conservar proporciones | Encaja la imagen y añade barras si hace falta. |
| 16:9 · Estirar a pantalla completa | Llena el vídeo panorámico. Por ejemplo, 1920 × 1440 en 4:3 se convierte en 2560 × 1440 al elegir 1440p. |

Si el juego ya incluye barras negras dentro del propio fotograma 16:9, estirar no las elimina. Selecciona la ventana sin barras o la resolución 4:3 del juego. Aumentar la resolución de salida no recupera detalle ausente en la fuente.

| Prioridad | Ajustes iniciales sugeridos |
| --- | --- |
| Jugar a 1440p con poca carga | AV1, 60 FPS, CQ 18, perfil P4 y bitrate automático |
| Más detalle en movimiento | AV1, 60 FPS, CQ 16 y perfil P5 |
| Más fluidez | AV1, 120 FPS, CQ 18 y perfil P4 si el juego mantiene esa cadencia |
| Reproducción en más equipos | H.264, 60 FPS y CQ 18 |

Se puede elegir entre AV1, HEVC y H.264 con NVENC. Hay resoluciones hasta 2160p, cadencias de 24 a 144 FPS y límites de bitrate de 8 a 100 Mb/s o automáticos. Todos los modos comprimen con pérdida y graban en SDR. Un CQ más bajo prioriza los detalles. La opción P5 activa el ajuste de cuantización adaptativa. Los ajustes más exigentes pueden afectar al rendimiento. No todas las combinaciones de resolución y FPS son sostenibles en todos los juegos.

## Memoria y almacenamiento

**Automático** guarda hasta 2 minutos en RAM. Para duraciones mayores usa un búfer circular en la misma unidad que los clips. Los segmentos temporales contienen vídeo y audio comprimidos. Racha descarta los antiguos y Windows elimina los temporales al cerrarse sus archivos. Este modo reduce el uso de RAM a cambio de escrituras continuas durante la partida. Puedes forzar **Memoria RAM** o **Disco local** en Captura.

La estimación de Ajustes usa la pantalla principal como referencia si no hay una fuente fija. Una sesión de 20 minutos a 57 Mb/s de vídeo puede necesitar unos 8 GiB de espacio temporal. En modo disco, el motor comprueba que haya espacio para el búfer y un clip adicional. El bitrate real depende del contenido y del codificador. Un clip largo puede tardar varios segundos en guardarse.

Los MP4 se guardan en la carpeta elegida. En una instalación nueva es **Vídeos → Racha**. **Abrir carpeta** muestra los archivos. **F5** actualiza la biblioteca.

## Recortar

Abre un clip, arrastra los extremos verdes y pulsa **Guardar recorte**. Se crea otro MP4 junto al original sin recomprimir las pistas.

| Tecla | Acción |
| --- | --- |
| Espacio | Reproducir o pausar |
| ← / → | Desplazar 0,1 s |
| Mayús + ← / → | Desplazar 5 s |
| I / O | Marcar el inicio o el final en la posición actual |
| Esc | Volver a la biblioteca |

Racha usa listas de edición MP4. Los reproductores que las ignoren podrían mostrar fotogramas de referencia adyacentes. El recorte no sirve para eliminar información sensible de forma irreversible.

## Requisitos y privacidad

Preparado para este PC con Windows 11 x64, RTX 4070 SUPER, .NET Desktop Runtime 10 y OBS Studio 32.2.2 x64 en la ruta predeterminada. Se utilizan sus bibliotecas locales sin abrir OBS ni cambiar sus perfiles. Las vistas previas de AV1 y HEVC usan las extensiones de vídeo de Windows instaladas en este equipo. Si se actualizan las bibliotecas de OBS, Racha podría necesitar una adaptación.

Racha funciona sin cuenta, comunidad, publicidad ni subida de clips. Los ajustes, los auxiliares, las miniaturas y los registros de errores se guardan en `%LOCALAPPDATA%\Racha`. Para desinstalarla, desactiva el inicio con Windows si lo utilizas, sal de la aplicación y elimina el ejecutable y su carpeta de datos. Conserva los vídeos que quieras guardar.
