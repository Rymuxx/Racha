# Racha

Guarda los últimos segundos de una partida con **F8**. Racha detecta el juego, mantiene un búfer de vídeo y audio y escribe un MP4 cuando decides conservar la jugada. Puedes buscar tus clips, marcarlos como favoritos y recortarlos sin recomprimirlos.

Funciona en **Windows 11 de 64 bits**. Tus clips se quedan en la carpeta local que elijas. No necesitas una cuenta.

[Descargar el instalador](https://github.com/Rymuxx/Racha/releases/latest/download/Racha-Setup.msi) · [Descargar la versión portátil](https://github.com/Rymuxx/Racha/releases/latest/download/Racha-Portable.exe) · [Guía de uso](Guia.md)

![Biblioteca de Racha con los clips recientes y los controles de captura](docs/biblioteca.png)

Si ves la publicación preliminar **Componentes de vídeo para compilación**, puedes ignorarla. Solo la necesita el sistema que empaqueta Racha.

## Primera jugada

1. Elige el **instalador** si quieres accesos directos en Inicio y el escritorio. Si prefieres la **versión portátil**, guarda el EXE en una carpeta local y ábrelo.
2. Abre tu juego y comprueba que en **Inicio** aparezca **Capturando**. Puedes minimizar Racha a la bandeja de Windows.
3. Pulsa **F8** después de la jugada. La configuración inicial conserva los últimos **30 segundos** con el sonido del juego. El micrófono y el cursor empiezan desactivados.
4. Abre el vídeo en **Mis clips**, marca el inicio con **I** y el final con **O**. Pulsa **Ctrl + E** para exportar una copia. El original se conserva.

Si falta un juego, ve a **Configuración → Juegos** y selecciona su ventana o su archivo ejecutable.

## Qué puedes ajustar

| En Configuración | Opciones |
| --- | --- |
| Captura | Ventana de juego automática, ventana manual o pantalla completa. Clips de 30 segundos a 20 minutos. Búfer en RAM, disco o caché de Windows. |
| Vídeo y calidad | Perfiles rápidos, resolución, proporción, 24–144 FPS y códec preferido. Codificación con NVIDIA NVENC, AMD AMF, Intel Quick Sync o x264 en CPU. |
| Captura → Mezclador | Sonido del juego o del sistema, micrófono y hasta tres aplicaciones adicionales. Pistas separadas y control de volumen en directo. |
| Almacenamiento | Carpeta local, límite opcional y limpieza con la papelera de Windows. |

La resolución, los FPS y los códecs disponibles dependen del equipo. Para empezar, prueba **H.264 a 60 FPS** y el codificador automático.

## Requisitos y privacidad

Las descargas incluyen el entorno de .NET y los componentes de OBS Studio y FFmpeg. Si falta [Microsoft Visual C++ x64](https://learn.microsoft.com/es-es/cpp/windows/latest-supported-vc-redist), Racha te indicará cómo obtenerlo.

La captura, la biblioteca y el recorte funcionan sin conexión. Racha consulta las versiones públicas de GitHub al iniciar y cada seis horas cuando está libre. Puedes desactivar esa búsqueda pulsando el número de versión. Las actualizaciones requieren tu confirmación. Racha no sube tus vídeos ni tus ajustes.

## Rendimiento

Racha escucha los cambios de ventana de Windows para detectar juegos. Cuando arranca en la bandeja aplaza la creación de la interfaz. El reproductor, el mezclador flotante y las miniaturas se cargan bajo demanda. Solo se puede previsualizar una tarjeta a la vez. Durante una partida, las previsualizaciones al pasar el cursor se desactivan. Las miniaturas que falten se generan de una en una cuando vuelves a la biblioteca y se cancelan al regresar al juego.

El búfer automático elige el disco para duraciones superiores a dos minutos. Así la memoria no tiene que crecer con los veinte minutos de vídeo. Esto aumenta las escrituras y requiere espacio libre. El coste real del codificador depende del equipo, el formato y la resolución.

<details>
<summary>Vídeo y audio en Racha</summary>

![Perfiles y relación de aspecto del vídeo](docs/video.png)

![Mezclador de audio y pistas separadas](docs/audio.png)

</details>

## Desarrollo

[Compilación y versiones](LEEME.md) · [Arquitectura y rendimiento](docs/rendimiento.md) · [Notas sobre los recortes](media/NOTAS-MULTIMEDIA.md)

## Descargas y seguridad

Los ejecutables aún no tienen firma Authenticode. Descarga los archivos únicamente desde [las versiones oficiales](https://github.com/Rymuxx/Racha/releases/latest). Compara su SHA-256 con el publicado para el archivo. Windows puede mostrar un aviso de editor desconocido.

Si usaste la versión preliminar 2.1.0, cierra Racha e instala la versión estable manualmente una vez. La 2.1.1 corrige el reemplazo del ejecutable durante la actualización.

## Licencias

Racha se distribuye bajo la [GNU GPL v3](LICENSE). La tipografía Inter usa la [SIL Open Font License 1.1](ui/Fonts/LICENSE.txt). Los componentes de terceros conservan sus propias licencias.
