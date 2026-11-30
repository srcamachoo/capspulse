# Guía para subir CapsPulse - Caps Lock Indicator a Microsoft Store

El proyecto ya cuenta con soporte nativo para **MSIX**, `Windows.ApplicationModel.StartupTask`, `AppInstance.GetActivatedEventArgs()`, activos visuales (`32` PNGs generados en `store\PackageFiles\Assets`) y la identidad oficial de **Baluarte Soluciones** configurada.

---

## Paso 1: Identidad configurada desde Partner Center

`store\store-identity.json` ya está configurado con tu producto reservado en Partner Center:
- **Nombre reservado:** `CapsPulse - Caps Lock Indicator`
- **IdentityName:** `BaluarteSoluciones.CapsPulse-CapsLockIndicator`
- **Publisher:** `CN=60F5509F-4514-4265-8126-ABD597194FBE`
- **PublisherDisplayName:** `Baluarte Soluciones`

> *Si prefieres compartir el enlace solo con tus amigos y que no salga en búsquedas públicas de la Store:* en Partner Center ve a **Pricing and availability → Visibility → Discoverability** y selecciona **"Make this product available but not discoverable in the Store"**.

---

## Paso 2: Generar el paquete `.msixupload` final

Abre PowerShell en la carpeta raíz del proyecto y ejecuta:

```powershell
powershell -ExecutionPolicy Bypass -File .\store\Build-Msix.ps1
```

Esto generará en `store\out\`:
- `CapsPulse_1.1.0.0_x64.msixupload` ← **Este es el archivo que debes subir a Partner Center** (Microsoft lo firma automáticamente al aprobarse; no necesitas comprar certificado).

---

## Paso 3: Datos recomendados para tu envío en Partner Center

### Ficha de la tienda (Store listing - Español)
- **Descripción corta:**
  > Indicador visual limpio y minimalista en pantalla cuando activas o desactivas Bloq Mayús, pensado para teclados sin LED y entornos multimonitor.
- **Descripción:**
  > CapsPulse - Caps Lock Indicator muestra una tarjeta discreta y nítida en la parte superior de tu pantalla activa cada vez que activas o desactivas la tecla Bloq Mayús (Caps Lock), sin robar el foco ni interrumpir lo que estás escribiendo o jugando.
  >
  > Características principales:
  > • Respuesta instantánea en pantalla con diseño minimalista (candado cerrado "A" / abierto "a").
  > • Soporte multimonitor real y escalado DPI automático (PerMonitorV2).
  > • No roba el foco de tus ventanas ni bloquea clics.
  > • Icono en la bandeja del sistema con menú rápido ("Estado y ayuda...", prueba manual e inicio automático con Windows).
  > • 100 % offline y privado: no recopila ni transmite ninguna pulsación ni dato personal.

### Activos gráficos ya listos para subir
- En `store\ListingAssets\` tienes `IconoTienda-300x300.png` y `IconoTienda-400x400.png`.
- También necesitarás subir al menos 1 captura de pantalla de tu app en uso (mínimo `1366×768`, PNG).

### Política de privacidad (Obligatoria)
- Partner Center pide una URL pública de política de privacidad. Puedes subir `store\POLITICA-PRIVACIDAD.md` a un repositorio/GitHub Pages, Notion público o tu web y pegar ese enlace en la ficha.

### Notas para la certificación (Notes for certification) — **MUY IMPORTANTE**
Como la app usa la capacidad restringida `runFullTrust`, un hook global de teclado (`WH_KEYBOARD_LL`) y `windows.startupTask` (`Enabled="true"`), pega esta explicación (en inglés para agilizar la revisión) en el campo **Notes for certification**:

> **Why `runFullTrust`, `WH_KEYBOARD_LL`, and `StartupTask (Enabled="true")` are required:**
> CapsPulse - Caps Lock Indicator is a lightweight Caps Lock on-screen visual indicator utility designed for keyboards without a physical LED indicator. Because users need Caps Lock feedback continuously from the moment they sign in to Windows, `windows.startupTask` is enabled by default (`Enabled="true"`). Users retain full control and can disable auto-start at any time via Windows Settings > Apps > Startup (accessible directly via the "Configuración de Windows" button inside the app's "Estado y ayuda..." window) or Task Manager; the app never overrides `DisabledByUser` or `DisabledByPolicy`.
>
> It requires `runFullTrust` solely to register a global low-level keyboard hook (`SetWindowsHookEx` with `WH_KEYBOARD_LL`) that listens exclusively for the `VK_CAPITAL` (Caps Lock) key toggle across desktop applications, and to display a non-activating, click-through topmost WPF overlay (`WS_EX_NOACTIVATE | WS_EX_TRANSPARENT`) on the active monitor.
>
> **Privacy:** The application does NOT log, store, or transmit any keystrokes, text input, or personal data. It makes zero network connections.
>
> **How to test:**
> 1. Launch the app. On first launch, the "Estado y ayuda" window opens and a brief OSD preview appears near the top of the screen.
> 2. Press the `Caps Lock` key multiple times in any app (e.g., Notepad) to verify the padlock ("A" locked / "a" unlocked) overlay appears briefly without stealing focus.
> 3. Right-click the system tray icon near the clock to test the indicator, open "Estado y ayuda..." (which includes a direct button to Windows Startup Settings), or exit.
