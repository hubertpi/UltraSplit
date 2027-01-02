using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class Desktop
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
        public Rectangle Bounds { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
    }

    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern bool SetProp(IntPtr window, string name, IntPtr value);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern IntPtr GetProp(IntPtr window, string name);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern IntPtr RemoveProp(IntPtr window, string name);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetStyle(IntPtr window, int index);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attr, out Rect rect, int size);
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window, int id);

    internal static bool Eligible(IntPtr window)
    {
        const int frameAndCaption = 0x00C40000;
        return window != IntPtr.Zero && !IsIconic(window) &&
            (GetStyle(window, -16) & frameAndCaption) == frameAndCaption &&
            (GetStyle(window, -20) & 0x80) == 0 && Screen.FromHandle(window).Primary;
    }

    internal static Rectangle Half(Rectangle area, bool right)
    {
        int middle = area.Left + area.Width / 2;
        return Rectangle.FromLTRB(right ? middle : area.Left, area.Top,
            right ? area.Right : middle, area.Bottom);
    }

    internal static bool Move(IntPtr window, Rectangle bounds)
    {
        return SetWindowPos(window, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x14);
    }

    internal static bool Snap(IntPtr window, bool right, Rectangle area, out Rectangle original)
    {
        original = Rectangle.Empty;
        if (!Eligible(window)) return false;
        bool maximized = IsZoomed(window);
        if (maximized) ShowWindow(window, 9);
        Rect outer, frame;
        if (!IsZoomed(window) && GetWindowRect(window, out outer))
        {
            original = outer.Bounds;
            Rectangle zone = Half(area, right);
            if (right) zone.Height -= WindowBar.PrimaryHeight;
            // Windows includes invisible resize borders in GetWindowRect.
            if (DwmGetWindowAttribute(window, 9, out frame, Marshal.SizeOf(typeof(Rect))) == 0)
                zone = Rectangle.FromLTRB(zone.Left + outer.Left - frame.Left, zone.Top + outer.Top - frame.Top,
                    zone.Right + outer.Right - frame.Right, zone.Bottom + outer.Bottom - frame.Bottom);
            if (Move(window, zone)) return true;
        }
        if (maximized) ShowWindow(window, 3);
        return false;
    }
}

internal sealed class SplitController : NativeWindow, IDisposable
{
    readonly WindowDesktop desktop;
    sealed class Placement
    {
        internal bool Right;
        internal Rectangle Applied, WorkArea;
        internal int BarHeight;
    }
    readonly Dictionary<IntPtr, Placement> placed = new Dictionary<IntPtr, Placement>();
    readonly Dictionary<IntPtr, Rectangle> restore = new Dictionary<IntPtr, Rectangle>();
    readonly string marker = "UltraSplit." + Guid.NewGuid().ToString("N");
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ToolStripMenuItem automatic;
    IntPtr previous;
    bool wasMaximized;
    Rectangle previousBounds;
    int ticks;

