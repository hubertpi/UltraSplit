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
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p,uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
    internal static uint ScreenDpi(Screen screen)
    {
        uint x,y;
        return GetDpiForMonitor(MonitorFromPoint(screen.Bounds.Location,2),0,out x,out y)==0 ? x : 96;
    }
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
    internal static int PrimaryHeight;
    internal static int HeightFor(IntPtr window) { return (int)Math.Max(32, GetDpiForWindow(window) * 48 / 96); }

    sealed class BarRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            if(e.ToolStrip.BackgroundImage!=null)e.Graphics.DrawImageUnscaled(e.ToolStrip.BackgroundImage,0,0);
            else base.OnRenderToolStripBackground(e);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {}
        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var button = (ToolStripButton)e.Item;
            if (button.Selected || button.Checked)
            {
                using (var brush = new SolidBrush(Color.FromArgb(button.Selected ? 35 : 22,Color.White)))
                    e.Graphics.FillRectangle(brush,new Rectangle(2,3,button.Width-4,button.Height-6));
            }
            if (button.Tag is List<WindowEntry>)
            {
                int width=Math.Max(5,button.Width*(button.Checked ? 16 : 6)/44);
                int height=Math.Max(2,button.Height*3/48);
                using(var brush=new SolidBrush(button.Checked ? Color.FromArgb(118,191,239) : Color.FromArgb(151,155,161)))
                    e.Graphics.FillRectangle(brush,(button.Width-width)/2,button.Height-height-2,width,height);
            }
        }
    }

    readonly ToolStrip strip = new ToolStrip();
    readonly ToolStrip status = new ToolStrip();
    readonly ToolStripButton clock = new ToolStripButton();
    readonly ToolStripDropDown calendar = new ToolStripDropDown();
    readonly MonthCalendar month = new MonthCalendar { MaxSelectionCount = 1 };
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    readonly Dictionary<string, ToolStripButton> buttons = new Dictionary<string, ToolStripButton>();
    readonly BarSurface surface=new BarSurface();
    readonly Timer hover=new Timer {Interval=450};
    ToolStripButton hovered;
    WindowPreviews previews;
    LocalStart localStart;
    readonly string device;
    readonly IntPtr shell;
    readonly bool rightHalf;
    internal Action RevealNotificationArea;
    readonly ToolStripButton launcher = new ToolStripButton();
    readonly Panel trayHit=new Panel();
    readonly NativeTray mirror=new NativeTray();
    internal bool NativeMode;
    internal IntPtr LeftTrayHandle;
    int unit = 1;
    uint renderedDpi;
    Font statusFont, symbolFont, startFont;
    readonly ContextMenuStrip barMenu = new ContextMenuStrip();
    bool registered, positioning;
    internal bool registeredAsAppBar { get { return registered; } }
    const int ShellCallback = 0x8401;

    internal WindowBar(Screen screen, bool rightHalf)
    {
        device = screen.DeviceName;
        this.rightHalf=rightHalf;
        shell = ShellBars.Find(screen);

        Text = "UltraSplit taskbar";
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(34,34,34);
        strip.Dock = DockStyle.Fill;
        strip.BackColor = BackColor;
        strip.ForeColor = Color.WhiteSmoke;
        strip.GripStyle = ToolStripGripStyle.Hidden;
        strip.Renderer = new BarRenderer {RoundedEdges=false};
        strip.ShowItemToolTips = true;
        strip.AutoSize = false;
        launcher.Text = "Start";
        launcher.AccessibleName = launcher.ToolTipText = "Open Start";
        launcher.AutoToolTip = false;

        launcher.AutoSize = false;
        launcher.Click += delegate { OpenStart(); };
        hover.Tick+=delegate{hover.Stop();if(hovered!=null && hovered.Selected)ShowPreviews(hovered);};
        strip.Items.Add(launcher);
        Controls.Add(strip);
        status.Dock = DockStyle.Right;
        status.AutoSize = false;
        status.LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow;
        status.GripStyle = ToolStripGripStyle.Hidden;
        status.Renderer = new BarRenderer {RoundedEdges=false};
        status.BackColor = BackColor;
        status.ForeColor = ForeColor = Color.WhiteSmoke;
        AddControl("\uE70E", "Focus Windows notification icons (Win+B)", delegate {
            if (RevealNotificationArea!=null) RevealNotificationArea();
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
        clock.Text = DateTime.Now.ToShortTimeString()+"\n"+DateTime.Today.ToShortDateString();
        Controls.Add(status);
        trayHit.Visible=false;
        trayHit.AccessibleName="Windows notification area";
        trayHit.MouseUp+=delegate(object sender,MouseEventArgs e){mirror.Activate(trayHit,e);};
        Controls.Add(trayHit);
        barMenu.Items.Add("Exit UltraSplit",null,delegate { Application.ExitThread(); });
        ContextMenuStrip=barMenu;
        strip.ContextMenuStrip=barMenu;
        status.ContextMenuStrip=barMenu;

        Bounds = new Rectangle(screen.WorkingArea.Left,screen.WorkingArea.Bottom-36,screen.WorkingArea.Width,36);
        TopMost = true;
        if (shell==IntPtr.Zero && (!screen.Primary || !rightHalf))
        {
            var data = Data();
            registered = SHAppBarMessage(0, ref data) != UIntPtr.Zero;
        }
        Position(screen);
        Show();
    }

    void AddControl(string glyph, string label, EventHandler handler)
    {
        var button = new ToolStripButton(glyph) {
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
            uint dpi=ScreenDpi(screen);
            float scale = Math.Max(1f,dpi/96f);
            if (renderedDpi!=dpi)
            {
                var oldStatus=statusFont;
                var oldSymbol=symbolFont;
                var oldStart=startFont;
                statusFont=new Font("Segoe UI",12*scale,GraphicsUnit.Pixel);
                symbolFont=new Font("Segoe MDL2 Assets",14*scale,GraphicsUnit.Pixel);
                startFont=new Font("Segoe UI",14*scale,GraphicsUnit.Pixel);
                launcher.Font=startFont;
                launcher.ForeColor=Color.FromArgb(113,191,244);
                foreach (ToolStripItem item in status.Items) item.Font=item==clock ? statusFont : symbolFont;
                if (oldStatus!=null) oldStatus.Dispose();
                if (oldSymbol!=null) oldSymbol.Dispose();
                if (oldStart!=null) oldStart.Dispose();
                renderedDpi=dpi;
            }
            int height = (int)Math.Round(48*scale);
            unit = (int)Math.Round(24*scale);
            strip.ImageScalingSize = new Size(unit,unit);
            strip.Padding = Padding.Empty;
            status.Padding = new Padding(unit/3,0,unit/3,0);
            launcher.Margin=Padding.Empty;
            launcher.Size = new Size((int)Math.Round(55*scale),height);
            foreach (ToolStripItem item in status.Items)
            {
                item.AutoSize = false;
                int width = item==clock ? Math.Max(TextRenderer.MeasureText(DateTime.Today.ToShortDateString(),clock.Font).Width,
                    TextRenderer.MeasureText(DateTime.Now.ToShortTimeString(),clock.Font).Width)+unit : unit*4/3;
                item.Size = new Size(width,height-4);
            }
            status.Width = status.Padding.Horizontal + status.Items.Cast<ToolStripItem>().Sum(i=>i.Width+i.Margin.Horizontal)+unit/3;
            PrimaryHeight = 0;
            Rectangle area = screen.Bounds;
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
            Desktop.Rect native;
            if (shell!=IntPtr.Zero && Desktop.GetWindowRect(shell,out native) &&
                native.Bottom==screen.Bounds.Bottom && native.Bounds.Height>2 && native.Bounds.Height<screen.Bounds.Height/4)
                target=new Rectangle(screen.Bounds.Left,native.Top,screen.Bounds.Width,native.Bounds.Height);
            if (screen.Primary) target=Desktop.Half(target,rightHalf);
            var primaryShell=ShellBars.Find(Screen.PrimaryScreen);
            var tray=NativeTray.Locate(primaryShell);
            bool useTray=NativeMode && tray.Width>0;
            bool nativeRight=useTray && screen.Primary && rightHalf;
            status.Visible=!useTray;
            strip.Visible=!useTray || !screen.Primary || rightHalf;
            int trayWidth=0;
            if(useTray)
            {
                trayWidth=(int)Math.Round(tray.Width*(double)height/tray.Height);
                if(screen.Primary && !rightHalf)target=Rectangle.FromLTRB(target.Right-tray.Width,target.Top,target.Right,target.Bottom);
                if(nativeRight)target.Width-=tray.Width;
            }
            if (Bounds != target) Bounds = target;
            if(useTray && !nativeRight)
            {
                trayHit.Bounds=new Rectangle(ClientSize.Width-trayWidth,0,trayWidth,ClientSize.Height);
                trayHit.Visible=true;
                trayHit.BringToFront();
                if(strip.Visible) strip.Padding=new Padding(0,0,trayWidth,0);
                mirror.Connect(this,trayHit.Bounds,primaryShell,tray);
            }
            else {trayHit.Visible=false;mirror.Dispose();}
            var start=NativeTray.Locate(primaryShell,"Start");
            if(strip.Visible && launcher.Image==null && !start.IsEmpty){
                launcher.Image=BarSurface.StartIcon(primaryShell,start);
                if(launcher.Image!=null)launcher.DisplayStyle=ToolStripItemDisplayStyle.Image;
            }
        }
        finally { positioning = false; }
    }

    internal void RefreshMirror(Screen screen)
    {
        var source=ShellBars.Find(Screen.PrimaryScreen);
        var tray=NativeTray.Locate(source);
        if(tray.Height>0 && trayHit.Width!=(int)Math.Round(tray.Width*(double)Height/tray.Height))Position(screen);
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
        clock.Text = DateTime.Now.ToShortTimeString()+"\n"+DateTime.Today.ToShortDateString();
        clock.ToolTipText = DateTime.Today.ToLongDateString();
        if (Visible == fullscreen) Visible = !fullscreen;

        if(NativeMode && strip.Visible){
            var primary=Screen.FromHandle(Handle).Primary;
            var explorer=ShellBars.Find(Screen.PrimaryScreen);
            int width=primary?Width:trayHit.Left;
            var right=new Point(Left+width,Top);
            var leftEdge=primary?new Point(Left-1,Top):right;
            if(surface.Refresh(new Rectangle(Left,Top,width,Height),leftEdge,primary?LeftTrayHandle:Handle,right,primary?explorer:Handle)){
                BackColor=strip.BackColor=surface.Image.GetPixel(0,Height/2);
                strip.BackgroundImageLayout=ImageLayout.None;
                strip.BackgroundImage=surface.Image;
                strip.Invalidate();
            }
        }
        var groups=entries.GroupBy(e=>e.AppKey).ToDictionary(g=>g.Key,g=>g.ToList());
        foreach(var key in buttons.Keys.Where(k=>!groups.ContainsKey(k)).ToArray()){
            var old=buttons[key];
            if(hovered==old){hover.Stop();hovered=null;}
            if(previews!=null && !previews.IsDisposed && ((List<WindowEntry>)old.Tag).Any(e=>previews.ContainsWindow(e.Handle)))previews.Close();
            strip.Items.Remove(old);if(old.Image!=null)old.Image.Dispose();old.Dispose();buttons.Remove(key);
        }
        foreach(var group in groups){
            ToolStripButton button;
            var items=group.Value;
            if(!buttons.TryGetValue(group.Key,out button)){
                button=new ToolStripButton {AutoSize=false,DisplayStyle=ToolStripItemDisplayStyle.Image,
                    Image=ShellBars.AppIcon(items[0].Handle,items[0].Pid),AutoToolTip=false};
                button.MouseEnter+=delegate{hovered=button;hover.Stop();hover.Start();};
                button.MouseLeave+=delegate{hover.Stop();};
                button.Click+=delegate{
                    hover.Stop();var local=(List<WindowEntry>)button.Tag;
                    if(local.Count>1){ShowPreviews(button);return;}
                    if(previews!=null && !previews.IsDisposed)previews.Close();
                    var h=local[0].Handle;
                    if(Desktop.GetForegroundWindow()==h && !Desktop.IsIconic(h))ShowWindowAsync(h,6);
                    else FocusWindow(h);
                };
                button.MouseUp+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Right)ShowPreviews(button);};
                buttons.Add(group.Key,button);strip.Items.Add(button);
            }
            button.Tag=items;
            button.AccessibleName=items.Count==1?items[0].Title:items[0].Title+" ("+items.Count+" windows)";
            button.Margin=Padding.Empty;
            button.Size=new Size((int)Math.Round(44*renderedDpi/96.0),Height);
            button.Checked=items.Any(e=>e.Handle==active);
        }
    }

    Rectangle RegionBounds()
    {
        var screen=Screen.FromHandle(Handle);
        return screen.Primary ? Desktop.Half(screen.Bounds,rightHalf) : screen.Bounds;
    }
    void OpenStart()
    {
        if(localStart!=null && !localStart.IsDisposed){localStart.Close();return;}
        if(previews!=null && !previews.IsDisposed)previews.Close();
        localStart=new LocalStart(RegionBounds(),Top,renderedDpi/96f);
        localStart.Show();localStart.Activate();
    }
    static void FocusWindow(IntPtr h)
    {
        if(Desktop.IsIconic(h))ShowWindowAsync(h,9);
        SetForegroundWindow(h);
    }
    void ShowPreviews(ToolStripButton button)
    {
        if(button.IsDisposed || button.Tag==null)return;
        if(localStart!=null && !localStart.IsDisposed)return;
        if(previews!=null && !previews.IsDisposed)previews.Close();
        var anchor=strip.RectangleToScreen(button.Bounds);
        anchor.Y=Top;anchor.Height=Height;
        previews=new WindowPreviews((List<WindowEntry>)button.Tag,anchor,RegionBounds(),renderedDpi/96f,FocusWindow);
        previews.Show();
    }

    void DisposeFonts()
    {
        if (statusFont!=null) statusFont.Dispose();
        if (symbolFont!=null) symbolFont.Dispose();
        if (startFont!=null) startFont.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (registered) { registered = false; var data = Data(); SHAppBarMessage(1, ref data); }
        if (disposing)
        {
            foreach (var button in buttons.Values) if (button.Image!=null) button.Image.Dispose();
            calendar.Dispose();
            mirror.Dispose();
            if(launcher.Image!=null)launcher.Image.Dispose();
            hover.Dispose();
            if(previews!=null && !previews.IsDisposed)previews.Close();
            if(localStart!=null && !localStart.IsDisposed)localStart.Close();
            barMenu.Dispose();
            surface.Dispose();
            DisposeFonts();
        }
        base.Dispose(disposing);
    }
}

