# CapsPulse - Caps Lock Indicator

**Baluarte Soluciones** · `v1.1.0`

Indicador visual discreto en pantalla (OSD) para Windows 10 y Windows 11 que muestra cuándo activas o desactivas la tecla **Bloq Mayús (`Caps Lock`)**. Diseñado especialmente para teclados sin LED indicador y configuraciones multimonitor.

---

## Características principales

- **Aviso visual minimalista y nítido:** tarjeta flotante discreta en la parte superior del monitor activo (candado cerrado `"A"` / candado abierto `"a"`).
- **Sin interrupciones:** no roba el foco de tus ventanas ni bloquea clics (`WS_EX_NOACTIVATE` y `WS_EX_TRANSPARENT`).
- **Multimonitor y DPI dinámico:** detecta la pantalla activa y escala automáticamente según los DPI del monitor (`PerMonitorV2`).
- **Bandeja del sistema:** icono con estado en vivo y menú rápido (*Estado y ayuda...*, *Probar indicador en pantalla activa*, *Salir*).
- **Inicio automático con Windows:** configurado desde el primer inicio mediante `Windows.ApplicationModel.StartupTask` en la versión de Microsoft Store (y registro de usuario en ejecución portable), respetando siempre si el usuario decide desactivarlo en **Configuración de Windows → Aplicaciones → Inicio**.
- **100 % offline y privado:** escucha únicamente `VK_CAPITAL` (`WH_KEYBOARD_LL`) en memoria local, sin conexiones de red ni registro de pulsaciones.

---

## Requisitos para compilar

- Windows 10 / 11 (`net8.0-windows10.0.19041.0`)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Windows 10/11 SDK (`makepri.exe` y `makeappx.exe`, requerido únicamente para generar el paquete `.msixupload`)

### Compilar desde PowerShell

```powershell
dotnet build MayusIndicador.sln -c Release
```

### Generar paquete MSIX para Microsoft Store

```powershell
powershell -ExecutionPolicy Bypass -File .\store\Build-Msix.ps1
```

Los paquetes resultantes (`.msix`, `.appxsym` y `.msixupload`) se generan en `store\out\`.

---

## Estructura del proyecto

- [`MayusIndicador/`](MayusIndicador/) — Código fuente WPF (.NET 8) de la aplicación (`Views`, `Services`, `Helpers`, `Assets`)
- [`MayusIndicador.sln`](MayusIndicador.sln) — Solución principal de Visual Studio / .NET
- [`store/`](store/) — Manifiesto MSIX, script de empaquetado (`Build-Msix.ps1`), identidad de Store, activos gráficos y guías de publicación
- [`Iniciar-Indicador.bat`](Iniciar-Indicador.bat) / [`Iniciar-Indicador.vbs`](Iniciar-Indicador.vbs) — Lanzadores locales para ejecución directa

---

## Privacidad

Consulta la [Política de Privacidad](store/POLITICA-PRIVACIDAD.md).
