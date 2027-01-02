using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class WindowBar : Form
{
    [StructLayout(LayoutKind.Sequential)]
    struct AppBarData
    {
        public int Size;
        public IntPtr Window;
        public uint Callback, Edge;
        public Desktop.Rect Area;
        public IntPtr Parameter;
    }

    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
    internal static int PrimaryHeight = 36;
    internal static int HeightFor(IntPtr window) { return (int)Math.Max(32, GetDpiForWindow(window) * 36 / 96); }

    readonly ToolStrip strip = new ToolStrip();
    readonly ToolStrip status = new ToolStrip();
    readonly ToolStripButton clock = new ToolStripButton();
    readonly ToolStripDropDown calendar = new ToolStripDropDown();
    readonly MonthCalendar month = new MonthCalendar { MaxSelectionCount = 1 };
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    readonly Dictionary<IntPtr, ToolStripButton> buttons = new Dictionary<IntPtr, ToolStripButton>();
    readonly string device;
    bool registered, positioning;
    const int ShellCallback = 0x8401;

    internal WindowBar(Screen screen)
    {
        device = screen.DeviceName;
        Text = "UltraSplit taskbar";
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(35, 39, 45);
        strip.Dock = DockStyle.Fill;
        strip.BackColor = BackColor;
        strip.ForeColor = Color.WhiteSmoke;
        strip.GripStyle = ToolStripGripStyle.Hidden;
        strip.RenderMode = ToolStripRenderMode.System;
        strip.ShowItemToolTips = true;
        Controls.Add(strip);
        status.Dock = DockStyle.Right;
        status.LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow;
        status.GripStyle = ToolStripGripStyle.Hidden;
        status.RenderMode = ToolStripRenderMode.System;
        status.BackColor = BackColor;
        status.ForeColor = ForeColor = Color.WhiteSmoke;
        AddControl("\uE70E", "Focus Windows notification icons (Win+B)", delegate {
            keybd_event(0x5B,0,0,UIntPtr.Zero); keybd_event(0x42,0,0,UIntPtr.Zero);
            keybd_event(0x42,0,2,UIntPtr.Zero); keybd_event(0x5B,0,2,UIntPtr.Zero);
        });
        AddControl("\uE839","Network settings",delegate { OpenSettings("ms-settings:network-status"); });
        AddControl("\uE767","Sound settings",delegate { OpenSettings("ms-settings:sound"); });
        clock.Alignment = ToolStripItemAlignment.Right;
        clock.ToolTipText = "Calendar";
        calendar.Items.Add(new ToolStripControlHost(month));
        clock.Click += delegate {
            month.SetDate(DateTime.Today);
            calendar.Show(status,new Point(status.Width,0),ToolStripDropDownDirection.AboveLeft);
        };
        status.Items.Add(clock);
        clock.Text = DateTime.Now.ToShortTimeString();
        Controls.Add(status);
        Bounds = new Rectangle(screen.WorkingArea.Left,screen.WorkingArea.Bottom-36,screen.WorkingArea.Width,36);
        TopMost = true;
        if (!screen.Primary)
        {
            var data = Data();
            registered = SHAppBarMessage(0, ref data) != UIntPtr.Zero;
        }
        Position(screen);
        Show();
    }

    void AddControl(string glyph, string label, EventHandler handler)
    {
        var button = new ToolStripButton(glyph) { Font = new Font("Segoe MDL2 Assets", 10),
            ToolTipText = label, AccessibleName = label };
        button.Click += handler;
        status.Items.Add(button);
    }

    static void OpenSettings(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { System.Media.SystemSounds.Exclamation.Play(); }
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x08000080; return p; }
    }

    AppBarData Data()
    {
        return new AppBarData { Size = Marshal.SizeOf(typeof(AppBarData)), Window = Handle, Callback = ShellCallback, Edge = 3 };
    }

    internal void Position(Screen screen)
    {
        if (positioning) return;
        positioning = true;
        try
        {
            int height = HeightFor(Handle);
            if (screen.Primary) PrimaryHeight = height;
            Rectangle area = screen.Primary ? Desktop.Half(screen.WorkingArea, true) : screen.WorkingArea;
            if (registered)
            {
                var data = Data();
                Rectangle bounds = screen.Bounds;
                data.Area = new Desktop.Rect { Left=bounds.Left, Right=bounds.Right, Top=bounds.Bottom-height, Bottom=bounds.Bottom };
                SHAppBarMessage(2, ref data);
                data.Area.Top = data.Area.Bottom - height;
                SHAppBarMessage(3, ref data);
                area = data.Area.Bounds;
            }
            Rectangle target = new Rectangle(area.Left, area.Bottom-height, area.Width, height);
            if (Bounds != target) Bounds = target;
        }
        finally { positioning = false; }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == ShellCallback && message.WParam.ToInt32() == 1 && registered && !positioning)
        {
            var screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == device);
            if (screen != null) Position(screen);
        }
        base.WndProc(ref message);
    }

    internal void UpdateTasks(List<WindowEntry> entries, IntPtr active, bool fullscreen)
    {
        clock.Text = DateTime.Now.ToShortTimeString();
        clock.ToolTipText = DateTime.Today.ToLongDateString();
        if (Visible == fullscreen) Visible = !fullscreen;
        var remaining = new HashSet<IntPtr>(entries.Select(e => e.Handle));
        foreach (var old in buttons.Keys.Where(h => !remaining.Contains(h)).ToArray())
        {
            strip.Items.Remove(buttons[old]);
            buttons[old].Dispose();
            buttons.Remove(old);
        }
        foreach (var entry in entries)
        {
            IntPtr handle = entry.Handle;
            ToolStripButton button;
            if (!buttons.TryGetValue(handle, out button))
            {
                button = new ToolStripButton { AutoSize = false, DisplayStyle = ToolStripItemDisplayStyle.Text,
                    TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.WhiteSmoke };
                button.Click += delegate {
                    if (Desktop.IsIconic(handle)) { ShowWindowAsync(handle, 9); SetForegroundWindow(handle); }
                    else if (Desktop.GetForegroundWindow() == handle) ShowWindowAsync(handle, 6);
                    else SetForegroundWindow(handle);
                };
                buttons.Add(handle, button);
                strip.Items.Add(button);
            }
            button.Size = new Size(Math.Max(92, Math.Min(210, (Width-status.Width-30)/Math.Max(1,entries.Count)-4)), Height-4);
            button.Text = entry.Title.Replace("&","&&");
            button.ToolTipText = entry.Title;
            button.BackColor = handle == active ? Color.FromArgb(66,83,106) : BackColor;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (registered) { registered = false; var data = Data(); SHAppBarMessage(1, ref data); }
        if (disposing) calendar.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class WindowEntry
{
    internal IntPtr Handle;
    internal uint Pid;
    internal string Slot, Title, Device, LastSaved;
    internal bool Right, VisibleOnDesktop;
}

internal sealed class WindowDesktop : IDisposable
{
    delegate bool EnumCallback(IntPtr h, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumCallback callback, IntPtr state);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint command);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int Style(IntPtr h, int index);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder title, int count);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int count);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attribute,out int value,int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process,uint flags,StringBuilder path,ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    readonly Dictionary<IntPtr,WindowEntry> windows = new Dictionary<IntPtr,WindowEntry>();
    readonly Dictionary<string,WindowBar> bars = new Dictionary<string,WindowBar>();
    readonly int ownPid = Process.GetCurrentProcess().Id;
    readonly RegistryKey positions;
    string topology = "";


    internal Action<IntPtr,bool> RestoreHalf;
    internal Func<IntPtr,string> SavedHalf;
    internal WindowDesktop() : this(@"Software\UltraSplit\Positions") {}
    internal WindowDesktop(string registryPath) { positions = Registry.CurrentUser.CreateSubKey(registryPath); }

    string AllocateSlot(uint pid, string windowClass)
    {
        IntPtr process = OpenProcess(0x1000,false,pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            int size = 32768;
            var path = new StringBuilder(size);
            if (!QueryFullProcessImageName(process,0,path,ref size)) return null;
            string prefix = path.ToString().ToUpperInvariant() + "|" + windowClass + "|";
            int slot = 0;
            while (windows.Values.Any(w => w.Slot == prefix + slot && IsWindowVisible(w.Handle))) slot++;
            return prefix + slot;
        }
        finally { CloseHandle(process); }
    }

    void Restore(WindowEntry entry, Screen[] screens)
    {
        if (entry.Slot == null || Desktop.IsIconic(entry.Handle)) return;
        string value = positions.GetValue(entry.Slot) as string;
        if (value == null) return;
        string[] fields = value.Split('|');
        if (fields.Length != 5 && fields.Length != 7 && fields.Length != 8) return;
        var screen = screens.FirstOrDefault(s => s.DeviceName == fields[0]);
        if (screen == null) return;
        if (screen.Primary && fields.Length==8 && RestoreHalf!=null && (fields[7]=="L" || fields[7]=="R"))
        {
            if (Screen.FromHandle(entry.Handle).DeviceName!=screen.DeviceName)
                Desktop.Move(entry.Handle,new Rectangle(screen.WorkingArea.Left+20,screen.WorkingArea.Top+20,640,480));
            RestoreHalf(entry.Handle,fields[7]=="R");
            return;
        }
        int[] n = new int[4];
        for (int i=0;i<4;i++) if (!int.TryParse(fields[i+1],out n[i])) return;
        Rectangle area = screen.WorkingArea;
        int oldWidth,oldHeight;
        if (fields.Length>=7 && int.TryParse(fields[5],out oldWidth) && int.TryParse(fields[6],out oldHeight) && oldWidth>0 && oldHeight>0)
        {
            n[0]=(int)Math.Round(n[0]*(double)screen.Bounds.Width/oldWidth);
            n[2]=(int)Math.Round(n[2]*(double)screen.Bounds.Width/oldWidth);
            n[1]=(int)Math.Round(n[1]*(double)screen.Bounds.Height/oldHeight);
            n[3]=(int)Math.Round(n[3]*(double)screen.Bounds.Height/oldHeight);
        }
        int width = Math.Min(n[2], area.Width+32), height = Math.Min(n[3],area.Height+32);
        if (width < 1 || height < 1) return;
        int left = Math.Max(-width+64,Math.Min(area.Width-64,n[0]));
        int top = Math.Max(-16,Math.Min(area.Height-40,n[1]));
        if (Desktop.IsZoomed(entry.Handle)) Desktop.ShowWindow(entry.Handle,9);
        Desktop.Move(entry.Handle,new Rectangle(area.Left+left,area.Top+top,width,height));
    }

    internal void Refresh()
    {
        var screens = Screen.AllScreens;
        string layout = string.Join("|",screens.Select(s => s.DeviceName+s.Primary+s.Bounds));
        if (layout != topology)
        {
            foreach (var bar in bars.Values) bar.Dispose();
            bars.Clear();
            foreach (var screen in screens) bars.Add(screen.DeviceName,new WindowBar(screen));
            topology = layout;
        }
        var seen = new HashSet<IntPtr>();
        IntPtr active = Desktop.GetForegroundWindow();
        var fullscreen = new HashSet<string>();
        EnumWindows(delegate(IntPtr h, IntPtr unused) {
            uint pid;
            GetWindowThreadProcessId(h,out pid);
            if (pid == ownPid || !IsWindowVisible(h) || (Style(h,-20)&0x80)!=0 || GetWindow(h,4)!=IntPtr.Zero) return true;
            var title = new StringBuilder(512);
            if (GetWindowText(h,title,title.Capacity)==0) return true;
            var name = new StringBuilder(256);
            GetClassName(h,name,name.Capacity);
            string windowClass = name.ToString();
            if (windowClass=="Progman" || windowClass=="WorkerW" || windowClass.StartsWith("Shell_")) return true;
            seen.Add(h);
            int cloaked;
            if (DwmGetWindowAttribute(h,14,out cloaked,4)==0 && cloaked!=0)
            {
                WindowEntry hidden;
                if (windows.TryGetValue(h,out hidden)) hidden.VisibleOnDesktop = false;
                return true;
            }
            WindowEntry entry;
            if (!windows.TryGetValue(h,out entry) || entry.Pid!=pid)
            {
                entry = new WindowEntry {Handle=h,Pid=pid};
                if ((Style(h,-16)&0x00C40000)==0x00C40000) entry.Slot = AllocateSlot(pid,windowClass);
                windows[h]=entry;
                Restore(entry,screens);
            }
            entry.VisibleOnDesktop = true;
            entry.Title = title.ToString();
            if (Desktop.IsIconic(h) && entry.Device!=null) return true;
            Desktop.Rect rect;
            if (!Desktop.GetWindowRect(h,out rect)) return true;
            var screen = Screen.FromHandle(h);
            entry.Device = screen.DeviceName;
            entry.Right = rect.Left + rect.Bounds.Width/2 >= screen.WorkingArea.Left + screen.WorkingArea.Width/2;
            if (active==h && !Desktop.IsZoomed(h) && rect.Bounds.Contains(screen.Bounds)) fullscreen.Add(entry.Device);
            if (entry.Slot!=null && !Desktop.IsIconic(h) && !Desktop.IsZoomed(h) && (Style(h,-16)&0x00C00000)!=0 && rect.Bounds.IntersectsWith(screen.Bounds))
            {
                var area = screen.WorkingArea;
                string value = string.Join("|",entry.Device,rect.Left-area.Left,rect.Top-area.Top,rect.Bounds.Width,rect.Bounds.Height,screen.Bounds.Width,screen.Bounds.Height,SavedHalf==null ? "" : SavedHalf(h));
                if (entry.LastSaved!=value) { positions.SetValue(entry.Slot,value); entry.LastSaved=value; }
            }
            return true;
        },IntPtr.Zero);
        foreach (var handle in windows.Keys.Where(h=>!seen.Contains(h)).ToArray()) windows.Remove(handle);
        foreach (var screen in screens)
        {
            var tasks = windows.Values.Where(e=>e.VisibleOnDesktop && e.Title!=null && e.Device==screen.DeviceName && (!screen.Primary || e.Right)).ToList();
            var bar = bars[screen.DeviceName];
            if (screen.Primary || bar.Height!=WindowBar.HeightFor(bar.Handle)) bar.Position(screen);
            bars[screen.DeviceName].UpdateTasks(tasks,active,fullscreen.Contains(screen.DeviceName));
        }

    }

    public void Dispose()
    {
        foreach(var bar in bars.Values) bar.Dispose();
        positions.Dispose();
    }
}
