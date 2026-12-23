<p align="center">
  <img src="Assets/Logo/SearchWin-256.png" width="96" height="96" alt="Icono de SearchWin">
</p>

<h1 align="center">SearchWin</h1>

<p align="center">
  Navegador para Windows con pestañas verticales, espacios con sesiones independientes y vista dividida.
</p>

<p align="center">
  <strong>Windows 10 y 11 · x64</strong> &nbsp; · &nbsp; .NET 8 &nbsp; · &nbsp; WPF &nbsp; · &nbsp; Microsoft Edge WebView2
</p>

<p align="center">
  <a href="#inicio">Inicio rápido</a> &nbsp; · &nbsp;
  <a href="#espacios">Espacios</a> &nbsp; · &nbsp;
  <a href="#rendimiento">Rendimiento</a> &nbsp; · &nbsp;
  <a href="#atajos">Atajos</a> &nbsp; · &nbsp;
  <a href="#datos">Datos</a> &nbsp; · &nbsp;
  <a href="#desarrollo">Desarrollo</a>
</p>

![SearchWin con el espacio Viajes, tres pestañas fijadas y una guía ilustrada de Patagonia](docs/capturas/espacio.png)

SearchWin agrupa las páginas de cada proyecto en una barra lateral. Puedes mantener abiertas dos cuentas de un mismo sitio en espacios distintos, consultar dos páginas en paralelo y decidir cuándo se suspenden las pestañas que dejas en segundo plano.

<a name="inicio"></a>

## Inicio rápido

