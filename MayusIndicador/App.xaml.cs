using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using MayusIndicador.Helpers;
using MayusIndicador.Services;
using MayusIndicador.Views;

namespace MayusIndicador;

public partial class App : System.Windows.Application
{
    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDesktop(uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserObjectInformation(IntPtr hObj, int nIndex, StringBuilder pvInfo, int nLength, out int lpnLengthNeeded);

    private const int VK_CAPITAL = 0x14;
    private const int UOI_NAME = 2;
    private const string MutexPrefix = "MayusIndicador_SingleInstance_Mutex_Baluarte";
    private const string WakeEventPrefix = "MayusIndicador_Wake_Event_Baluarte";

    private static Mutex? _singleInstanceMutex;
    private static bool _ownsMutex;

    private EventWaitHandle? _wakeEvent;
    private RegisteredWaitHandle? _wakeWaitRegistration;
    private TrayIconManager? _trayIconManager;
    private OverlayWindow? _overlayWindow;
    private StatusWindow? _statusWindow;
    private KeyboardHookService? _keyboardHookService;
    private DispatcherTimer? _watchdogTimer;
    private DispatcherTimer? _initialTestTimer;
    private bool _currentCapsState;
    private int _watchdogTicks;
    private int _pendingHookUpdates;
    private bool _isExiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        // 1. Garantizar instancia única por escritorio y avisar a la instancia activa si se vuelve a abrir
        _singleInstanceMutex = new Mutex(true, GetDesktopScopedKernelName(MutexPrefix), out bool createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            NotifyExistingInstance();
            Shutdown(0);
            return;
        }

        base.OnStartup(e);

        try
        {
            // Activar inicio automático por defecto en primer uso (sin preguntar; respetando si el usuario luego lo desactiva en Windows)
            StartupManager.EnsureDefaultEnabledOnFirstRun();

            // Leer estado físico inicial
            _currentCapsState = GetRealCapsLockState();

            _overlayWindow = new OverlayWindow();
            _overlayWindow.Closed += (_, _) =>
            {
                _overlayWindow = null;
                if (!_isExiting)
                {
                    OnExitRequested();
                }
            };
            _overlayWindow.Show();

            // Canal para despertar/notificar si el usuario abre el ejecutable por segunda vez
            InitializeWakeListener();

            // Administrador del icono en bandeja
            _trayIconManager = new TrayIconManager(
                _currentCapsState,
                ShowStatusWindow,
                OnManualTestRequested,
                OnExitRequested);

            // 2. Gancho de teclado de bajo nivel (0 ms latencia)
            _keyboardHookService = new KeyboardHookService();
            _keyboardHookService.CapsLockPressed += OnCapsLockKeyPressed;

            // 3. Temporizador guardián (Watchdog) cada 100ms:
            // Sincroniza estado si se cambió mediante OSK/software y verifica salud del hook
            _watchdogTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };
            _watchdogTimer.Tick += OnWatchdogTick;
            _watchdogTimer.Start();

            // 4. Breve OSD inicial y bienvenida en el primer uso (silencioso si arrancó por StartupTask)
            bool startedFromStartupTask = IsLaunchedByStartupTask();
            bool isFirstRun = AppLogger.TryConsumeFirstRunFlag();
            _initialTestTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _initialTestTimer.Tick += (_, _) =>
            {
                _initialTestTimer?.Stop();
                if (_isExiting) return;

                _overlayWindow?.ShowOsd(_currentCapsState);
                if (!startedFromStartupTask && isFirstRun)
                {
                    if (StartupManager.IsPackaged)
                    {
                        ShowStatusWindow();
                    }

                    _trayIconManager?.ShowInfoBalloon(
                        "CapsPulse está activo",
                        "Pulsa Bloq Mayús para probar el aviso. Ya quedó configurado para iniciar automáticamente con Windows; haz clic aquí para ver Estado y ayuda.",
                        6000);
                }
            };
            _initialTestTimer.Start();
        }
        catch (Exception ex)
        {
            AppLogger.Log($"App: Error fatal en OnStartup: {ex}");
            System.Windows.MessageBox.Show(
                $"No se pudo iniciar CapsPulse correctamente.\n\nDetalle: {ex.Message}\nRegistro: {AppLogger.LogFilePath}",
                "CapsPulse",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static bool IsLaunchedByStartupTask()
    {
        if (!StartupManager.IsPackaged)
        {
            return false;
        }

        try
        {
            var args = global::Windows.ApplicationModel.AppInstance.GetActivatedEventArgs();
            return args?.Kind == global::Windows.ApplicationModel.Activation.ActivationKind.StartupTask;
        }
        catch
        {
            return false;
        }
    }

    private void InitializeWakeListener()
    {
        try
        {
            string eventName = GetDesktopScopedKernelName(WakeEventPrefix);
            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
            _wakeWaitRegistration = ThreadPool.RegisterWaitForSingleObject(
                _wakeEvent,
                static (state, timedOut) =>
                {
                    if (!timedOut && state is App app)
                    {
                        app.OnWakeSignalReceived();
                    }
                },
                this,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"App: No se pudo inicializar señal de instancia única: {ex.Message}");
        }
    }

    private static void NotifyExistingInstance()
    {
        try
        {
            string eventName = GetDesktopScopedKernelName(WakeEventPrefix);
            if (EventWaitHandle.TryOpenExisting(eventName, out var existingEvent))
            {
                using (existingEvent)
                {
                    existingEvent.Set();
                }
            }
        }
        catch
        {
            // Si no se pudo abrir el evento, salir limpiamente igual
        }
    }

    private void OnWakeSignalReceived()
    {
        if (_isExiting || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            if (_isExiting) return;

            bool state = GetRealCapsLockState();
            _currentCapsState = state;
            _overlayWindow?.ShowOsd(state);
            _trayIconManager?.UpdateState(state);
            if (StartupManager.IsPackaged)
            {
                ShowStatusWindow();
            }
            _trayIconManager?.ShowInfoBalloon(
                "CapsPulse ya está activo",
                "La aplicación ya se encuentra ejecutándose en la bandeja del sistema (junto al reloj). Haz clic aquí para abrir Estado y ayuda.",
                4500);
        }));
    }

