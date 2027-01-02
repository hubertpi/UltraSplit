using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Automation;

internal sealed class NativeTray : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Thumbnail
    {
        public uint Flags;
        public Desktop.Rect Destination, Source;
        public byte Opacity;
        public int Visible, ClientOnly;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest,IntPtr source,out IntPtr handle);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr handle,ref Thumbnail properties);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point pt);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,int flag);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,int x,int y,uint data,UIntPtr extra);
    IntPtr thumbnail, source;
    Rectangle nativeBounds;
    internal static Rectangle Locate(IntPtr shell,string childClass="TrayNotifyWnd")
    {
        Desktop.Rect r;
        var tray=FindWindowEx(shell,IntPtr.Zero,childClass,null);
        return tray!=IntPtr.Zero && Desktop.GetWindowRect(tray,out r) ? r.Bounds : Rectangle.Empty;
    }
    static Desktop.Rect Rect(Rectangle r)
    {
        return new Desktop.Rect {Left=r.Left,Top=r.Top,Right=r.Right,Bottom=r.Bottom};
    }
    internal void Connect(Form owner,Rectangle dest,IntPtr shell,Rectangle native)
    {
        if(shell!=source){Dispose();source=shell;}
        Desktop.Rect whole;
        if(shell==IntPtr.Zero || !Desktop.GetWindowRect(shell,out whole) || native.IsEmpty || dest.IsEmpty){Dispose();return;}
        if(thumbnail==IntPtr.Zero && DwmRegisterThumbnail(owner.Handle,shell,out thumbnail)!=0)return;
        nativeBounds=native;
        var crop=native;
        crop.Offset(-whole.Left,-whole.Top);
        var settings=new Thumbnail{Flags=15,Destination=Rect(dest),Source=Rect(crop),Opacity=255,Visible=1};
        DwmUpdateThumbnailProperties(thumbnail,ref settings);
    }
    internal void Activate(Control hit,MouseEventArgs e)
    {
        if(nativeBounds.IsEmpty || (e.Button!=MouseButtons.Left && e.Button!=MouseButtons.Right)) return;
        Point target=new Point(nativeBounds.Left+e.X*nativeBounds.Width/hit.Width,nativeBounds.Top+e.Y*nativeBounds.Height/hit.Height);
        if(GetAncestor(WindowFromPoint(target),2)!=source)return;
        if(e.Button==MouseButtons.Left)
        {
            // Invoke Explorer's real accessible button without moving the pointer between monitors.
            try
            {
                var element=AutomationElement.FromPoint(new System.Windows.Point(target.X,target.Y));
                for(int depth=0;element!=null && depth<4;depth++)
                {
                    object invoke;
                    if(element.TryGetCurrentPattern(InvokePattern.Pattern,out invoke))
                    {
                        ((InvokePattern)invoke).Invoke();
                        return;
                    }
                    element=TreeWalker.ControlViewWalker.GetParent(element);
                }
            }
            catch(ElementNotAvailableException) {}
            catch(InvalidOperationException) {}
            catch(COMException) {}
        }
        Cursor.Position=target;
        mouse_event(e.Button==MouseButtons.Right ? 8u : 2u,0,0,0,UIntPtr.Zero);
        mouse_event(e.Button==MouseButtons.Right ? 16u : 4u,0,0,0,UIntPtr.Zero);
    }
    public void Dispose(){if(thumbnail!=IntPtr.Zero)DwmUnregisterThumbnail(thumbnail);thumbnail=IntPtr.Zero;source=IntPtr.Zero;}
}

internal sealed class NativeLeft : IDisposable
{
    const string ClipOwner="UltraSplit.TaskbarRegion";
    const string ButtonOwner="UltraSplit.RoutedButton";
    [ComImport,Guid("56FDF342-FD6D-11d0-958A-006097C9A090"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList
    {
        [PreserveSig] int HrInit();
        [PreserveSig] int AddTab(IntPtr window);
        [PreserveSig] int DeleteTab(IntPtr window);
    }
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
    [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr dest,IntPtr a,IntPtr b,int mode);
    [DllImport("gdi32.dll")] static extern bool EqualRgn(IntPtr a,IntPtr b);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window,IntPtr region,bool redraw);
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window,IntPtr region);
    delegate bool EnumCallback(IntPtr h,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumCallback cb,IntPtr data);
    readonly IntPtr owner;
    readonly HashSet<IntPtr> moved=new HashSet<IntPtr>();
    ITaskbarList list;
    IntPtr shell;
    internal NativeLeft(int pid){owner=new IntPtr(pid);}
    static ITaskbarList NewList()
    {
        var result=(ITaskbarList)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11d0-958A-006097C9A090")));
        Marshal.ThrowExceptionForHR(result.HrInit());return result;
    }
    internal bool Arrange(IntPtr current,Rectangle monitor,Rectangle tray)
    {
        Desktop.Rect row;
        if(current==IntPtr.Zero || tray.IsEmpty || !Desktop.GetWindowRect(current,out row) || row.Bottom!=monitor.Bottom || row.Left!=monitor.Left || row.Right!=monitor.Right)return false;
        if(shell!=current){if(list!=null)Marshal.ReleaseComObject(list);list=NewList();shell=current;moved.Clear();}
        int width=row.Right-row.Left, height=row.Bottom-row.Top;
        int start=width/2-tray.Width;
        if(start<=0 || tray.Left-row.Left<=width/2)return false;
        var clip=CreateRectRgn(0,0,start,height);
        var right=CreateRectRgn(tray.Left-row.Left,0,width,height);
        var existing=CreateRectRgn(0,0,0,0);
        try {
            CombineRgn(clip,clip,right,2);
            if(GetWindowRgn(shell,existing)!=0 && EqualRgn(existing,clip))return true;
            if(!Desktop.SetProp(shell,ClipOwner,owner) || SetWindowRgn(shell,clip,true)==0)return false;
            clip=IntPtr.Zero;return true;
        } finally {if(clip!=IntPtr.Zero)DeleteObject(clip);DeleteObject(existing);DeleteObject(right);}
    }
    internal void Route(IEnumerable<IntPtr> custom)
    {
        if(list==null)return;
        var desired=new HashSet<IntPtr>(custom);
        foreach(var h in moved.ToArray())
        {
            if(Desktop.GetProp(h,ButtonOwner)!=owner){moved.Remove(h);continue;}
            if(!desired.Contains(h) && list.AddTab(h)>=0){Desktop.RemoveProp(h,ButtonOwner);moved.Remove(h);}
        }
        foreach(var h in desired)
            if(!moved.Contains(h) && Desktop.SetProp(h,ButtonOwner,owner) && list.DeleteTab(h)>=0)moved.Add(h);
    }
    internal static void Restore(int pid)
    {
        var tag=new IntPtr(pid);
        ITaskbarList tabs=null;
        try {
            EnumWindows(delegate(IntPtr h,IntPtr unused){
                if(Desktop.GetProp(h,ClipOwner)==tag){SetWindowRgn(h,IntPtr.Zero,true);Desktop.RemoveProp(h,ClipOwner);}
                if(Desktop.GetProp(h,ButtonOwner)==tag){if(tabs==null)tabs=NewList();tabs.AddTab(h);Desktop.RemoveProp(h,ButtonOwner);}
                return true;
            },IntPtr.Zero);
        } finally {if(tabs!=null)Marshal.ReleaseComObject(tabs);}
    }
    public void Dispose(){Restore(owner.ToInt32());if(list!=null)Marshal.ReleaseComObject(list);}
}
