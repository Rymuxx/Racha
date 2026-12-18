# Compilar y publicar Racha

El [README](README.md) explica cómo usar la aplicación. Esta página describe el proceso de desarrollo y empaquetado para Windows x64.

## Preparar el equipo

Usa Git, PowerShell 7.2 o posterior de 64 bits, el [SDK .NET 10.0.405 para Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0) y los componentes de .NET Framework y Windows Installer de Windows. El SDK fijado proporciona Microsoft.NETCore.App y Microsoft.WindowsDesktop.App 10.0.16. El script de publicación comprueba la arquitectura y las versiones.

Desde la raíz del clon ejecuta en PowerShell

```powershell
$obs = Join-Path $PWD 'OBS-Racha-32.2.2.zip'
Invoke-WebRequest 'https://github.com/Rymuxx/Racha/releases/download/componentes-32.2.2/OBS-Racha-32.2.2.zip' -OutFile $obs
./Publicar.ps1 -Version 2.1.1 -Dotnet (Get-Command dotnet.exe).Source -ObsZip $obs
```

El script valida el SHA-256 de los componentes antes de extraerlos. Compila el contenido confirmado de `HEAD` mediante `git archive`. Puedes usar `-Salida` para indicar una carpeta vacía distinta de `dist/release`. La compilación local no publica nada.

## Desarrollo

- `ui` contiene WPF, la detección de ventanas, el atajo de la sesión, la biblioteca y el cliente de actualizaciones.
- `engine` contiene el proceso de captura con libobs y los búferes. Recibe los ajustes de la sesión por la entrada estándar.
- `media` contiene la reproducción con Media Foundation y el auxiliar de FFmpeg. Consulta las [notas de vídeo](media/NOTAS-MULTIMEDIA.md).
- `instalador` crea el lanzador y el MSI para el usuario actual. El lanzador comprueba el SHA-256 del paquete integrado antes de extraerlo en su primer inicio.
- `PrepararObs.ps1` permite comprobar y copiar el subconjunto de una instalación de OBS Studio 32.2.2. El paquete de componentes incluye las fuentes, los avisos y los índices de comprobación en `Terceros-OBS`.

Para una compilación de desarrollo con los cambios locales, usa `./Compilar.ps1`. Requiere el entorno de escritorio de .NET y OBS Studio 32.2.2 x64 instalados. `-QA` incluye pruebas de interfaz en `dist/pruebas` que no se distribuyen en las versiones normales. No uses carpetas personales como directorio de pruebas.

## Versiones

Una etiqueta del tipo `v2.1.0` en el repositorio principal inicia [el flujo de publicación](.github/workflows/release.yml). Usa el SDK fijado por SHA-512 y los componentes fijados por SHA-256. Para que las notas aparezcan en la aplicación, incluye un archivo de texto en Markdown con el nombre de la etiqueta, por ejemplo [docs/v2.1.0.md](docs/v2.1.0.md). En su ausencia GitHub genera las notas.

Cada versión incluye el EXE portátil, el MSI, el ZIP de código y `SHA256SUMS.txt`. Racha solo ofrece versiones estables posteriores. Comprueba el origen de la descarga, el tamaño, el SHA-256 de GitHub y la versión del ejecutable. El MSI instala el mismo lanzador que distribuye el portable. La actualización desde Racha reemplaza ese lanzador, por lo que la versión de Windows Installer puede seguir indicando la versión instalada originalmente.

Los ejecutables de esta versión no tienen firma Authenticode. Usa exclusivamente el repositorio oficial y comprueba la suma del archivo descargado.

```powershell
Get-FileHash ./Racha-Portable.exe -Algorithm SHA256
```
