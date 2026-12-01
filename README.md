# SearchWin

Navegador de escritorio para Windows construido con **WPF (.NET 8)** y **Microsoft Edge WebView2**, inspirado en flujos modernos de navegación por espacios, pestañas verticales y vista dividida.

## Características principales

- **Espacios de trabajo (*Spaces*):** Organiza tus pestañas por contexto, con soporte para espacios aislados (`is_isolated`) y pestañas fijadas (*pinned*).
- **Barra lateral adaptable:** Barra vertical fijable o colapsable con modo superpuesto al pasar el cursor.
- **Vista dividida (*Split View*):** Visualiza dos pestañas lado a lado dentro de la misma ventana.
- **Glance (`Shift + Clic` en enlaces):** Abre una vista previa flotante (`GlanceWindow`) sin perder el contexto de la pestaña actual, con opción de promoverla a una pestaña completa.
- **Suspensión automática de pestañas (*Auto-Sleep*):** Libera recursos suspendiendo pestañas inactivas tras 5 minutos.
- **Bloqueo de anuncios y rastreadores (`AdBlockService`):** Bloquea dominios de publicidad/telemetría conocidos y limpia parámetros de seguimiento en URLs (`fbclid`, `gclid`, `mc_cid`, `mc_eid`, `si`, entre otros).
- **Modo lectura (*Reader Mode*):** Extrae el contenido principal de artículos para una lectura sin distracciones.
- **Panel de IA integrado:** Panel lateral expandible para consultar herramientas de IA mientras navegas.
- **Herramientas por pestaña:** Modo oscuro forzado, selector para ocultar elementos de la página (*Hide Anything*) y Picture-in-Picture.
- **Gestor de descargas y configuración:** Ventanas dedicadas (`DownloadsWindow` y `SettingsWindow`).
- **Persistencia local y sincronización:** Guarda el estado localmente en `%LocalAppData%\SearchWin\` (`state.json` y `sync_config.json`) y soporta sincronización opcional de espacios y pestañas mediante **Turso** (`TursoSyncService`).

## Requisitos

- Windows 10/11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/) (incluido por defecto en Windows 11)

## Estructura del proyecto

```text
SearchWin/
├── App.xaml / App.xaml.cs               # Punto de entrada de la aplicación WPF
├── MainWindow.xaml / MainWindow.xaml.cs # Ventana principal, pestañas, espacios, Split View y WebView2
├── GlanceWindow.xaml / .cs              # Vista previa rápida de enlaces (Shift + Clic)
├── DownloadsWindow.xaml / .cs           # Gestor de descargas
├── SettingsWindow.xaml / .cs            # Configuración general y de sincronización
├── Helpers/
│   └── NativeWindowHelper.cs            # Utilidades de ventana nativa en Windows
├── Models/
│   ├── BrowserSpace.cs                  # Modelo de espacios de trabajo
│   ├── BrowserTab.cs                    # Modelo de pestañas
│   ├── DownloadItem.cs                  # Modelo de elementos descargados
│   └── SyncModels.cs                    # Modelos de estado local y sincronización
└── Services/
    ├── AdBlockService.cs                # Bloqueo de dominios y limpieza de parámetros de rastreo
    ├── LocalStateService.cs             # Persistencia local en AppData
    └── TursoSyncService.cs              # Sincronización remota vía Turso HTTP API
```

## Compilación y ejecución

```powershell
dotnet restore
dotnet build
dotnet run
```
