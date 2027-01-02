using System;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class ShellBars
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr previous, string name, string caption);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, int level);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr order, int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window,uint message,IntPtr param,
        IntPtr data,uint flags,uint timeout,out IntPtr result);

    internal static IntPtr Find(Screen screen)
    {
        IntPtr h = IntPtr.Zero;
        string name = screen.Primary ? "Shell_TrayWnd" : "Shell_SecondaryTrayWnd";
        while ((h = FindWindowEx(IntPtr.Zero,h,name,null)) != IntPtr.Zero)
            if (IsWindowVisible(h) && Screen.FromHandle(h).DeviceName == screen.DeviceName) return h;
        return IntPtr.Zero;
    }

    internal static int TrayStart(IntPtr shell, Rectangle row, int fallback)
    {
        Desktop.Rect bounds;
        IntPtr tray = FindWindowEx(shell,IntPtr.Zero,"TrayNotifyWnd",null);
        if (tray!=IntPtr.Zero && Desktop.GetWindowRect(tray,out bounds) && bounds.Left>row.Left && bounds.Left<row.Right)
            return bounds.Left;
        return row.Right-fallback;
    }

    internal static void KeepAboveShell(Form bar,IntPtr shell)
    {
        if (shell==IntPtr.Zero || !bar.Visible) return;
        Point sample = new Point(bar.Left+bar.Width/2,bar.Top+bar.Height/2);
        if (GetAncestor(WindowFromPoint(sample),2)==shell)
            SetWindowPos(bar.Handle,new IntPtr(-1),0,0,0,0,0x13);
    }

    internal static Bitmap AppIcon(IntPtr window,uint pid)
    {
        IntPtr icon;
        if (SendMessageTimeout(window,0x7f,new IntPtr(1),IntPtr.Zero,2,50,out icon)!=IntPtr.Zero && icon!=IntPtr.Zero)
            return Icon.FromHandle(icon).ToBitmap();
        try
        {
            using (var process=Process.GetProcessById((int)pid))
            using (var fileIcon=Icon.ExtractAssociatedIcon(process.MainModule.FileName))
                if (fileIcon!=null) return fileIcon.ToBitmap();
        }
        catch (System.ComponentModel.Win32Exception) {}
        catch (InvalidOperationException) {}
        catch (ArgumentException) {}
        return SystemIcons.Application.ToBitmap();
    }
}
