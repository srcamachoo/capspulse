using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MayusIndicador.Helpers;

namespace MayusIndicador.Services;

/// <summary>
/// Administra el icono de la bandeja del sistema, su menú contextual y avisos amigables al usuario.
/// </summary>
public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _contextMenu;
    private bool _disposed;

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    public TrayIconManager(
        bool initialCapsState,
        Action onShowStatusRequested,
        Action onTestRequested,
        Action onExitRequested)
    {
        _notifyIcon = new NotifyIcon
        {
            Icon = CreateStatusIcon(initialCapsState),
            Text = GetTooltipText(initialCapsState),
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => onTestRequested();
        _notifyIcon.BalloonTipClicked += (_, _) => onShowStatusRequested();

        _contextMenu = new ContextMenuStrip();

        var statusItem = new ToolStripMenuItem("Estado y ayuda...")
        {
            Font = new Font(_contextMenu.Font, FontStyle.Bold)
        };
        statusItem.Click += (_, _) => onShowStatusRequested();

        var testItem = new ToolStripMenuItem("Probar indicador en pantalla activa");
        testItem.Click += (_, _) => onTestRequested();

        var separator = new ToolStripSeparator();

        var exitItem = new ToolStripMenuItem("Salir");
        exitItem.Click += (_, _) => onExitRequested();

        _contextMenu.Items.Add(statusItem);
        _contextMenu.Items.Add(testItem);
        _contextMenu.Items.Add(separator);
        _contextMenu.Items.Add(exitItem);

        _notifyIcon.ContextMenuStrip = _contextMenu;
    }

    public void ShowInfoBalloon(string title, string message, int timeoutMs = 4500)
    {
        if (_disposed) return;

        try
        {
            _notifyIcon.ShowBalloonTip(timeoutMs, title, message, ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"TrayIconManager: No se pudo mostrar notificación de bandeja: {ex.Message}");
        }
    }

    public void UpdateState(bool isCapsLockOn)
    {
        if (_disposed) return;

        try
        {
            var oldIcon = _notifyIcon.Icon;
            _notifyIcon.Icon = CreateStatusIcon(isCapsLockOn);
            _notifyIcon.Text = GetTooltipText(isCapsLockOn);
            oldIcon?.Dispose();
        }
        catch
        {
            // Silencioso
        }
    }

    private static string GetTooltipText(bool isCapsLockOn)
    {
        return $"CapsPulse · {(isCapsLockOn ? "ACTIVADO (MAYÚS)" : "DESACTIVADO (minús)")}";
    }

    private static Icon CreateStatusIcon(bool isCapsOn)
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        // Fondo blanco redondeado para contraste universal (modo claro u oscuro de Windows)
        using (var bgPath = CreateRoundedRectanglePath(new RectangleF(0.5f, 0.5f, 31f, 31f), 6f))
        {
            using var brushBg = new SolidBrush(Color.White);
            graphics.FillPath(brushBg, bgPath);

            using var penBg = new Pen(Color.FromArgb(215, 215, 220), 1f);
            graphics.DrawPath(penBg, bgPath);
        }

        using (var penLock = new Pen(Color.FromArgb(24, 24, 27), 2f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        })
        {
            // Arco del candado simétrico (cerrado o abierto)
            using (var shacklePath = new GraphicsPath())
            {
                if (isCapsOn)
                {
                    // Candado cerrado
                    shacklePath.AddLine(12f, 15f, 12f, 10f);
                    shacklePath.AddArc(12f, 6f, 8f, 8f, 180f, 180f);
                    shacklePath.AddLine(20f, 10f, 20f, 15f);
                }
                else
                {
                    // Candado abierto (arco levantado y desenganchado a la derecha)
                    shacklePath.AddLine(12f, 14f, 12f, 8.5f);
                    shacklePath.AddArc(12f, 4.5f, 8f, 8f, 180f, 180f);
                    shacklePath.AddLine(20f, 8.5f, 20f, 10f);
                }

                graphics.DrawPath(penLock, shacklePath);
            }

            // Cuerpo del candado más cuadrado (16x15 simétrico)
            using (var bodyPath = CreateRoundedRectanglePath(new RectangleF(8f, 13.5f, 16f, 15f), 2f))
            {
                using var brushBody = new SolidBrush(Color.White);
                graphics.FillPath(brushBody, bodyPath);
                graphics.DrawPath(penLock, bodyPath);
            }
        }

        // Letra A (mayúscula) o a (minúscula) dentro del candado
        string letter = isCapsOn ? "A" : "a";
        using var font = new Font("Segoe UI", isCapsOn ? 9f : 8.5f, FontStyle.Bold, GraphicsUnit.Point);
        using var brushText = new SolidBrush(Color.FromArgb(24, 24, 27));
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };

        var textRect = new RectangleF(8f, isCapsOn ? 14f : 13.5f, 16f, 15f);
        graphics.DrawString(letter, font, brushText, textRect, sf);

        IntPtr hIcon = bitmap.GetHicon();
        try
        {
            using var icon = Icon.FromHandle(hIcon);
            return (Icon)icon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRectanglePath(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float diameter = radius * 2f;
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180f, 90f);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270f, 90f);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0f, 90f);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _notifyIcon.Visible = false;
            _notifyIcon.Icon?.Dispose();
            _notifyIcon.Dispose();
            _contextMenu.Dispose();
        }
    }
}