internal sealed class WindowEntry
{
    internal IntPtr Handle;
    internal uint Pid;
    internal string Slot, Title, Device, LastSaved, AppKey, Prefix, SavedTitle;
    internal bool MayRestore;
    internal DateTime FirstSeen, ReopenBatch;
    internal Rectangle FirstBounds;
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
    readonly NativeLeft nativeLeft;
    readonly WindowIdentities identities;
    readonly Dictionary<IntPtr,uint> startup=new Dictionary<IntPtr,uint>();
    bool firstScan=true;
    WindowBar left;
    DateTime showNativeUntil;
    string topology = "";


    internal Action<IntPtr,bool> RestoreHalf;
    internal Func<IntPtr,string> SavedHalf;
    internal WindowDesktop() : this(@"Software\UltraSplit\Positions") {}
    internal WindowDesktop(string registryPath)
    {

        nativeLeft=new NativeLeft(ownPid);
        positions = Registry.CurrentUser.CreateSubKey(registryPath);
        identities=new WindowIdentities(positions);
        EnumWindows(delegate(IntPtr h,IntPtr unused){uint pid;GetWindowThreadProcessId(h,out pid);startup[h]=pid;return true;},IntPtr.Zero);
    }

    string AppPrefix(uint pid, string windowClass)
    {
        IntPtr process = OpenProcess(0x1000,false,pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            int size = 32768;
            var path = new StringBuilder(size);
            if (!QueryFullProcessImageName(process,0,path,ref size)) return null;
            return path.ToString().ToUpperInvariant() + "|" + windowClass + "|";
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

    internal void ObserveWindow(IntPtr h,uint pid,string windowClass,string title,Screen[] screens,IntPtr active,HashSet<string> fullscreen)
    {
        WindowEntry entry;
        if (!windows.TryGetValue(h,out entry) || entry.Pid!=pid)
        {
            uint startupPid;
            entry = new WindowEntry {Handle=h,Pid=pid,FirstSeen=DateTime.UtcNow,
                MayRestore=!firstScan && !(startup.TryGetValue(h,out startupPid) && startupPid==pid)};
            if ((Style(h,-16)&0x00C40000)==0x00C40000) entry.Prefix=AppPrefix(pid,windowClass);
            if(entry.Prefix!=null)
            {
                // A second window in an established app session is a new window, not an app reopen.
                var sibling=windows.Values.FirstOrDefault(w=>w.Prefix==entry.Prefix && IsLive(w));
                entry.ReopenBatch=sibling==null && entry.MayRestore ? entry.FirstSeen :
                    sibling==null ? DateTime.MinValue : sibling.ReopenBatch;
                if(entry.FirstSeen-entry.ReopenBatch>TimeSpan.FromSeconds(10))entry.MayRestore=false;
            }
            entry.AppKey=entry.Prefix==null ? "pid:"+pid : entry.Prefix.Substring(0,entry.Prefix.IndexOf('|'));
            windows[h]=entry;
        }
        entry.VisibleOnDesktop = true;
        entry.Title = title;
        if (Desktop.IsIconic(h) && entry.Device!=null) return;
        Desktop.Rect rect;
        if (!Desktop.GetWindowRect(h,out rect)) return;
        if(entry.Prefix!=null && entry.Slot==null && !Desktop.IsIconic(h))
        {
            if(entry.FirstBounds.IsEmpty)entry.FirstBounds=rect.Bounds;
            if(entry.FirstBounds!=rect.Bounds || Desktop.GetAsyncKeyState(1)<0)entry.MayRestore=false;
            var occupied=windows.Values.Where(w=>w!=entry && w.Slot!=null && IsLive(w)).Select(w=>w.Slot).ToArray();
            // Allow browsers to replace a provisional startup title before deciding which window this is.
            if(!entry.MayRestore || DateTime.UtcNow-entry.FirstSeen>=TimeSpan.FromMilliseconds(900))
            {
                string match=identities.Match(entry.Prefix,entry.Title,occupied);
                if(match!=null)
                {
                    entry.Slot=match;
                    if(entry.MayRestore){Restore(entry,screens);Desktop.GetWindowRect(h,out rect);}
                }
                else if(!entry.MayRestore || DateTime.UtcNow-entry.FirstSeen>=TimeSpan.FromSeconds(4))
                    entry.Slot=identities.Adopt(entry.Prefix,entry.Title,occupied);
            }
        }
        if(entry.Slot!=null && entry.SavedTitle!=entry.Title)
        {
            identities.Remember(entry.Slot,entry.Title);
            entry.SavedTitle=entry.Title;
        }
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
    }

    internal void FinishScan(HashSet<IntPtr> seen)
    {
        firstScan=false;
        foreach(var h in startup.Keys.Where(h=>!seen.Contains(h)).ToArray())startup.Remove(h);
        foreach (var handle in windows.Keys.Where(h=>!seen.Contains(h)).ToArray()) windows.Remove(handle);
    }

    static bool IsLive(WindowEntry entry)
    {
        uint pid;
        return GetWindowThreadProcessId(entry.Handle,out pid)!=0 && pid==entry.Pid;
    }

    internal void Refresh()
    {
        var screens = Screen.AllScreens;
        string layout = string.Join("|",screens.Select(s => s.DeviceName+s.Primary+s.Bounds+ShellBars.Find(s)));
        if (layout != topology)
        {
            if (left!=null) left.Dispose();
            foreach (var bar in bars.Values) bar.Dispose();
            bars.Clear();
            left=new WindowBar(Screen.PrimaryScreen,false);
            left.RevealNotificationArea=RevealShell;
            foreach (var screen in screens)
            {
                var bar=new WindowBar(screen,true);
                bar.RevealNotificationArea=RevealShell;
                bars.Add(screen.DeviceName,bar);
            }
            topology = layout;
        }
        var seen = new HashSet<IntPtr>();
        IntPtr active = Desktop.GetForegroundWindow();
        var fullscreen = new HashSet<string>();
        EnumWindows(delegate(IntPtr h, IntPtr unused) {
            uint pid;
            GetWindowThreadProcessId(h,out pid);
            seen.Add(h);
            WindowEntry previousEntry;
            if(windows.TryGetValue(h,out previousEntry))previousEntry.VisibleOnDesktop=false;
            if (pid == ownPid || !IsWindowVisible(h) || (Style(h,-20)&0x80)!=0 || GetWindow(h,4)!=IntPtr.Zero) return true;
            var title = new StringBuilder(512);
            if (GetWindowText(h,title,title.Capacity)==0) return true;
            var name = new StringBuilder(256);
            GetClassName(h,name,name.Capacity);
            string windowClass = name.ToString();
            if (windowClass=="Progman" || windowClass=="WorkerW" || windowClass.StartsWith("Shell_")) return true;
            int cloaked;
            if (DwmGetWindowAttribute(h,14,out cloaked,4)==0 && cloaked!=0)
            {
                WindowEntry hidden;
                if (windows.TryGetValue(h,out hidden)) hidden.VisibleOnDesktop = false;
                return true;
            }
            ObserveWindow(h,pid,windowClass,title.ToString(),screens,active,fullscreen);
            return true;
        },IntPtr.Zero);
        FinishScan(seen);
        bool showNative=DateTime.UtcNow<showNativeUntil;
        var primary=Screen.PrimaryScreen;
        var explorer=ShellBars.Find(primary);

        ShellBars.SetShellVisibility(primary,true,ownPid);
        bool native=nativeLeft.Arrange(explorer,primary.Bounds,NativeTray.Locate(explorer));
        foreach(var screen in screens) ShellBars.SetShellVisibility(screen,showNative || (native && screen.Primary),ownPid);
        nativeLeft.Route(native ? windows.Values.Where(e=>e.VisibleOnDesktop && (e.Device!=primary.DeviceName || e.Right)).Select(e=>e.Handle) : Enumerable.Empty<IntPtr>());
        foreach (var screen in screens)
        {
            var tasks = windows.Values.Where(e=>e.VisibleOnDesktop && e.Title!=null && e.Device==screen.DeviceName && (!screen.Primary || e.Right)).ToList();
            WindowBar bar;
            if (!bars.TryGetValue(screen.DeviceName,out bar)) continue;
            bool reveal=showNative && ShellBars.Find(screen)!=IntPtr.Zero;
            if (screen.Primary)
            {
                var local=windows.Values.Where(e=>e.VisibleOnDesktop && e.Device==screen.DeviceName && !e.Right).ToList();
                left.NativeMode=native;
                left.Position(screen);
                left.UpdateTasks(local,active,reveal || fullscreen.Contains(screen.DeviceName));
            }
            bar.LeftTrayHandle=left.Handle;
            bool modeChanged=bar.NativeMode!=native;
            bar.NativeMode=native;
            if (!bar.registeredAsAppBar || modeChanged || bar.Height!=(int)(48*WindowBar.ScreenDpi(screen)/96)) bar.Position(screen);
            else if(native) bar.RefreshMirror(screen);
            bars[screen.DeviceName].UpdateTasks(tasks,active,reveal || fullscreen.Contains(screen.DeviceName));
        }

    }

    void RevealShell()
    {
        showNativeUntil=DateTime.UtcNow.AddSeconds(10);
        left.Hide();
        foreach (var screen in Screen.AllScreens)
        {
            if (ShellBars.Find(screen)!=IntPtr.Zero) bars[screen.DeviceName].Hide();
            ShellBars.SetShellVisibility(screen,true,ownPid);
        }
        FocusNotificationArea();
    }

    [DllImport("user32.dll")] static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    static void FocusNotificationArea()
    {
        keybd_event(0x5B,0,0,UIntPtr.Zero); keybd_event(0x42,0,0,UIntPtr.Zero);
        keybd_event(0x42,0,2,UIntPtr.Zero); keybd_event(0x5B,0,2,UIntPtr.Zero);
    }

    public void Dispose()
    {
        if (left!=null) left.Dispose();
        nativeLeft.Dispose();
        ShellBars.Restore(ownPid);
        foreach(var bar in bars.Values) bar.Dispose();
        identities.Dispose();
        positions.Dispose();
    }
}
