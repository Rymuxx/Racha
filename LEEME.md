# Racha para Windows x64

## Compilar

Usa el SDK de .NET 10 para Windows x64. Abre PowerShell en esta carpeta y ejecuta el siguiente comando.

```powershell
.\Compilar.ps1
```

El resultado aparece en `dist\Racha\Racha.exe`. El script compila tres ejecutables de archivo único que usan el runtime instalado. Incrusta los dos auxiliares en el ejecutable principal. Si el SDK está en otra ubicación, pasa la ruta completa de dotnet.exe con `-Dotnet`.

## Partes del programa

- `ui` contiene la aplicación WPF, la barra de recorte, la integración con la bandeja de Windows, la configuración y el atajo global. El modo automático escucha cambios de ventana de Windows con SetWinEventHook fuera del proceso de juego. GameDetector clasifica los ejecutables y las ventanas con reglas locales. En la bandeja no se abre la biblioteca hasta que el usuario la solicita. El motor arranca al detectar un juego o al iniciar una captura manual. Recibe la configuración por entrada estándar. El atajo se registra mientras está activo.
- `engine` usa las bibliotecas locales de OBS Studio 32.2.2 x64 mediante interoperabilidad nativa. Selecciona la GPU NVIDIA, utiliza Direct3D 11 y pasa las texturas a NVENC. Para pantalla intenta usar DXGI si no se necesita el cursor. La alternativa y el modo ventana usan Windows Graphics Capture. El codificador permite AV1, HEVC o H.264 con CQVBR, una pasada y un fotograma clave por segundo. El escalado y el ajuste a 16:9 se hacen en la GPU. WASAPI aporta el sonido opcional.
- En modo disco, `DiskReplay.cs` toma los paquetes codificados mediante un callback de salida. Los escribe en un hilo independiente con una cola limitada a 32 MiB y segmentos temporales con DeleteOnClose. Mantiene una repetición de tres segundos en libobs y referencias temporales de los segmentos durante el multiplexado. Los controles de inicio y fin solo cambian metadatos de los nuevos MP4.
- En modo RAM el búfer de OBS conserva los paquetes codificados. Para compensar la rotación por fotogramas clave se reserva un segundo adicional. Al guardar, `ReplayTiming.cs` desplaza el inicio de la reproducción del nuevo archivo mediante su índice MP4. Si el índice tiene un formato imprevisto, conserva el margen adicional. No se modifican los MP4 anteriores.
- `media` contiene la vista previa con Media Foundation y el auxiliar de recorte. Consulta `media\NOTAS-MULTIMEDIA.md` para conocer las versiones de las bibliotecas y los límites de las listas de edición.

El ejecutable principal comprueba los auxiliares al inicio y los extrae en `%LOCALAPPDATA%\Racha\componentes`. El motor obtiene dos ejecutables auxiliares de la instalación local de OBS, `obs-nvenc-test.exe` y `obs-ffmpeg-mux.exe`. No se distribuyen DLL ni ejecutables de OBS o FFmpeg en este paquete.

## Comprobar la interfaz

El script con `-QA` genera una variante de pruebas en `dist\pruebas`. Se puede ejecutar con `--prueba-ui` seguido de una ruta de directorio temporal nueva. La prueba comprueba las 40 duraciones, la persistencia de ajustes y la interfaz sin activar la captura por defecto. Se pueden colocar copias de MP4 de prueba en una subcarpeta `Racha` de esa ruta para verificar también miniaturas, reproducción y recorte. La versión normal no acepta ese modo.

## Referencias

La integración utiliza la [API de salidas de OBS](https://docs.obsproject.com/reference-outputs), el [código de OBS Studio 32.2.2](https://github.com/obsproject/obs-studio/tree/32.2.2) y la [guía de ajustes de grabación](https://obsproject.com/kb/advanced-recording-settings-guide). Las bibliotecas de terceros conservan sus licencias originales.
