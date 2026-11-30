using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MayusIndicador.Helpers;

namespace MayusIndicador.Views;

/// <summary>
/// Ventana informativa con el estado en vivo, guía rápida y acceso a la configuración de inicio de Windows.
/// </summary>
public partial class StatusWindow : Window
{
    private readonly Func<bool> _getCapsState;
    private readonly Func<(bool IsActive, int ErrorCode)> _getHookHealth;
    private readonly Func<string> _getMonitorSummary;
    private readonly Action _onTestRequested;
    private readonly DispatcherTimer _refreshTimer;

    private static readonly SolidColorBrush ActiveBadgeBg = new(System.Windows.Media.Color.FromRgb(24, 24, 27));
    private static readonly SolidColorBrush ActiveBadgeFg = new(System.Windows.Media.Color.FromRgb(255, 255, 255));
    private static readonly SolidColorBrush InactiveBadgeBg = new(System.Windows.Media.Color.FromRgb(244, 244, 245));
    private static readonly SolidColorBrush InactiveBadgeFg = new(System.Windows.Media.Color.FromRgb(24, 24, 27));
    private static readonly SolidColorBrush HealthyBrush = new(System.Windows.Media.Color.FromRgb(21, 128, 61));
    private static readonly SolidColorBrush WarningBrush = new(System.Windows.Media.Color.FromRgb(180, 83, 9));
    private static readonly SolidColorBrush MutedBrush = new(System.Windows.Media.Color.FromRgb(82, 82, 91));

    public StatusWindow(
        Func<bool> getCapsState,
        Func<(bool IsActive, int ErrorCode)> getHookHealth,
        Func<string> getMonitorSummary,
        Action onTestRequested)
    {
        InitializeComponent();

        _getCapsState = getCapsState;
        _getHookHealth = getHookHealth;
        _getMonitorSummary = getMonitorSummary;
        _onTestRequested = onTestRequested;

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version is not null ? $"v{version.Major}.{version.Minor}.{version.Build}" : "v1.1.0";

        if (StartupManager.IsPackaged)
        {
            PathInfoText.Text = "Instalación: Paquete de Microsoft Store (MSIX)";
        }
        else
        {
            string exePath = Environment.ProcessPath ?? AppContext.BaseDirectory;
            PathInfoText.Text = $"Ubicación actual: {exePath}";
        }

        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _refreshTimer.Tick += (_, _) => RefreshState();
        _refreshTimer.Start();

        RefreshState();
    }

    public void RefreshState()
    {
        bool capsOn = _getCapsState();
        if (capsOn)
        {
            CapsBadge.Background = ActiveBadgeBg;
            CapsStateText.Foreground = ActiveBadgeFg;
            CapsStateText.Text = "ACTIVADO (MAYÚS)";
        }
        else
        {
            CapsBadge.Background = InactiveBadgeBg;
            CapsStateText.Foreground = InactiveBadgeFg;
            CapsStateText.Text = "DESACTIVADO (minús)";
        }

        var (isActive, errCode) = _getHookHealth();
        if (isActive)
        {
            HookStateText.Foreground = HealthyBrush;
            HookStateText.Text = "Activo (respuesta instantánea)";
        }
        else
        {
            HookStateText.Foreground = WarningBrush;
            HookStateText.Text = errCode != 0
                ? $"Reintentando conexión (código Win32: {errCode})"
                : "Modo respaldo (sincronización cada 100 ms)";
        }

        MonitorText.Text = _getMonitorSummary();

        var (startupActive, startupText) = SafeGetStartupStatus();
        StartupStateText.Foreground = startupActive ? HealthyBrush : MutedBrush;
        StartupStateText.Text = startupText;
    }

    private void OnOpenWindowsStartupSettingsClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            StartupManager.OpenWindowsStartupSettings();
        }
        catch (Exception ex)
        {
            AppLogger.Log($"StatusWindow: No se pudo abrir Configuración de inicio: {ex.Message}");
            System.Windows.MessageBox.Show(
                this,
                "Puedes administrar el inicio automático en Configuración de Windows → Aplicaciones → Inicio.",
                "CapsPulse",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void OnTestClicked(object sender, RoutedEventArgs e)
    {
        _onTestRequested();
    }

    private void OnOpenDiagnosticsClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppLogger.AppDataDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = AppLogger.AppDataDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppLogger.Log($"StatusWindow: No se pudo abrir la carpeta de diagnóstico: {ex.Message}");
            System.Windows.MessageBox.Show(
                this,
                $"Carpeta de diagnóstico:\n{AppLogger.AppDataDirectory}",
                "CapsPulse",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _refreshTimer.Stop();
        base.OnClosed(e);
    }

    private static (bool IsActive, string StatusText) SafeGetStartupStatus()
    {
        try { return StartupManager.GetStatusSummary(); }
        catch { return (false, "No disponible"); }
    }
}
