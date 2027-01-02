using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class WindowPreviews : Form
{
    [StructLayout(LayoutKind.Sequential)]
    struct Thumb {public uint Flags;public Desktop.Rect Dest,Source;public byte Opacity;public int Visible,ClientOnly;}
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr target,IntPtr source,out IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb,ref Thumb properties);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb,out Size size);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,uint message,IntPtr w,IntPtr l);
    readonly List<WindowEntry> windows;
    readonly List<IntPtr> thumbs=new List<IntPtr>();
    readonly Rectangle anchor,region;
    readonly Action<IntPtr> activate;
    readonly Timer dismiss=new Timer{Interval=300};
    readonly int tile,height,columns;
    int page;
    internal bool ContainsWindow(IntPtr h){return windows.Any(e=>e.Handle==h);}
    internal WindowPreviews(List<WindowEntry> items,Rectangle button,Rectangle zone,float scale,Action<IntPtr> select)
    {
        windows=items.ToList();anchor=button;region=zone;activate=select;
        tile=(int)(195*scale);height=(int)(142*scale);
        columns=Math.Max(1,Math.Min(4,region.Width/tile));
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.Manual;BackColor=Color.FromArgb(42,45,52);ForeColor=Color.WhiteSmoke;
        Font=new Font("Segoe UI",13*scale,GraphicsUnit.Pixel);
        Text="UltraSplit window previews";
        dismiss.Tick+=delegate {var p=Cursor.Position;if(!Bounds.Contains(p) && !anchor.Contains(p))Close();};
        Shown+=delegate{DrawPage();dismiss.Start();};
    }
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {get{var cp=base.CreateParams;cp.ExStyle|=0x08000080;return cp;}}
    void ClearPage()
    {
        foreach(var h in thumbs)DwmUnregisterThumbnail(h);
        thumbs.Clear();
        foreach(Control c in Controls.Cast<Control>().ToArray()){Controls.Remove(c);c.Dispose();}
    }
    void DrawPage()
    {
        ClearPage();
        var visible=windows.Skip(page*columns).Take(columns).ToArray();
        int header=height/4,footer=windows.Count>columns?header:0;
        int width=Math.Min(region.Width,tile*visible.Length);
        int x=Math.Max(region.Left,Math.Min(region.Right-width,anchor.Left+(anchor.Width-width)/2));
        Bounds=new Rectangle(x,anchor.Top-height-footer,width,height+footer);
        for(int i=0;i<visible.Length;i++){
            var entry=visible[i];
            var panel=new Panel{Bounds=new Rectangle(i*tile+3,3,tile-6,height-6),BackColor=Color.FromArgb(53,57,65),AccessibleName=entry.Title};
            var label=new Label{Bounds=new Rectangle(7,0,tile-header-18,header),Text=entry.Title,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
            var close=new Button{Text="×",AccessibleName="Close "+entry.Title,FlatStyle=FlatStyle.Flat,Bounds=new Rectangle(tile-header-6,0,header,header),TabStop=false};
            close.FlatAppearance.BorderSize=0;
            close.Click+=delegate{PostMessage(entry.Handle,0x10,IntPtr.Zero,IntPtr.Zero);Close();};
            EventHandler choose=delegate{Close();activate(entry.Handle);};
            panel.Click+=choose;label.Click+=choose;panel.Controls.Add(label);panel.Controls.Add(close);Controls.Add(panel);
            IntPtr thumb;Size source;
            if(DwmRegisterThumbnail(Handle,entry.Handle,out thumb)!=0)continue;
            thumbs.Add(thumb);
            if(DwmQueryThumbnailSourceSize(thumb,out source)!=0 || source.Width<=0 || source.Height<=0)continue;
            int maxW=panel.Width-8,maxH=panel.Height-header-4;
            double factor=Math.Min((double)maxW/source.Width,(double)maxH/source.Height);
            int w=(int)(source.Width*factor),h=(int)(source.Height*factor);
            int left=panel.Left+(panel.Width-w)/2,top=panel.Top+header+(maxH-h)/2;
            var props=new Thumb{Flags=13,Dest=new Desktop.Rect{Left=left,Top=top,Right=left+w,Bottom=top+h},Opacity=255,Visible=1};
            DwmUpdateThumbnailProperties(thumb,ref props);
        }
        if(footer!=0){
            AddPageButton("Previous",0,page>0,-1,footer);
            AddPageButton("Next",width/2,(page+1)*columns<windows.Count,1,footer);
        }
    }
    void AddPageButton(string text,int x,bool enabled,int delta,int footer)
    {
        var b=new Button{Text=text,Enabled=enabled,FlatStyle=FlatStyle.Flat,Bounds=new Rectangle(x,height,Width/2,footer)};
        b.Click+=delegate{page+=delta;DrawPage();};Controls.Add(b);
    }
    protected override void Dispose(bool disposing){if(disposing){dismiss.Dispose();ClearPage();}base.Dispose(disposing);}
}
