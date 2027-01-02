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



    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window,uint message,IntPtr param,
        IntPtr data,uint flags,uint timeout,out IntPtr result);

    internal static IntPtr Find(Screen screen)
    {
        IntPtr h = IntPtr.Zero;
        string name = screen.Primary ? "Shell_TrayWnd" : "Shell_SecondaryTrayWnd";
        while ((h = FindWindowEx(IntPtr.Zero,h,name,null)) != IntPtr.Zero)
            if (Screen.FromHandle(h).DeviceName == screen.DeviceName) return h;
        return IntPtr.Zero;
    }

    const string Owner = "UltraSplit.HiddenTaskbar.Owner";
    internal static void SetShellVisibility(Screen screen,bool show,int pid)
    {
        IntPtr shell=Find(screen);
        if (shell==IntPtr.Zero) return;
        if (show)
        {
            if (Desktop.GetProp(shell,Owner)==new IntPtr(pid))
            {
                Desktop.ShowWindow(shell,8);
                Desktop.RemoveProp(shell,Owner);
            }
        }
        else if (IsWindowVisible(shell) && Desktop.SetProp(shell,Owner,new IntPtr(pid)))
            Desktop.ShowWindow(shell,0);
    }

    internal static void Restore(int pid)
    {
        foreach (var screen in Screen.AllScreens) SetShellVisibility(screen,true,pid);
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
