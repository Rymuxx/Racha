# Guía de Racha

**Abre Racha, juega y pulsa F8 después de la jugada.** En una configuración nueva, Racha guarda los últimos 30 segundos en un MP4 con el sonido del juego. Busca el resultado en **Mis clips** o en **Vídeos → Racha**.

[Captura](#elegir-qué-se-captura) · [Audio](#ajustar-el-audio) · [Calidad](#elegir-calidad-y-consumo) · [Almacenamiento](#búfer-y-espacio-en-disco) · [Recorte y atajos](#buscar-y-recortar) · [Ayuda](#solución-de-problemas) · [Privacidad](#privacidad-actualizaciones-y-desinstalación)

## Instalar y empezar

En [la última versión de Racha](https://github.com/Rymuxx/Racha/releases/latest) encontrarás dos opciones para Windows 11 de 64 bits. Basta con una.

| Descarga | Cómo usarla |
| --- | --- |
| `Racha-Setup.msi` | Instala Racha para tu cuenta de Windows y crea accesos directos en Inicio y el escritorio. |
| `Racha-Portable.exe` | Guarda el ejecutable en una carpeta local donde puedas escribir y ábrelo desde allí. En el primer inicio prepara los componentes en tu perfil de Windows. |

Ambas opciones incluyen .NET y las bibliotecas de OBS Studio y FFmpeg. No necesitas abrir ni configurar OBS. Si al iniciar falta **Microsoft Visual C++**, instala el [redistribuible x64 de Microsoft](https://learn.microsoft.com/es-es/cpp/windows/latest-supported-vc-redist) y vuelve a abrir Racha.

1. Abre **Inicio**. En modo automático verás **Esperando un juego** mientras no haya una ventana compatible.
2. Abre el juego y espera a que el estado cambie a **Capturando**. Revisa la duración y el atajo indicados. Puedes minimizar Racha a la bandeja. La **X** cierra el programa.
3. Pulsa el atajo o **Guardar clip**. Si aún no ha transcurrido toda la duración elegida, se guarda el tiempo disponible. La captura continúa para la siguiente jugada.
4. Pulsa **Abrir carpeta** para ver el MP4. Haz una primera prueba breve y comprueba tanto la imagen como el sonido.

El búfer conserva la parte más reciente de la partida. A medida que juegas, reemplaza lo más antiguo. **Guarda lo que quieras conservar antes de pausar, detener la captura, aplicar ajustes, cambiar de juego o cerrar Racha.** Estas acciones pueden vaciar el búfer.

## Elegir qué se captura

Abre **Configuración → Captura**. Puedes cambiar la duración de **30 segundos a 20 minutos**, en pasos de 30 segundos, y elegir el atajo para guardar.

| Modo | Qué ocurre |
| --- | --- |
| Juegos · Automático | Racha reconoce la ventana de un juego compatible, incluso si ya estaba abierto. Captura una partida a la vez. |
| Ventana · Manual | Elige una ventana abierta, guarda los ajustes y pulsa **Grabar ahora** en Inicio. |
| Pantalla · Manual | Elige un monitor y pulsa **Grabar ahora**. Todo lo que se vea en esa pantalla puede salir en el vídeo, incluidas otras ventanas y notificaciones. |

En los modos manuales, **Grabar ahora** pone en marcha el búfer. Pulsa **Guardar clip** o el atajo para crear el archivo.

- **Si el juego no aparece**, abre **Configuración → Juegos**. Elige su ventana sin minimizar o pulsa **Buscar .exe** y selecciona el ejecutable de la partida. El lanzador puede ser un programa distinto.
- **Si detecta otra aplicación**, añádela a la lista y pulsa **Excluir**. Para limitar la detección a juegos concretos, activa **Detectar solo los juegos de mi lista**.
- **Si minimizas el juego**, Racha intenta pausar la captura de su ventana y reanudarla al volver. Al cerrar la ventana, el estado **Última jugada disponible** te da 15 segundos para guardar. Si se detecta otro juego antes, puede empezar una sesión nueva.
- **Si quieres abrir Racha al iniciar sesión**, marca **Iniciar con Windows en la bandeja** en el modo automático. Mantén el ejecutable portátil en una ubicación estable si usas esta opción.

## Ajustar el audio

En **Configuración → Captura → Mezclador** elige las fuentes. Pulsa **Aplicar** y después **Guardar ajustes**.

| Opción | Qué se escucha en el clip |
| --- | --- |
| Juego | El sonido de la aplicación capturada. Disponible al grabar una ventana. |
| Todo el sistema | El audio de salida predeterminado de Windows, incluidas llamadas y avisos. Las aplicaciones adicionales se omiten para evitar duplicados. |
| Sin audio principal | Solo las aplicaciones adicionales o el micrófono que hayas activado. Si también los desactivas, el vídeo queda en silencio. |

Con **Juego** o **Sin audio principal**, puedes añadir hasta tres aplicaciones abiertas. El audio se asocia al proceso, por lo que un navegador podría incluir más de una pestaña. Cada fuente tiene su propio volumen de 0 a 150 %. Si el sonido se distorsiona, baja la ganancia.

En **Micrófono** elige el dispositivo. **Probar micro** muestra el nivel durante 15 segundos sin guardar ni reproducir la voz. La prueba termina al detenerla, cambiar de dispositivo o salir del panel. Para grabar tu voz, activa **Grabar micrófono**. Puedes mezclar en mono, reducir el ruido o asignar una tecla para hablar solo mientras la mantienes pulsada.

Activa **Guardar también una pista por fuente** para conservar la mezcla completa como primera pista y cada fuente activa por separado. En el reproductor puedes cambiar qué pista escuchas. Esa selección no elimina las demás al exportar.

**Antes de compartir un recorte**, recuerda que seleccionar una pista cambia la escucha. El archivo conserva todas las pistas, incluida la mezcla. Un clip grabado con una sola mezcla no puede separarse después.

**Durante la partida**, pulsa **Audio** en la barra superior para ajustar los volúmenes sin reiniciar el búfer. El icono de cada fuente la silencia o restaura su volumen. La chincheta mantiene el panel por encima de otras ventanas. **Aviso** controla el sonido que oyes al guardar, inicialmente al 0 %.

## Elegir calidad y consumo

En **Configuración → Vídeo y calidad**, empieza con el codificador automático y H.264 a 60 FPS. Comprueba en Inicio qué codificador se está usando. El modo automático intenta aprovechar la GPU. Si el códec preferido falla, Racha puede probar H.264 y, como alternativa, x264 en CPU. Esta última opción puede aumentar la carga del procesador.

| Perfil rápido | Resolución | FPS | Calidad | Bitrate máximo |
| --- | --- | --- | --- | --- |
| Ligero | 360p | 24 | CQ 23 | 8 Mb/s |
| Equilibrado | 720p | 60 | CQ 20 | 15 Mb/s |
| Alta calidad | 1080p | 60 | CQ 18 | 25 Mb/s |
| Ultra | 1440p | 60 | CQ 18 | Automático |

Los perfiles rápidos eligen el ajuste de menor carga del codificador. Mantienen tu preferencia de códec, GPU y proporción. Si eliges otros valores, verás **Personalizado**. Puedes elegir hasta 2160p y 144 FPS, según tu equipo y el juego.

- Si el juego pierde fluidez, prueba primero con 60 o 30 FPS, una resolución menor y el perfil de menor carga. En equipos compatibles puedes usar NVENC, AMF o Quick Sync.
- Si falta detalle, prueba una calidad más alta o un límite de bitrate mayor. El efecto de CQ depende del codificador. Un número menor suele priorizar el detalle. Racha comprime el vídeo con pérdida y graba en SDR.
- Si buscas compatibilidad con más reproductores, usa H.264. HEVC y AV1 pueden requerir extensiones de vídeo de Windows para la vista previa.
- **Original del juego** conserva la proporción. En **16:9**, puedes mantener la forma original con barras o estirar la imagen hasta llenar el vídeo. El ajuste solo afecta al clip. No elimina las barras que el propio juego ya haya dibujado.

## Búfer y espacio en disco

El búfer **Automático** guarda hasta 2 minutos en RAM. Para duraciones mayores escribe segmentos temporales de vídeo y audio comprimidos fuera de la biblioteca. **Memoria RAM** evita la escritura continua. **Disco local** reduce el uso de RAM, pero necesita espacio para el búfer y para el MP4 que vayas a guardar.

**Caché de Windows** permite a Windows conservar los segmentos temporales en memoria disponible. Si hay presión de memoria puede escribir en disco. No garantiza una reducción de las escrituras ni una cantidad fija de RAM. El modo automático conserva su comportamiento anterior.

**Ver clips** abre los archivos en el Explorador. **Cambiar carpeta** abre un selector que solo muestra carpetas y no mueve los vídeos anteriores. La ubicación temporal preferida es `%LOCALAPPDATA%\Racha\temporales`. En otra unidad se intenta usar una carpeta temporal oculta junto a la biblioteca. Si no es posible, puede utilizarse la unidad del sistema.

En **Configuración → Almacenamiento** puedes cambiar la carpeta y elegir un límite. Cambiar de carpeta deja los MP4 anteriores donde estaban. La biblioteca muestra los MP4 de la carpeta elegida, sin recorrer subcarpetas.

El límite solo genera un aviso mientras la limpieza automática esté desactivada. Si la activas, al guardar un clip nuevo Racha puede enviar a la papelera los originales registrados más antiguos. Se conservan los favoritos, el último clip, los recortes y los vídeos externos. Puedes limitar la limpieza a grabaciones de al menos cinco minutos. El espacio se recupera al vaciar la papelera de Windows.

## Buscar y recortar

En **Mis clips**, pulsa **Ctrl + F** para buscar por título, juego o nombre de archivo. Puedes filtrar por juego y ordenar por fecha o tamaño. La estrella añade un clip a **Favoritos**. Con el botón derecho puedes editar el título, asignar un juego, copiar la ruta o mostrar el archivo en su carpeta.

Los títulos, favoritos y juegos se asocian a la ruta del archivo. Si lo mueves o renombras en el Explorador, puedes perder esa asociación. Editar el título en Racha mantiene el nombre del MP4.

1. Abre el clip y arrastra los extremos de la selección. También puedes colocar el cursor de reproducción y pulsar **I** para el inicio y **O** para el final.
2. Reproduce el intervalo y comprueba la duración.
3. Pulsa **Exportar recorte**. Racha crea otro MP4 junto al original con el sufijo **Recorte**, sin recomprimir el vídeo ni las pistas de audio.

El recorte puede conservar fotogramas de referencia fuera del intervalo visible. Los reproductores que ignoren las listas de edición de MP4 podrían mostrarlos. **No uses el recorte para borrar información sensible de forma irreversible.**

| Atajo | Acción |
| --- | --- |
| F8 | Guardar la jugada durante la captura, si conservas el atajo inicial |
| Ctrl + F / F5 | Buscar en la biblioteca / actualizar la lista |
| Espacio | Reproducir o pausar |
| ← / → | Retroceder o avanzar 0,1 segundos |
| Mayús + ← / → | Retroceder o avanzar 5 segundos |
| I / O | Marcar el inicio o el final |
| Ctrl + E o Ctrl + S | Exportar el recorte |
| F | Marcar o desmarcar como favorito en el editor |
| Supr | Solicitar el envío del clip a la papelera |
| Esc | Volver a la biblioteca o limpiar una búsqueda |

## Solución de problemas

| Si ocurre esto | Prueba lo siguiente |
| --- | --- |
| F8 no responde | Comprueba que ponga **Capturando**. Si el atajo está ocupado, mira la combinación alternativa en Inicio o en la bandeja. También puedes guardar con el botón. |
| La imagen está negra o detenida | Restaura la ventana y prueba el modo ventana sin bordes. Si el juego bloquea la captura de ventana, puedes elegir un monitor manualmente. Revisa antes qué se verá en pantalla. |
| El clip es más corto de lo esperado | Espera a que se llene el búfer. Tras una pausa o un cambio de ajustes, puede haber menos tiempo disponible. |
| No hay sonido | Comprueba la fuente, los volúmenes y la tecla para hablar. Para el micrófono, revisa el permiso de Windows para aplicaciones de escritorio. |
| No se puede previsualizar un vídeo | Puedes recortarlo por tiempo. Para nuevas capturas, prueba H.264. |
| Falta memoria o espacio | Acorta la duración del clip, reduce el bitrate o cambia el búfer entre RAM y disco. |

## Privacidad, actualizaciones y desinstalación

Racha funciona sin cuenta y no publica ni envía tus clips. La detección usa información local de las ventanas y los ejecutables. El micrófono, el cursor y la limpieza automática empiezan desactivados. Si eliges una carpeta sincronizada por otro programa, ese programa podría copiar los vídeos a la nube.

La carpeta `%LOCALAPPDATA%\Racha` contiene los componentes extraídos, ajustes, índices, miniaturas y registros de errores. Puede incluir rutas de archivos, títulos de ventanas y nombres de aplicaciones. Antes de cambiar de versión, Racha conserva una copia de los ajustes e índices locales. Estas copias no incluyen los MP4.

Por defecto, Racha consulta las versiones públicas de GitHub al iniciar y cada seis horas cuando no está capturando ni editando. Para desactivarlo, vuelve a la biblioteca con la captura detenida, pulsa el número de versión y desmarca **Buscar al iniciar y cada 6 horas**. **Buscar** permite hacer la comprobación manual. Si eliges **Actualizar**, Racha verifica la descarga con el SHA-256 publicado por GitHub y se reinicia.

Para desinstalar, desactiva el inicio con Windows si lo usas y sal de Racha. Si usaste el instalador, quítala desde **Aplicaciones instaladas** de Windows. Si usaste la versión portátil, elimina el ejecutable. Los vídeos y los datos locales permanecen en sus carpetas. Antes de retirar datos locales, comprueba dónde guardaste los clips y conserva las copias que necesites.
