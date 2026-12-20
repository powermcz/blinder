# Blinder

Aplicación de bandeja para **Windows 11** con varios monitores. Mantiene atenuados todos los monitores en los que **no** está el ratón, de dos formas a la vez:

- **Brillo real del monitor**: DDC/CI en monitores externos y WMI en el panel integrado de portátiles.
- **Capa oscura**: una ventana negra translúcida, siempre encima y transparente a los clics, sobre cada monitor inactivo (con fundido suave).

En cuanto el ratón cruza a otro monitor, ese se ilumina y el anterior se atenúa. Esto y la atenuación por pantalla completa son **dos funciones independientes**: puedes dejar el seguimiento del ratón desactivado (todos los monitores iluminados) y que solo se atenúen al empezar un juego o vídeo a pantalla completa. Si un juego o un vídeo pasa a pantalla completa, su monitor se mantiene iluminado aunque el ratón esté en otro (ver [Pantalla completa](#pantalla-completa-juegos-y-vídeo)).

## Compilar y ejecutar

Requisitos: Windows 10/11 x64 y el [SDK de .NET 9](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.9`). Con el SDK 8 basta cambiar `TargetFramework` a `net8.0-windows` en `Blinder.csproj`.

```powershell
git clone https://github.com/powermcz/blinder.git
cd blinder
.\build.ps1          # genera .\dist\Blinder.exe
.\build.ps1 -Run     # compila y lo lanza
```

`build.ps1` comprueba que el SDK instalado sea compatible con el `TargetFramework` del proyecto y limpia restos de restauraciones anteriores. El resultado es un único `Blinder.exe` que necesita el *.NET Desktop Runtime* de esa misma versión (viene con el SDK).

Durante el desarrollo también sirve `dotnet run`.

## Uso

Blinder vive en la bandeja del sistema (si no ves el icono, está en el desplegable `^`).

| Acción | Efecto |
|---|---|
| **Ctrl+Alt+B** | Activar / pausar el seguimiento del ratón |
| **Ctrl+Alt+G** | Activar / desactivar la atenuación con pantalla completa (muestra un aviso con el nuevo estado) |
| **Clic** en el icono | Activar / pausar el seguimiento del ratón (la atenuación por pantalla completa sigue su propio ajuste) |
| Clic derecho | Atenuar según el ratón, Atenuar con pantalla completa, Ajustes, Iniciar con Windows, Salir |

Con la pausa (y sin pantalla completa) o al salir, todos los monitores recuperan su brillo original.

### Ajustes

| Ajuste | Qué hace | Por defecto |
|---|---|---|
| Capa oscura / Oscuridad | Opacidad de la capa negra sobre los monitores inactivos (0–95 %) | activada, 60 % |
| Bajar el brillo del monitor / Brillo | Brillo de los monitores inactivos como % de su brillo normal | activado, 30 % |
| Duración del fundido | Animación de la capa al cambiar de monitor | 200 ms |
| Retardo al cambiar | Tiempo que el ratón debe estar en otro monitor antes de cambiar el activo; evita parpadeos al cruzar de paso | 100 ms |
| Atenuar los monitores inactivos según el ratón | Seguimiento del ratón (el icono lo activa y pausa con un clic) | activado |
| Atenuar al pasar a pantalla completa | Un juego o vídeo a pantalla completa fija su monitor como activo y atenúa el resto, esté donde esté el ratón **y aunque el seguimiento del ratón esté desactivado** | activado |
| Iniciar con Windows | Arranque automático (clave `Run` del usuario) | desactivado |

Se pueden usar las dos técnicas, una sola, o ninguna. Los cambios se aplican y guardan al instante.

La ventana de ajustes lista los monitores detectados y qué método de brillo usa cada uno (`DDC/CI`, `WMI (panel integrado)` o `sin control de brillo`, en cuyo caso solo se usa la capa oscura).

### Tema

La ventana de ajustes sigue el tema de Windows (*Configuración › Personalización › Colores › Elige tu modo*): barra de título y controles oscuros si las aplicaciones usan el modo oscuro. Si cambias el modo con la ventana abierta, se actualiza al momento. El menú contextual del icono mantiene el aspecto del sistema.

## Pantalla completa (juegos y vídeo)

Cada 250 ms Blinder mira la ventana en primer plano. La considera «a pantalla completa» si ocupa un monitor entero y no es una ventana normal maximizada:

- su rectángulo coincide con el del monitor (juegos en pantalla completa o sin bordes, F11 en navegadores, YouTube/Netflix a pantalla completa, reproductores de vídeo, apps de la Tienda), o
- no tiene barra de título y cubre todo el monitor.

Si ninguna de las dos reglas lo reconoce, se pregunta a Windows (`SHQueryUserNotificationState`, lo que usa el sistema para silenciar notificaciones durante un juego): si dice que hay una aplicación a pantalla completa y la ventana en primer plano ocupa al menos el 80 % de su monitor, también cuenta.

Además debe mantenerse así unos 600 ms (evita falsos positivos con Alt+Tab o animaciones). La barra de tareas, la vista de tareas, el menú Inicio y las ventanas de Blinder (incluida la de ajustes) **no cambian el estado**: puedes abrir los ajustes con un juego a pantalla completa en otro monitor sin que se suelte. Hacer clic en el escritorio o en otra aplicación sí lo termina.

Mientras dura, el monitor de esa ventana queda iluminado y los demás se atenúan. **Al hacer clic en otra ventana (por ejemplo, en otro monitor) el foco cambia y Blinder vuelve a seguir al ratón** hasta que vuelva a haber una pantalla completa en primer plano. La ventana de ajustes muestra `Pantalla completa: <proceso> (<clase>) → monitor N` cuando hay una detectada y, debajo, `Última ventana analizada`, con la decisión para la última ventana en primer plano (y por qué).

### GeForce NOW

El cliente de escritorio de GeForce NOW (`GeForceNOW.exe`) está reconocido como cliente de juegos en la nube y se le aplica una regla algo más permisiva (cubrir el monitor con 8 px de margen, aunque tenga barra de título, siempre que no esté maximizada). La partida en el navegador (play.geforcenow.com) se trata como cualquier otra pantalla completa del navegador.

> NVIDIA no documenta cómo crea el cliente su ventana de pantalla completa, así que esto **no está verificado en un equipo real**. Si GeForce NOW no se detecta, abre los ajustes con el juego a pantalla completa en otro monitor y mira la línea de «Pantalla completa». Blinder anota en `blinder.log` cada cambio de ventana en primer plano con lo que ha decidido (`Primer plano: proceso=… clase=… estilo=… ventana=… monitor1=… cobertura=… → …`) y cuándo empieza y termina la pantalla completa, que es lo que hace falta para ajustar la regla.

## Cómo funciona

- **Seguimiento**: un temporizador (40 ms) lee la posición del cursor y averigua en qué monitor está. El cambio de monitor activo solo cuesta unas llamadas a Win32.
- **Capa oscura** (`OverlayForm`): una ventana por monitor con estilos `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST`. El alfa se anima con `SetLayeredWindowAttributes`. No roba foco, no sale en Alt+Tab y deja pasar ratón y teclado. Cada segundo se reafirma que esté por encima de la barra de tareas.
- **Brillo real** (`HardwareBrightness`): DDC/CI y WMI son lentos, así que cada monitor tiene su propio hilo y las órdenes se agrupan (solo cuenta la última). Antes de atenuar un monitor se lee su brillo actual, de modo que se respeta lo que hayas ajustado a mano; al reactivarlo se restaura exactamente ese valor. El porcentaje de brillo atenuado se aplica al tramo entre el mínimo del monitor y tu brillo normal, así que nunca baja de ese mínimo.
- **Cambios de configuración**: al conectar/desconectar monitores, cambiar la resolución, reanudar tras suspensión o desbloquear la sesión, se vuelve a detectar todo. Los eventos de pantalla que no cambian los monitores ni sus rectángulos (típicos al abrir un juego) se ignoran, para no tocar el brillo en mitad de una partida.
- **DPI**: la app es *PerMonitorV2*, por lo que funciona con monitores con escalados distintos.

## Archivos de datos

En `%APPDATA%\Blinder\`:

- `settings.json`: ajustes.
- `state.json`: brillo normal de los monitores *mientras están atenuados*. Si Blinder se cerrara de forma abrupta, en el siguiente arranque se restaura ese brillo. Se borra solo cuando todo está restaurado.
- `blinder.log`: registro de actividad y errores. Incluye el arranque, la pantalla completa y cada cambio de ventana en primer plano que se analiza (nombre del proceso, clase y posición de la ventana). Al pasar de 256 KB se borra y empieza de nuevo. No se envía a ningún sitio, pero revísalo antes de compartirlo.

## Limitaciones y problemas habituales

- **El brillo del monitor no cambia, solo la capa**: el monitor debe tener activado **DDC/CI** en su menú OSD. Algunos adaptadores y docks (DisplayLink, algunos HDMI/KVM) no transmiten DDC/CI; en ese caso queda la capa oscura.
- **Portátil con panel integrado**: se controla por WMI. Si el controlador gráfico no lo expone, ese panel solo usa la capa.
- **Escrituras DDC/CI**: solo se escribe al cambiar de monitor activo o al tocar los ajustes, nunca de forma continua.
- **Barra de tareas**: Windows puede volver a poner la barra de tareas por encima durante un segundo tras interactuar con ella; la capa la recupera enseguida.
- **Pantalla completa exclusiva** (algunos juegos): la capa no puede dibujarse sobre ese monitor, pero ese es justo el monitor que se mantiene iluminado; los demás sí se atenúan.
- **Juegos que se minimizan al pasar el ratón o hacer clic en otro monitor**: es el comportamiento del juego, no de Blinder. La capa deja pasar los clics, así que hacer clic en un monitor atenuado actúa sobre lo que hay debajo.
- **Capturas y grabaciones**: la capa oscura aparece en ellas.
- **Pantallas especiales de Windows** (UAC, bloqueo): son otro escritorio y la capa no se ve en ellas.

## Estructura

```
Blinder.csproj        proyecto (.NET, WinForms)
Program.cs            punto de entrada, instancia única, DPI
TrayApp.cs            icono de bandeja, menú, atajo global
SettingsForm.cs       ventana de ajustes
ThemeHelper.cs        tema claro/oscuro de la ventana de ajustes
BlinderEngine.cs      seguimiento del ratón y lógica de atenuación
FullscreenWatcher.cs  detección de juegos y vídeo a pantalla completa
MonitorSlot.cs        un monitor: capa + brillo
OverlayForm.cs        ventana de la capa oscura
HardwareBrightness.cs brillo físico (DDC/CI y WMI) en hilo propio
MonitorEnumerator.cs  detección de monitores
BlinderSettings.cs    ajustes persistentes
StateStore.cs         recuperación tras cierre abrupto
HotkeyWindow.cs       atajos globales Ctrl+Alt+B y Ctrl+Alt+G
AutoStart.cs          inicio con Windows
AppPaths.cs           carpeta de datos y registro (blinder.log)
TrayIcons.cs          iconos dibujados en tiempo de ejecución
NativeMethods.cs      P/Invoke
Assets\blinder.ico    icono de la aplicación
build.ps1             script de compilación
```