Para compilar desde el código fuente necesitas **Windows 10 u 11 de 64 bits**, el [SDK de .NET 8](https://dotnet.microsoft.com/es-es/download/dotnet/8.0) y [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). La primera restauración descarga las dependencias desde NuGet.

Abre PowerShell en la raíz del repositorio y ejecuta estos comandos.

```powershell
dotnet restore SearchWin.csproj
dotnet build SearchWin.csproj -c Release --no-restore
dotnet run --project SearchWin.csproj -c Release --no-build
```

El ejecutable queda en `bin\Release\net8.0-windows\win-x64\SearchWin.exe`. Conserva los archivos que lo acompañan. La compilación depende de **.NET Desktop Runtime 8** y de **WebView2 Runtime** en el equipo de destino.

<a name="espacios"></a>

## Espacios y pestañas

1. **Crea un espacio.** Pulsa **+** al pie de la barra lateral y escribe un nombre. Activa **Aislar cookies y sesiones** si quieres iniciar sesión con otra cuenta en ese espacio.
2. **Fija lo que usas a diario.** Haz clic derecho en una pestaña y elige **Fijar pestaña (Pin)**. Sus accesos quedan encima de las pestañas normales.
3. **Consulta dos páginas a la vez.** Con una página abierta, haz clic derecho en otra pestaña y elige **Abrir en vista dividida**. Arrastra el separador para repartir el ancho.

![Vista dividida de SearchWin con una guía de Patagonia a la izquierda y un itinerario de tres días a la derecha](docs/capturas/vista-dividida.png)

*Capturas de SearchWin con páginas locales de demostración. Latitud y Cuaderno ilustran cómo consultar una guía mientras organizas el viaje.*

Para consultar un enlace sin perder tu lugar, usa **Mayús + clic**. La vista previa flotante *Glance* permite abrir la página en una pestaña completa si decides conservarla.

### Herramientas de navegación

- **Lectura y apariencia.** Extrae el texto principal de un artículo, fuerza el modo oscuro por sitio u oculta elementos de una página. Puedes restaurar los elementos desde el menú de la pestaña.
- **Vídeo y audio.** Usa el minirreproductor, abre un vídeo en una ventana flotante o activa la pantalla completa del reproductor para ocupar el monitor.
- **Panel de IA.** Abre Gemini, ChatGPT o Claude junto a la página actual desde el botón **IA**.
- **Bloqueo de contenido.** El botón **AdBlock** controla el bloqueo de dominios conocidos de publicidad y rastreo. SearchWin también elimina determinados parámetros de seguimiento de los enlaces.
- **Descargas.** Consulta el progreso y accede a los archivos descargados desde el gestor de descargas.

## Rendimiento

Abre **Configuración** con <kbd>Ctrl</kbd> + <kbd>,</kbd> y busca **Rendimiento**. El perfil se aplica al seleccionarlo. Cada uno conserva sus propios tiempos. Pulsa **Guardar tiempos** antes de cambiar de perfil o **Restablecer perfil** para recuperar los valores de la tabla.

| Perfil | Suspender al minimizar | Suspender pestaña inactiva | Liberar vista inactiva | Sincronizar al minimizar |
| --- | ---: | ---: | ---: | ---: |
| Eco | 5 s | 30 s | 5 min | 10 min |
| **Equilibrado** · inicial | 30 s | 3 min | 15 min | 5 min |
| Rendimiento | 2 min | 10 min | 60 min | 1 min |

![Configuración de SearchWin con los cuatro tiempos editables del perfil Eco](docs/capturas/perfil-eco.png)

**Eco** aplaza la carga de los enlaces web abiertos en segundo plano hasta que los seleccionas. **Rendimiento** conserva las vistas durante más tiempo para facilitar los cambios frecuentes de pestaña. Si queda poca RAM, SearchWin puede acortar los plazos de las pestañas inactivas en cualquier perfil.

### Suspender o liberar memoria

| Acción | Qué ocurre al volver |
| --- | --- |
| **Suspender** | SearchWin conserva la vista de WebView2 y reanuda la página sin recargarla. |
| **Liberar memoria** | SearchWin descarta la vista, recarga la URL al abrir la pestaña e intenta recuperar el desplazamiento vertical. Se puede perder el historial interno o el estado dinámico de la página. |

Al minimizar, SearchWin oculta las vistas de inmediato. Si restauras la ventana antes de que termine el plazo, cancela la suspensión pendiente. En equipos compatibles con Windows 11 también solicita el modo de eficiencia EcoQoS para el proceso de la interfaz.

### Administrador de tareas

Abre **Tareas** o pulsa <kbd>Mayús</kbd> + <kbd>Esc</kbd>. La columna **Diagnóstico** ayuda a identificar por qué una pestaña sigue activa, por ejemplo, si se detectó un formulario editado, una descarga o reproducción multimedia. Selecciona una pestaña para abrirla, suspenderla o liberar su memoria.

![Administrador de tareas con el historial de RAM y CPU, una pestaña suspendida y los procesos de WebView2](docs/capturas/tareas.png)

Las gráficas muestran hasta cinco minutos de actividad mientras el administrador está abierto. El consumo se presenta por **proceso**, ya que varias pestañas pueden compartir uno. La suma de RAM residente puede contar memoria compartida más de una vez. Las cifras de la captura pertenecen a la sesión de demostración.

## Atajos

| Acción | Atajo |
| --- | --- |
| Nueva pestaña / reabrir la última cerrada | `Ctrl + T` / `Ctrl + Mayús + T` |
| Cerrar la pestaña o suspenderla si está fijada | `Ctrl + W` |
| Ir a la barra de direcciones | `Ctrl + L` |
| Pestaña siguiente / anterior | `Ctrl + Tab` / `Ctrl + Mayús + Tab` |
| Cambiar de espacio por posición | `Ctrl + Mayús + 1…9` |
| Mostrar u ocultar la barra lateral | `Ctrl + S` |
| Alternar la vista dividida | `Ctrl + Alt + S` |
| Vista previa de un enlace | `Mayús + clic` |
| Alternar el modo lectura | `Ctrl + Mayús + R` |
| Forzar el modo oscuro del sitio | `Ctrl + Mayús + D` |
| Seleccionar un elemento para ocultarlo | `Ctrl + Mayús + H` |
| Vídeo flotante | `Ctrl + Mayús + P` |
| Abrir o cerrar el panel de IA | `Ctrl + Alt + A` |
| Administrador de tareas | `Mayús + Esc` |
| Configuración | `Ctrl + ,` |

<a name="datos"></a>

## Datos y sincronización

SearchWin guarda la sesión y la configuración en `%LOCALAPPDATA%\SearchWin\`. Puedes utilizar el navegador sin configurar Turso.

- **Sesión local.** SearchWin protege el contenido de `state.json` y el token de Turso de `sync_config.json` con DPAPI de la cuenta de Windows.
- **Perfiles web.** Los espacios compartidos usan `Shared\`. Cada espacio aislado usa su propio directorio en `Spaces\`. El panel de IA utiliza el perfil compartido.
- **Sincronización opcional.** Para conectar una base de datos de Turso, abre **Sync**, activa la sincronización, introduce la URL de la base (`libsql://` o `https://`) y su token, y pulsa **Guardar y sync**.

> [!IMPORTANT]
> El aislamiento separa las cookies y sesiones web. Si activas la sincronización, SearchWin también envía a Turso los nombres de los espacios aislados y los títulos y URL de sus pestañas. Tenlo en cuenta si trabajas con enlaces privados.

## Desarrollo

### Pruebas

Ejecuta la suite xUnit desde la raíz del repositorio en Windows x64.

```powershell
dotnet test Tests/SearchWin.Tests.csproj -c Release
```

Las pruebas de persistencia emplean directorios temporales y DPAPI del usuario de Windows. Las pruebas de sincronización simulan las respuestas HTTP de Turso y no necesitan credenciales reales.

### Mapa del proyecto

| Ubicación | Responsabilidad |
| --- | --- |
| [MainWindow.xaml](MainWindow.xaml) y [MainWindow.xaml.cs](MainWindow.xaml.cs) | Interfaz principal, inicialización y cierre. |
| [Views/](Views/) | Navegación, pestañas, vista dividida, pantalla completa y atajos. |
| [Models/](Models/) | Espacios, pestañas, perfiles y datos de sesión. |
| [Services/](Services/) | Persistencia, sincronización, WebView2, descargas y política de memoria. |
| [Helpers/](Helpers/) | Integración con las ventanas nativas, DPAPI y EcoQoS. |
| [Configuración](SettingsWindow.xaml) y [administrador de tareas](TaskManagerWindow.xaml) | Ajustes del navegador y diagnóstico de recursos. |
| [Tests/](Tests/) | Pruebas automatizadas con xUnit. |
| [registro-de-cambios/](registro-de-cambios/) | Cambios, verificaciones y mediciones por fecha. |
