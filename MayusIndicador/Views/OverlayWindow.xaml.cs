using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MayusIndicador.Views;

public partial class OverlayWindow : Window
{
    private DispatcherTimer? _hideTimer;
    private IntPtr _hwnd = IntPtr.Zero;

    private const double CardDipSize = 150.0;
    private const double ShadowMarginDip = 36.0;
    private const double WindowDipSize = CardDipSize + (ShadowMarginDip * 2.0);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const int MDT_EFFECTIVE_DPI = 0;

    private static readonly Geometry ClosedShackleGeometry = Geometry.Parse("M 21,43 V 26 A 17,17 0 0 1 55,26 V 43");
    private static readonly Geometry OpenShackleGeometry = Geometry.Parse("M 21,41 V 20 A 17,17 0 0 1 55,20 V 25");

    [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    public OverlayWindow()
    {
        InitializeComponent();
    }

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
    {
        return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));
    }

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
    {
        return IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;

        // Traspasable a clics, oculta de Alt+Tab y que NUNCA robe foco (NOACTIVATE)
        long style = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        style |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(style));

        _hideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(1150)
        };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            var fadeOut = new DoubleAnimation(Opacity, 0.0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };
            BeginAnimation(OpacityProperty, fadeOut);
        };

        PositionOnTargetScreen(showWindow: false);
    }

    private Screen? GetActiveScreen()
    {
        try
        {
            int currentPid = Environment.ProcessId;
            IntPtr fgHwnd = GetForegroundWindow();
            if (fgHwnd != IntPtr.Zero &&
                fgHwnd != _hwnd &&
                fgHwnd != GetDesktopWindow() &&
                fgHwnd != GetShellWindow() &&
                IsWindowVisible(fgHwnd) &&
                !IsIconic(fgHwnd))
            {
                _ = GetWindowThreadProcessId(fgHwnd, out uint fgPid);
                if (fgPid != currentPid)
                {
                    var screenFromWindow = Screen.FromHandle(fgHwnd);
                    if (screenFromWindow != null)
                    {
                        return screenFromWindow;
                    }
                }
            }

            if (GetCursorPos(out POINT pt))
            {
                var screenFromCursor = Screen.FromPoint(new System.Drawing.Point(pt.X, pt.Y));
                if (screenFromCursor != null)
                {
                    return screenFromCursor;
                }
            }
        }
        catch
        {
            // Silencioso
        }

        if (Screen.PrimaryScreen is not null)
        {
            return Screen.PrimaryScreen;
        }

        var screens = Screen.AllScreens;
        return screens.Length > 0 ? screens[0] : null;
    }

    private static (IntPtr MonitorHandle, double Scale) GetMonitorAndScale(Screen screen)
    {
        var bounds = screen.Bounds;
        var centerPt = new POINT
        {
            X = bounds.Left + (bounds.Width / 2),
            Y = bounds.Top + (bounds.Height / 2)
        };

        IntPtr monitor = MonitorFromPoint(centerPt, MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero)
        {
            try
            {
                if (GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
                {
                    return (monitor, dpiX / 96.0);
                }
            }
            catch
            {
                // Fallback a 96 DPI si shcore.dll no está disponible
            }
        }

        return (monitor, 1.0);
    }

    public string GetActiveMonitorSummary()
    {
        var screen = GetActiveScreen();
        if (screen is null)
        {
            return "Pantalla no disponible";
        }

        var (_, dpiScale) = GetMonitorAndScale(screen);
        double responsiveScale = GetResponsiveScale(screen.WorkingArea.Width, screen.WorkingArea.Height, dpiScale);
        string name = screen.DeviceName.Replace(@"\\.\", string.Empty, StringComparison.OrdinalIgnoreCase);
        int dpiPercent = (int)Math.Round(dpiScale * 100);

        return responsiveScale < 0.99
            ? $"{name} · {screen.Bounds.Width}×{screen.Bounds.Height} · {dpiPercent}% DPI (escala {responsiveScale:0.00}×)"
            : $"{name} · {screen.Bounds.Width}×{screen.Bounds.Height} · {dpiPercent}% DPI";
    }

    private static double GetResponsiveScale(int workAreaWidthPx, int workAreaHeightPx, double dpiScale)
    {
        double workDipW = workAreaWidthPx / dpiScale;
        double workDipH = workAreaHeightPx / dpiScale;
        double minDip = Math.Min(workDipW, workDipH);

        // En pantallas estándar (>= 680 DIP) mantiene 150x150 exactos; en laptops pequeñas/alta escala adapta proporcionalmente
        return minDip < 680.0 ? Math.Clamp(minDip / 680.0, 0.55, 1.0) : 1.0;
    }

    private void PositionOnTargetScreen(bool showWindow)
    {
        if (_hwnd == IntPtr.Zero) return;

        var targetScreen = GetActiveScreen();
        if (targetScreen is null) return;

        var workArea = targetScreen.WorkingArea;
        var (targetMonitor, dpiScale) = GetMonitorAndScale(targetScreen);
        double responsiveScale = GetResponsiveScale(workArea.Width, workArea.Height, dpiScale);

        double dipWindowSize = WindowDipSize * responsiveScale;
        double cardPhysSize = CardDipSize * responsiveScale * dpiScale;
        double marginPhys = ShadowMarginDip * responsiveScale * dpiScale;
        int windowPhysSize = (int)Math.Round(dipWindowSize * dpiScale);

        double cardLeft = workArea.Left + (workArea.Width - cardPhysSize) / 2.0;
        double cardTop = workArea.Top + (workArea.Height * 0.08);

        // Asegurar que la tarjeta nunca se recorte fuera del área de trabajo en ninguna resolución/orientación
        double maxCardLeft = Math.Max(workArea.Left, workArea.Right - cardPhysSize);
        double maxCardTop = Math.Max(workArea.Top, workArea.Bottom - cardPhysSize);
        cardLeft = Math.Clamp(cardLeft, workArea.Left, maxCardLeft);
        cardTop = Math.Clamp(cardTop, workArea.Top, maxCardTop);

        int physLeft = (int)Math.Round(cardLeft - marginPhys);
        int physTop = (int)Math.Round(cardTop - marginPhys);

        uint flags = SWP_NOACTIVATE | (showWindow ? SWP_SHOWWINDOW : 0u);

        IntPtr currentMonitor = MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST);
        if (targetMonitor != IntPtr.Zero && currentMonitor != IntPtr.Zero && currentMonitor != targetMonitor)
        {
            // Mover primero al monitor destino con SWP_NOSIZE para que WPF ajuste su DPI sin distorsión
            SetWindowPos(_hwnd, HWND_TOPMOST, physLeft, physTop, 0, 0, SWP_NOSIZE | flags);
        }

        if (Math.Abs(Width - dipWindowSize) > 0.5)
        {
            Width = dipWindowSize;
            Height = dipWindowSize;
        }

        SetWindowPos(_hwnd, HWND_TOPMOST, physLeft, physTop, windowPhysSize, windowPhysSize, flags);
    }

    public void ShowOsd(bool capsLockOn)
    {
        if (_hwnd == IntPtr.Zero)
        {
            new WindowInteropHelper(this).EnsureHandle();
        }

        // 1. Candado cerrado con 'A' mayúscula o candado abierto con 'a' minúscula
        if (capsLockOn)
        {
            CapsLetterText.Text = "A";
            CapsLetterText.FontSize = 38;
            LockShackle.Data = ClosedShackleGeometry;
        }
        else
        {
            CapsLetterText.Text = "a";
            CapsLetterText.FontSize = 34;
            LockShackle.Data = OpenShackleGeometry;
        }

        // 2. Detener temporizadores y animaciones anteriores preservando opacidad actual
        double startOpacity = Opacity;
        _hideTimer?.Stop();
        BeginAnimation(OpacityProperty, null);
        Opacity = startOpacity;

        // 3. Posicionar en la pantalla activa (con escala DPI exacta) y asegurar TopMost sin robar foco
        PositionOnTargetScreen(showWindow: true);

        // 4. Iniciar animación de aparición limpia desde la opacidad actual (evita parpadeo en pulsaciones rápidas)
        double remaining = Math.Clamp(1.0 - startOpacity, 0.0, 1.0);
        double durationMs = Math.Max(30.0, 120.0 * remaining);
        var fadeIn = new DoubleAnimation(startOpacity, 1.0, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(OpacityProperty, fadeIn);

        _hideTimer?.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _hideTimer?.Stop();
        base.OnClosed(e);
    }
}