    internal SplitController() : this(new WindowDesktop()) {}
    internal SplitController(WindowDesktop windowDesktop)
    {
        CreateHandle(new CreateParams());
        desktop = windowDesktop;
        desktop.SavedHalf = delegate(IntPtr h) { Placement p; return placed.TryGetValue(h,out p) ? (p.Right ? "R" : "L") : ""; };
        desktop.RestoreHalf = delegate(IntPtr h, bool right) { Place(h,right); };
        automatic = new ToolStripMenuItem("Split when maximizing") { CheckOnClick = true, Checked = true };
        menu.Items.Add(automatic);
        menu.Items.Add(new ToolStripSeparator());
        string[] hints = { "Left half", "Right half", "Restore size" };
        Keys[] keys = { Keys.Left, Keys.Right, Keys.Down };
        for (int i = 0; i < keys.Length; i++)
        {
            bool registered = Desktop.RegisterHotKey(Handle, i + 1, 0x4003, (uint)keys[i]);
            string status = registered ? "" : " (shortcut unavailable)";
            menu.Items.Add(hints[i] + "    Ctrl+Alt+" + keys[i] + status).Enabled = false;
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit UltraSplit", null, delegate { Application.ExitThread(); });
        tray.Icon = SystemIcons.Application;
        tray.Text = "UltraSplit";
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        timer.Interval = 100;
        timer.Tick += Observe;
        timer.Start();
    }

    void Place(IntPtr window, bool right, Rectangle? beforeMaximize = null, Rectangle? workArea = null)
    {
        Rectangle original;
        Rectangle area = workArea ?? Screen.PrimaryScreen.WorkingArea;
        if (!Desktop.Snap(window, right, area, out original)) return;
        if (Desktop.GetProp(window, marker) == IntPtr.Zero && Desktop.SetProp(window, marker, new IntPtr(1)))
            restore[window] = beforeMaximize ?? original;
        Desktop.Rect applied;
        if (Desktop.GetWindowRect(window, out applied))
            placed[window] = new Placement { Right=right, Applied=applied.Bounds,
                WorkArea=area, BarHeight=WindowBar.PrimaryHeight };
    }

    internal void UpdatePlacements(Rectangle area)
    {
        foreach (var window in placed.Keys.ToArray())
        {
            var saved = placed[window];
            if (Desktop.IsIconic(window)) continue;
            Desktop.Rect current;
            if (Desktop.GetProp(window,marker)==IntPtr.Zero || !Desktop.Eligible(window) ||
                Desktop.IsZoomed(window) || !Desktop.GetWindowRect(window,out current))
            {
                placed.Remove(window);
                continue;
            }
            if (saved.WorkArea != area || saved.BarHeight != WindowBar.PrimaryHeight)
                Place(window,saved.Right,null,area);
            else if (current.Bounds != saved.Applied)
                placed.Remove(window);
        }
    }
    void Observe(object sender, EventArgs args)
    {
        if (++ticks % 8 == 0)
        {
            UpdatePlacements(Screen.PrimaryScreen.WorkingArea);
            desktop.Refresh();
        }
        if (ticks == 96)
        {
            ticks = 0;
            foreach (IntPtr handle in new List<IntPtr>(restore.Keys))
                if (Desktop.GetProp(handle, marker) == IntPtr.Zero) restore.Remove(handle);
        }
        ObserveWindow(Desktop.GetForegroundWindow());
    }

    internal void ObserveWindow(IntPtr window)
    {
        if (!Desktop.Eligible(window)) { previous = IntPtr.Zero; return; }
        bool zoomed = Desktop.IsZoomed(window);
        if (automatic.Checked && window == previous && zoomed && !wasMaximized &&
            Desktop.GetAsyncKeyState((int)Keys.ShiftKey) >= 0)
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Place(window, previousBounds.Left + previousBounds.Width / 2 >= area.Left + area.Width / 2, previousBounds);
        }
        Desktop.Rect current;
        previous = Desktop.GetWindowRect(window, out current) ? window : IntPtr.Zero;
        previousBounds = current.Bounds;
        wasMaximized = Desktop.IsZoomed(window);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x312)
        {
            ApplyShortcut(Desktop.GetForegroundWindow(), message.WParam.ToInt32());
        }
        base.WndProc(ref message);
    }

    internal void ApplyShortcut(IntPtr window, int id)
    {
        if (id == 1 || id == 2) Place(window, id == 2);
        else if (id == 3 && Desktop.Eligible(window))
        {
            Rectangle saved;
            if (Desktop.GetProp(window, marker) != IntPtr.Zero && restore.TryGetValue(window, out saved))
            {
                if (Desktop.IsZoomed(window)) Desktop.ShowWindow(window, 9);
                if (Desktop.Move(window, saved))
                {
                    Desktop.RemoveProp(window, marker);
                    restore.Remove(window);
                    placed.Remove(window);
                }
            }
        }
    }

    public void Dispose()
    {
        timer.Dispose();
        desktop.Dispose();
        foreach (IntPtr window in restore.Keys) Desktop.RemoveProp(window, marker);
        for (int id = 1; id <= 3; id++) Desktop.UnregisterHotKey(Handle, id);
        tray.Dispose();
        menu.Dispose();
        DestroyHandle();
    }
}

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        int pid;
        if (args.Length==2 && args[0]=="--restore-shell" && int.TryParse(args[1],out pid))
        {
            try { using (var owner=Process.GetProcessById(pid)) owner.WaitForExit(); }
            catch (ArgumentException) {}
            NativeLeft.Restore(pid);
            ShellBars.Restore(pid);
            return;
        }
        bool first;
        using (var instance = new Mutex(true, @"Local\UltraSplit.Windows", out first))
        {
            if (!first) return;
            using (var owner=Process.GetCurrentProcess())
            using (Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--restore-shell "+owner.Id) { UseShellExecute=false, CreateNoWindow=true })) {}
            Application.EnableVisualStyles();
            using (var controller = new SplitController()) Application.Run();
        }
    }
}
