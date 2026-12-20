using System;
using System.Runtime.InteropServices;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace FloatKey;

/// <summary>Notification-area icon with Open config / Reload config / Exit.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private Drawing.Icon? _drawnIcon;
    private IntPtr _hicon;

    public TrayIcon(Action openSettings, Action openConfig, Action reloadConfig, Action exit)
    {
        _menu = new Forms.ContextMenuStrip();
        _menu.Items.Add("Settings", null, (_, _) => openSettings());
        _menu.Items.Add("Open config", null, (_, _) => openConfig());
        _menu.Items.Add("Reload config", null, (_, _) => reloadConfig());
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("Exit", null, (_, _) => exit());

        _icon = new Forms.NotifyIcon
        {
            Text = "FloatKey",
            ContextMenuStrip = _menu,
        };
        _icon.DoubleClick += (_, _) => openSettings();
        RefreshIcon();
        _icon.Visible = true;
    }

    /// <summary>Redraws the icon from the current theme resources.</summary>
    public void RefreshIcon()
    {
        int size = Math.Max(16, Forms.SystemInformation.SmallIconSize.Width);
        Drawing.Icon? old = _drawnIcon;
        IntPtr oldHandle = _hicon;
        try
        {
            byte[] px = IconRenderer.RenderBgra(size);
            using var bmp = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Drawing.Rectangle(0, 0, size, size),
                Drawing.Imaging.ImageLockMode.WriteOnly, Drawing.Imaging.PixelFormat.Format32bppArgb);
            for (int y = 0; y < size; y++)
                Marshal.Copy(px, y * size * 4, data.Scan0 + y * data.Stride, size * 4);
            bmp.UnlockBits(data);

            _hicon = bmp.GetHicon();
            _drawnIcon = Drawing.Icon.FromHandle(_hicon);
            _icon.Icon = _drawnIcon;
        }
        catch (Exception)
        {
            _icon.Icon = Drawing.SystemIcons.Application;
            _drawnIcon = null;
            _hicon = IntPtr.Zero;
        }
        old?.Dispose();
        if (oldHandle != IntPtr.Zero) NativeMethods.DestroyIcon(oldHandle);
    }

    public void ShowMessage(string text, bool isError)
    {
        if (string.IsNullOrEmpty(text)) return;
        // Balloon text is limited to 255 characters.
        if (text.Length > 250) text = text[..250] + "…";
        _icon.ShowBalloonTip(4000, "FloatKey", text, isError ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _drawnIcon?.Dispose();
        if (_hicon != IntPtr.Zero) NativeMethods.DestroyIcon(_hicon);
        _hicon = IntPtr.Zero;
    }
}