    private void ShowStatusWindow()
    {
        if (_isExiting) return;

        if (_statusWindow is not null)
        {
            if (_statusWindow.WindowState == WindowState.Minimized)
            {
                _statusWindow.WindowState = WindowState.Normal;
            }
            _statusWindow.RefreshState();
            _statusWindow.Activate();
            return;
        }

        _statusWindow = new StatusWindow(
            GetRealCapsLockState,
            () => _keyboardHookService is not null
                ? (_keyboardHookService.IsHookActive, _keyboardHookService.LastHookErrorCode)
                : (false, 0),
            () => _overlayWindow?.GetActiveMonitorSummary() ?? "No disponible",
            OnManualTestRequested);

        _statusWindow.Closed += (_, _) => _statusWindow = null;
        _statusWindow.Show();
        _statusWindow.Activate();
    }

    private static string GetDesktopScopedKernelName(string prefix)
    {
        try
        {
            IntPtr hDesk = GetThreadDesktop(GetCurrentThreadId());
            if (hDesk != IntPtr.Zero)
            {
                var sb = new StringBuilder(128);
                if (GetUserObjectInformation(hDesk, UOI_NAME, sb, sb.Capacity * sizeof(char), out _) && sb.Length > 0)
                {
                    string safeName = sb.ToString().Replace('\\', '_').Replace('/', '_');
                    return $"{prefix}_{safeName}";
                }
            }
        }
        catch
        {
            // Fallback al prefijo base
        }

        return prefix;
    }

    private static bool GetRealCapsLockState()
    {
        return (GetKeyState(VK_CAPITAL) & 0x0001) != 0;
    }

    private void OnCapsLockKeyPressed()
    {
        if (_isExiting || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        Interlocked.Increment(ref _pendingHookUpdates);

        // Enviar a la cola del hilo de UI de forma asíncrona inmediata
        var op = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            try
            {
                if (_isExiting) return;

                _initialTestTimer?.Stop();

                // Al presionar la tecla física, el estado lógico se invierte
                bool newState = !_currentCapsState;
                _currentCapsState = newState;

                _overlayWindow?.ShowOsd(newState);
                _trayIconManager?.UpdateState(newState);
            }
            finally
            {
                Interlocked.Decrement(ref _pendingHookUpdates);
            }
        }));

        if (op.Status == DispatcherOperationStatus.Aborted)
        {
            Interlocked.Decrement(ref _pendingHookUpdates);
        }
    }

    private void OnWatchdogTick(object? sender, EventArgs e)
    {
        if (_isExiting) return;

        _watchdogTicks++;
        _keyboardHookService?.SyncStaleKeyDownState();

        // A. Verificar si el estado físico de la tecla cambió externamente (si no hay evento de hook en cola)
        if (Volatile.Read(ref _pendingHookUpdates) == 0)
        {
            bool realState = GetRealCapsLockState();
            if (realState != _currentCapsState)
            {
                _currentCapsState = realState;
                _overlayWindow?.ShowOsd(realState);
                _trayIconManager?.UpdateState(realState);

                // Si el cambio no vino del hook recientemente, reinstalar el hook por si Windows lo descartó
                if (_keyboardHookService is not null &&
                    (Environment.TickCount64 - _keyboardHookService.LastCapsHookTick) > 500)
                {
                    _keyboardHookService.EnsureHookAlive(forceReinstall: true);
                }
            }
        }

        // B. Cada 5 segundos (~50 ticks), asegurar que el hook siga activo
        if (_watchdogTicks >= 50)
        {
            _watchdogTicks = 0;
            _keyboardHookService?.EnsureHookAlive();
        }
    }

    private void OnManualTestRequested()
    {
        if (_isExiting) return;

        bool state = GetRealCapsLockState();
        _currentCapsState = state;
        _overlayWindow?.ShowOsd(state);
        _trayIconManager?.UpdateState(state);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLogger.Log($"App: Excepción no controlada en UI: {e.Exception}");
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        AppLogger.Log($"App: Excepción fatal de dominio: {e.ExceptionObject}");
    }

    private void OnExitRequested()
    {
        if (_isExiting) return;
        _isExiting = true;

        CleanupResources();
        _statusWindow?.Close();
        _overlayWindow?.Close();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _isExiting = true;
        CleanupResources();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _isExiting = true;
        CleanupResources();
        base.OnExit(e);
    }

    private void CleanupResources()
    {
        _initialTestTimer?.Stop();
        _watchdogTimer?.Stop();

        _wakeWaitRegistration?.Unregister(null);
        _wakeWaitRegistration = null;
        _wakeEvent?.Dispose();
        _wakeEvent = null;

        _keyboardHookService?.Dispose();
        _trayIconManager?.Dispose();

        if (_ownsMutex && _singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Ignorar si ya fue liberado
            }
            _ownsMutex = false;
        }

        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
    }
}
