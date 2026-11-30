using System;
using System.IO;

namespace MayusIndicador.Helpers;

/// <summary>
/// Administra el registro de diagnósticos locales y rutas de datos de usuario con rotación automática.
/// </summary>
public static class AppLogger
{
    private const long MaxLogBytes = 256 * 1024;
    private static readonly object _lock = new();

    public static string AppDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MayusIndicador");

    public static string LogFilePath { get; } = Path.Combine(AppDataDirectory, "diagnostico.log");

    private static string OldLogFilePath { get; } = Path.Combine(AppDataDirectory, "diagnostico.old.log");

    private static string WelcomeMarkerPath { get; } = Path.Combine(AppDataDirectory, ".welcome_shown");

    private static string StartupInitMarkerPath { get; } = Path.Combine(AppDataDirectory, ".startup_initialized");

    public static void Log(string message)
    {
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(AppDataDirectory);

                if (File.Exists(LogFilePath) && new FileInfo(LogFilePath).Length >= MaxLogBytes)
                {
                    File.Move(LogFilePath, OldLogFilePath, overwrite: true);
                }

                File.AppendAllText(LogFilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}");
            }
            catch
            {
                // Ignorar fallos de escritura de log para no afectar la estabilidad de la app
            }
        }
    }

    public static bool TryConsumeFirstRunFlag()
    {
        try
        {
            Directory.CreateDirectory(AppDataDirectory);
            if (File.Exists(WelcomeMarkerPath))
            {
                return false;
            }

            File.WriteAllText(WelcomeMarkerPath, DateTime.UtcNow.ToString("O"));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryConsumeStartupInitFlag()
    {
        try
        {
            Directory.CreateDirectory(AppDataDirectory);
            if (File.Exists(StartupInitMarkerPath))
            {
                return false;
            }

            File.WriteAllText(StartupInitMarkerPath, DateTime.UtcNow.ToString("O"));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
