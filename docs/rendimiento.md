# Rendimiento de Racha

## Cuando no hay partida

La aplicación espera avisos de Windows. Al iniciar en bandeja, la ventana de la biblioteca se crea cuando se abre Racha por primera vez. Fuera de una sesión no hay un proceso de captura codificando vídeo. Las consultas automáticas de versiones se aplazan si estás grabando o recortando.

En la biblioteca se lee el índice del MP4 para mostrar la duración. Las imágenes se conservan en caché con una clave que incluye ruta, tamaño y fecha de modificación. La previsualización espera 430 ms con el puntero sobre una miniatura para evitar abrir vídeos de paso. Al minimizar se liberan el reproductor y las miniaturas de la página.

## Durante la captura

La interfaz gestiona la sesión. El proceso de captura trabaja con libobs y Direct3D 11. El codificador automático prefiere la GPU cuando está disponible. Conviene comprobar el codificador que realmente aparece en Inicio, ya que el coste en CPU puede cambiar si se utiliza x264.

La duración del búfer y la tasa de bits determinan cuánto vídeo se retiene. Por ejemplo, 20 minutos a 25 Mb/s constantes representan unos 3,75 GB solo de vídeo. Con calidad constante el tamaño puede variar según la escena. El modo de disco conserva segmentos locales ya comprimidos y reutiliza su contenido al guardar.

## Decisiones de arquitectura

Se mantiene WPF para los controles y la integración con Windows. La captura y codificación se apoyan en la [arquitectura nativa de OBS](https://docs.obsproject.com/backend-design). La interoperabilidad con [bibliotecas de Rust mediante una interfaz C](https://doc.rust-lang.org/nomicon/ffi.html) sería viable para una operación de CPU identificada con un perfilador. Cambiar de lenguaje no reduce por sí solo el coste del codificador de la GPU.

## Cómo comparar dos versiones

1. Repite la misma escena con límite de FPS, resolución de salida, aspecto, fuente de audio, calidad, códec, duración y búfer iguales. Mantén la ventana del juego en primer plano.
2. Prueba primero sin grabador. Después alterna el orden de las dos versiones en varias rondas, dejando el mismo calentamiento. Si se ejecutan a la vez, las dos compiten por la GPU.
3. Suma el tiempo de CPU y la memoria privada residente de todos los procesos de cada aplicación. Anota por separado memoria de vídeo, motor 3D, codificación y escrituras. No sumes los porcentajes de motores diferentes.
4. Comprueba los tiempos de fotograma del juego y revisa el MP4 exportado. Los contadores del codificador no miden el tiempo desde una pulsación hasta el cambio visible en el monitor. Los FPS nominales del archivo tampoco demuestran que todos los fotogramas sean distintos.
