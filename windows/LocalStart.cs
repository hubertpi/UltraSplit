using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// Windows supplies both the application catalog and each item's default launch verb.
internal sealed class LocalStart : Form
{
    sealed class App
    {
        public string Name, Path;
        public override string ToString() { return Name; }
    }

    readonly TextBox search = new TextBox();
    readonly ListBox apps = new ListBox();
    readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>();

    readonly Label heading = new Label();
    List<App> catalog = new List<App>();
    static List<App> cached;
    static DateTime refreshed;
    bool ready;
    int iconSize;

    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct ShellInfo
    {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
    static extern int SHParseDisplayName(string name,IntPtr bind,out IntPtr pidl,uint mask,out uint attrs);
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(IntPtr pidl,uint attr,ref ShellInfo info,uint size,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

    internal LocalStart(Rectangle region, int barTop, float scale)
    {

        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false;
        TopMost=true;
        KeyPreview=true;
        AutoScaleMode=AutoScaleMode.None;
        Text="UltraSplit Start";
        BackColor=Color.FromArgb(36,39,46);
        ForeColor=Color.WhiteSmoke;
        Font=new Font("Segoe UI",Math.Max(12,15*scale),GraphicsUnit.Pixel);
        int pad=(int)(18*scale);
        int width=Math.Min(region.Width, (int)(430*scale));
        int height=Math.Min(barTop-region.Top,(int)(520*scale));
        Bounds=new Rectangle(region.Left,barTop-height,width,height);
        Padding=new Padding(pad);
        search.AccessibleName="Search installed apps";
        search.Dock=DockStyle.Top;
        search.BackColor=Color.FromArgb(51,55,65);
        search.ForeColor=ForeColor;
        search.BorderStyle=BorderStyle.FixedSingle;
        search.TextChanged+=delegate { Filter(); };
        heading.Text="Installed apps";
        heading.TextAlign=ContentAlignment.MiddleLeft;
        heading.Dock=DockStyle.Top;
        heading.Height=(int)(39*scale);
        apps.AccessibleName="Installed apps";
        apps.Dock=DockStyle.Fill;
        apps.DrawMode=DrawMode.OwnerDrawFixed;
        apps.IntegralHeight=false;
        apps.ItemHeight=(int)(38*scale);
        iconSize=(int)(24*scale);
        apps.BackColor=BackColor;
        apps.ForeColor=ForeColor;
        apps.BorderStyle=BorderStyle.None;
        apps.DrawItem+=DrawApp;
        apps.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left && apps.IndexFromPoint(e.Location)>=0)Launch();};
        Controls.Add(apps); Controls.Add(heading); Controls.Add(search);
        Shown+=delegate {
            Activate();search.Focus();
            if(cached!=null){catalog=cached;Filter();}
            if(cached==null || DateTime.UtcNow-refreshed>TimeSpan.FromMinutes(2))ReadCatalog();
            ready=true;
        };
        Deactivate+=delegate {if(ready && !IsDisposed)Close();};
    }

    static dynamic Folder(dynamic shell){return shell.NameSpace("shell:AppsFolder");}
    static void Release(object value) { if(value!=null && Marshal.IsComObject(value))Marshal.ReleaseComObject(value); }

    void ReadCatalog()
    {
        var worker=new Thread(delegate(){
            var result=new List<App>();
            dynamic shell=null,folder=null,items=null;
            try {
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                folder=Folder(shell);items=folder.Items();
                for(int i=0;i<items.Count;i++){
                    dynamic item=items.Item(i);
                    try {string name=item.Name,path=item.Path;
                        if(!string.IsNullOrEmpty(name)&&!string.IsNullOrEmpty(path))result.Add(new App{Name=name,Path=path});
                    } finally { Release(item); }
                }
            } catch(COMException) {} finally { Release(items);Release(folder);Release(shell); }
            var sorted=result.OrderBy(a=>a.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
            try {BeginInvoke((Action)delegate{if(IsDisposed)return;catalog=sorted;if(sorted.Count>0){cached=sorted;refreshed=DateTime.UtcNow;}Filter();});}
            catch(InvalidOperationException){}
        });
        worker.IsBackground=true;worker.SetApartmentState(ApartmentState.STA);worker.Start();
    }
    void Filter()
    {
        string term=search.Text.Trim();
        apps.BeginUpdate();
        apps.Items.Clear();
        apps.Items.AddRange(catalog.Where(a=>a.Name.IndexOf(term,StringComparison.CurrentCultureIgnoreCase)>=0).Cast<object>().ToArray());
        if(apps.Items.Count>0)apps.SelectedIndex=0;
        heading.Text=apps.Items.Count==0 ? "No apps found" : "Installed apps";
        apps.EndUpdate();
    }
    Bitmap AppImage(App app)
    {
        Bitmap bmp;
        if(icons.TryGetValue(app.Path,out bmp))return bmp;
        uint attr;IntPtr pidl;
        string path=System.IO.Path.IsPathRooted(app.Path)?app.Path:"shell:AppsFolder\\"+app.Path;
        if(SHParseDisplayName(path,IntPtr.Zero,out pidl,0,out attr)==0){
            try{var info=new ShellInfo();
                if(SHGetFileInfo(pidl,0,ref info,(uint)Marshal.SizeOf(typeof(ShellInfo)),0x108)!=IntPtr.Zero && info.Icon!=IntPtr.Zero)
                    try{bmp=Icon.FromHandle(info.Icon).ToBitmap();}finally{DestroyIcon(info.Icon);}
            }finally{Marshal.FreeCoTaskMem(pidl);}
        }
        icons[app.Path]=bmp ?? SystemIcons.Application.ToBitmap();return icons[app.Path];
    }
    void DrawApp(object sender,DrawItemEventArgs e)
    {
        if(e.Index<0 || e.Index>=apps.Items.Count)return;
        var app=(App)apps.Items[e.Index];
        using(var brush=new SolidBrush((e.State&DrawItemState.Selected)!=0?Color.FromArgb(58,67,80):BackColor))e.Graphics.FillRectangle(brush,e.Bounds);
        e.Graphics.DrawImage(AppImage(app),e.Bounds.Left+5,e.Bounds.Top+(e.Bounds.Height-iconSize)/2,iconSize,iconSize);
        var label=e.Bounds;label.X+=iconSize+16;label.Width-=iconSize+18;
        TextRenderer.DrawText(e.Graphics,app.Name,Font,label,ForeColor,TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
    }
    void Launch()
    {
        var app=apps.SelectedItem as App;
        if(app==null)return;
        dynamic shell=null,folder=null,item=null;
        try {
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            folder=Folder(shell);item=folder.ParseName(app.Path);
            if(item!=null)item.InvokeVerb();
            else if(System.IO.Path.IsPathRooted(app.Path))System.Diagnostics.Process.Start(app.Path);
            else System.Diagnostics.Process.Start("explorer.exe","shell:AppsFolder\\"+app.Path);
            if(!IsDisposed)Close();
        } catch(COMException){System.Media.SystemSounds.Exclamation.Play();}
        finally{Release(item);Release(folder);Release(shell);}
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key)
    {
        if(key==Keys.Escape){Close();return true;}
        if(key==Keys.Enter){Launch();return true;}
        if(search.Focused && (key==Keys.Down || key==Keys.Up)){
            if(apps.Items.Count>0){apps.Focus();apps.SelectedIndex=key==Keys.Down?0:apps.Items.Count-1;}return true;}
        return base.ProcessCmdKey(ref msg,key);
    }
    protected override void Dispose(bool disposing){if(disposing){foreach(var image in icons.Values)image.Dispose();}base.Dispose(disposing);}
}
