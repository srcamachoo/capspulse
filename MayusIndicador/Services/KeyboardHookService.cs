using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using MayusIndicador.Helpers;
using Microsoft.Win32;

namespace MayusIndicador.Services;

/// <summary>
/// Proporciona detección global de la tecla Bloq Mayús mediante el gancho WH_KEYBOARD_LL.
/// Optimizado para latencia ultrabaja (0 ms) sin I/O ni asignaciones en el callback normal,
/// garantizando que Windows nunca descarte el hook por tiempo de espera.
/// </summary>
public sealed class KeyboardHookService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const uint VK_CONTROL = 0x11;
    private const uint VK_MENU = 0x12;
    private const uint VK_CAPITAL = 0x14;
    private const uint VK_LWIN = 0x5B;
    private const uint VK_RWIN = 0x5C;
    private const uint LLKHF_ALTDOWN = 0x20;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    // Referencia estática e inmutable al delegado para que el GC JAMÁS lo recolecte
    private static readonly LowLevelKeyboardProc _hookProc = HookCallback;
    private static KeyboardHookService? _instance;

    private readonly Dispatcher _dispatcher;
    private IntPtr _hookId = IntPtr.Zero;
    private volatile bool _disposed;
    private volatile bool _isCapsKeyDown;
    private long _lastCapsHookTick;

    public event Action? CapsLockPressed;

    public long LastCapsHookTick => Volatile.Read(ref _lastCapsHookTick);

    public bool IsHookActive => !_disposed && _hookId != IntPtr.Zero;

    public int LastHookErrorCode { get; private set; }

    public KeyboardHookService()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _instance = this;
        InstallHookOnDispatcher();

        // Autoreparación al suspender/reanudar o bloquear/desbloquear la sesión de Windows
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public void InstallHook()
    {
        if (_disposed) return;
        RunOnDispatcher(InstallHookOnDispatcher);
    }

    private void InstallHookOnDispatcher()
    {
        if (_disposed) return;

        try
        {
            _isCapsKeyDown = false;

            if (_hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }

            // Para WH_KEYBOARD_LL global en .NET, hMod debe ser IntPtr.Zero y dwThreadId = 0
            _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, IntPtr.Zero, 0);
            if (_hookId == IntPtr.Zero)
            {
                LastHookErrorCode = Marshal.GetLastWin32Error();
                AppLogger.Log($"KeyboardHookService: SetWindowsHookEx falló con error Win32 {LastHookErrorCode}.");
            }
            else
            {
                LastHookErrorCode = 0;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Log($"KeyboardHookService: Error al instalar hook: {ex.Message}");
        }
    }

    public void EnsureHookAlive(bool forceReinstall = false)
    {
        if (_disposed) return;
        if (forceReinstall || _hookId == IntPtr.Zero)
        {
            InstallHook();
        }
    }

    public void SyncStaleKeyDownState()
    {
        if (_disposed) return;
        if (_isCapsKeyDown && !IsKeyDown((int)VK_CAPITAL))
        {
            _isCapsKeyDown = false;
        }
    }

    private void RunOnDispatcher(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            _isCapsKeyDown = false;
        }
        else if (e.Mode == PowerModes.Resume)
        {
            _isCapsKeyDown = false;
            InstallHook();
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _isCapsKeyDown = false;
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.SessionLogon)
        {
            _isCapsKeyDown = false;
            InstallHook();
        }
    }

    private static bool IsKeyDown(int vKey)
    {
        return (GetAsyncKeyState(vKey) & 0x8000) != 0;
    }

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _instance is { _disposed: false } instance)
        {
            int msg = unchecked((int)wParam.ToInt64());
            if (msg == WM_KEYDOWN || msg == WM_KEYUP || msg == WM_SYSKEYDOWN || msg == WM_SYSKEYUP)
            {
                uint vkCode = unchecked((uint)Marshal.ReadInt32(lParam));
                if (vkCode == VK_CAPITAL)
                {
                    if (msg == WM_KEYDOWN)
                    {
                        uint flags = unchecked((uint)Marshal.ReadInt32(lParam, 8));
                        bool altDown = (flags & LLKHF_ALTDOWN) != 0 || IsKeyDown((int)VK_MENU);
                        bool ctrlDown = IsKeyDown((int)VK_CONTROL);
                        bool winDown = IsKeyDown((int)VK_LWIN) || IsKeyDown((int)VK_RWIN);

                        if (!altDown && !ctrlDown && !winDown && !instance._isCapsKeyDown)
                        {
                            instance._isCapsKeyDown = true;
                            Volatile.Write(ref instance._lastCapsHookTick, Environment.TickCount64);
                            instance.CapsLockPressed?.Invoke();
                        }
                    }
                    else if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
                    {
                        instance._isCapsKeyDown = false;
                    }
                }
            }
        }

        IntPtr currentHook = _instance?._hookId ?? IntPtr.Zero;
        return CallNextHookEx(currentHook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;

            void Unhook()
            {
                if (_hookId != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookId);
                    _hookId = IntPtr.Zero;
                }
            }

            if (_dispatcher.CheckAccess())
            {
                Unhook();
            }
            else if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
            {
                _dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)Unhook);
            }

            if (_instance == this)
            {
                _instance = null;
            }
        }
    }
}
