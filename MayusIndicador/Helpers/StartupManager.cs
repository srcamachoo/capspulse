using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace MayusIndicador.Helpers;

/// <summary>
/// Gestiona el inicio automático de la aplicación con Windows:
/// - En Microsoft Store (MSIX), usa Windows.ApplicationModel.StartupTask (Enabled="true" en el manifiesto).
/// - En versión portable sin empaquetar, registra el arranque automático en el primer inicio respetando si el usuario lo desactiva en Windows.
/// </summary>
public static class StartupManager
{
    private const string RegistryKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string AppName = "MayusIndicador";
    private const string LauncherScriptName = "Iniciar-Indicador.vbs";
    private const string StartupTaskId = "MayusIndicadorStartup";
    private const int AppModelErrorNoPackage = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, IntPtr packageFullName);

    private static readonly Lazy<bool> _isPackaged = new(DetectIsPackaged);

    public static bool IsPackaged => _isPackaged.Value;

    private static bool DetectIsPackaged()
    {
        try
        {
            int length = 0;
            int result = GetCurrentPackageFullName(ref length, IntPtr.Zero);
            return result != AppModelErrorNoPackage;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// En versión portable, activa el arranque automático una sola vez en el primer inicio (sin forzarlo si el usuario luego lo desactiva).
    /// En MSIX, el manifiesto (Enabled="true") ya lo gestiona de forma nativa al primer inicio.
    /// </summary>
    public static void EnsureDefaultEnabledOnFirstRun()
    {
        if (IsPackaged) return;

        try
        {
            if (!AppLogger.TryConsumeStartupInitFlag())
            {
                return;
            }

            if (!IsDisabledInStartupApproved() && !IsUnpackagedStartupEnabled())
            {
                EnableUnpackaged();
            }
        }
        catch (Exception ex)
        {
            AppLogger.Log($"StartupManager: No se pudo activar inicio automático predeterminado: {ex.Message}");
        }
    }

    /// <summary>
    /// Obtiene el estado legible actual del inicio automático con Windows.
    /// </summary>
    public static (bool IsActive, string StatusText) GetStatusSummary()
    {
        if (IsPackaged)
        {
            return GetPackagedStatusSummary();
        }

        if (IsUnpackagedStartupEnabled())
        {
            return (true, "Activado automáticamente");
        }

        return IsDisabledInStartupApproved()
            ? (false, "Desactivado por el usuario en Windows")
            : (false, "Desactivado");
    }

    public static void OpenWindowsStartupSettings()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "ms-settings:startupapps",
            UseShellExecute = true
        });
    }

    private static (bool IsActive, string StatusText) GetPackagedStatusSummary()
    {
        try
        {
            var state = Task.Run(async () =>
            {
                var task = await StartupTask.GetAsync(StartupTaskId).AsTask().ConfigureAwait(false);
                return task.State;
            }).GetAwaiter().GetResult();

            return state switch
            {
                StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy => (true, "Activado automáticamente"),
                StartupTaskState.DisabledByUser => (false, "Desactivado por el usuario en Windows"),
                StartupTaskState.DisabledByPolicy => (false, "Deshabilitado por directiva del sistema"),
                _ => (false, "Desactivado")
            };
        }
        catch (Exception ex)
        {
            AppLogger.Log($"StartupManager: Error consultando StartupTask MSIX: {ex.Message}");
            return (false, "No disponible");
        }
    }

    private static bool IsDisabledInStartupApproved()
    {
        using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedKeyPath, false);
        if (approvedKey?.GetValue(AppName) is byte[] state && state.Length > 0)
        {
            return (state[0] & 0x01) != 0;
        }

        return false;
    }

    private static bool IsUnpackagedStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, false);
        if (key?.GetValue(AppName) is not string value || string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string? targetPath = ExtractTargetPath(value);
        if (!string.IsNullOrEmpty(targetPath) && !File.Exists(targetPath))
        {
            return false;
        }

        return !IsDisabledInStartupApproved();
    }

    private static void EnableUnpackaged()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RegistryKeyPath, true)
            ?? throw new InvalidOperationException("No se pudo abrir la clave de inicio de Windows en el Registro.");

        string command = GetStartupCommandLine();
        key.SetValue(AppName, command);

        using var approvedKey = Registry.CurrentUser.CreateSubKey(StartupApprovedKeyPath, true);
        approvedKey?.SetValue(AppName, new byte[] { 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, RegistryValueKind.Binary);
    }

    public static string GetStartupCommandLine()
    {
        string? vbsPath = FindLauncherScriptForWorkspaceBuild();
        if (vbsPath is not null)
        {
            return $"wscript.exe \"{vbsPath}\"";
        }

        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) &&
            !Path.GetFileName(processPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return $"\"{processPath}\"";
        }

        string fallbackExe = Path.Combine(AppContext.BaseDirectory, "MayusIndicador.exe");
        return $"\"{fallbackExe}\"";
    }

    private static string? FindLauncherScriptForWorkspaceBuild()
    {
        string baseDir = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string localCandidate = Path.Combine(baseDir, LauncherScriptName);
        if (File.Exists(localCandidate))
        {
            return localCandidate;
        }

        string folderName = Path.GetFileName(baseDir);
        bool isWorkspaceOutput = folderName.Equals("publish", StringComparison.OrdinalIgnoreCase) ||
                                 baseDir.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
        if (!isWorkspaceOutput)
        {
            return null;
        }

        var dir = new DirectoryInfo(baseDir).Parent;
        for (int i = 0; i < 4 && dir is not null; i++, dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, LauncherScriptName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? ExtractTargetPath(string command)
    {
        string trimmed = command.Trim();
        int firstQuote = trimmed.IndexOf('"');
        if (firstQuote >= 0)
        {
            int secondQuote = trimmed.IndexOf('"', firstQuote + 1);
            if (secondQuote > firstQuote + 1)
            {
                string quoted = trimmed.Substring(firstQuote + 1, secondQuote - firstQuote - 1);
                if (File.Exists(quoted) || quoted.EndsWith(".vbs", StringComparison.OrdinalIgnoreCase) || quoted.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return quoted;
                }
            }
        }

        if (trimmed.StartsWith("wscript.exe ", StringComparison.OrdinalIgnoreCase))
        {
            string remainder = trimmed.Substring("wscript.exe ".Length).Trim();
            if (!string.IsNullOrEmpty(remainder))
            {
                return remainder;
            }
        }

        return File.Exists(trimmed) ? trimmed : null;
    }
}
