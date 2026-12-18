# Módulo de vídeo de Racha

Para compilar se necesita el SDK de .NET 10 para Windows x64. Ejecuta `Compilar.ps1` desde la raíz de las fuentes. La aplicación incluye `MediaTools.cs`, `Preview.cs` y el auxiliar `Racha.Media.exe` como recurso. No es necesario instalar la utilidad de línea de comandos de FFmpeg. El reproductor utiliza IMFMediaEngine de Windows y, para AV1 y HEVC, las extensiones de vídeo instaladas en el sistema. Las pruebas de reproducción, recorte y miniaturas cubrieron H.264, HEVC y AV1 con audio AAC. La duración se lee directamente del índice `mvhd` del MP4. El proceso auxiliar se abre solo para un recorte o una miniatura. Busca las bibliotecas de FFmpeg ya instaladas con OBS en `%ProgramFiles%\obs-studio\bin\64bit`.

El recorte conserva la primera pista de vídeo y las pistas de audio. Los paquetes se copian sin recodificación. Las listas de edición MP4 controlan los límites visibles. El resultado puede contener fotogramas de referencia fuera del intervalo. Un reproductor que ignore estas listas podría mostrarlos. Este recorte no debe usarse para borrar información sensible. El original permanece intacto y cada recorte se guarda como archivo nuevo.

## Dependencias externas

Se probó con OBS Studio 32.2.2 x64 y las bibliotecas FFmpeg 8.1.2 de esa instalación. Los nombres ABI utilizados son `avformat-62.dll`, `avcodec-62.dll`, `avutil-60.dll` y `swscale-9.dll`. Una actualización de OBS que cambie estas versiones mayores requeriría adaptar las declaraciones de interoperabilidad de `Helper/Native.cs`.

Racha.Media no empaqueta esas bibliotecas. [FFmpeg](https://ffmpeg.org/) se distribuye bajo LGPL 2.1 o posterior o, según las opciones de compilación, bajo GPL. Consulta [las condiciones de FFmpeg](https://ffmpeg.org/legal.html), [el código fuente de la versión comprobada](https://github.com/FFmpeg/FFmpeg/tree/n8.1.2) y [el proyecto OBS Studio](https://github.com/obsproject/obs-studio) para las licencias respectivas. El uso local no requiere subir ni enviar los vídeos.
