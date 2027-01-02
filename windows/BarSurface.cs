using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Sample only the outside pixel columns of visible notification areas. Their rendered
// color includes desktop tint, and a DWM tray mirror can differ from the original.
internal sealed class BarSurface : IDisposable
{
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,int flag);
    DateTime nextRead;
    int[] lastLeft,lastRight;
    internal Bitmap Image {get;private set;}

    static int[] Column(Point point,int height,IntPtr owner)
    {
        if(owner==IntPtr.Zero || GetAncestor(WindowFromPoint(point),2)!=owner ||
            GetAncestor(WindowFromPoint(new Point(point.X,point.Y+height-1)),2)!=owner)return null;
        using(var bitmap=new Bitmap(1,height))
        {
            using(var g=Graphics.FromImage(bitmap))g.CopyFromScreen(point,Point.Empty,bitmap.Size);
            var colors=new int[height];
            for(int y=0;y<height;y++)colors[y]=bitmap.GetPixel(0,y).ToArgb();
            return colors;
        }
    }

    static bool Same(int[] a,int[] b)
    {
        if(a==null || b==null || a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
        return true;
    }

    internal bool Refresh(Rectangle bounds,Point left,IntPtr leftOwner,Point right,IntPtr rightOwner)
    {
        if(bounds.Width<1 || bounds.Height<1 || DateTime.UtcNow<nextRead)return false;
        nextRead=DateTime.UtcNow.AddSeconds(2);
        int[] a,b;
        try {a=Column(left,bounds.Height,leftOwner); b=left==right ? a : Column(right,bounds.Height,rightOwner);}
        catch(System.ComponentModel.Win32Exception){return false;}
        if(a==null || b==null)return false;
        if(Image!=null && Image.Size==bounds.Size && Same(lastLeft,a) && Same(lastRight,b))return false;
        var bitmap=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppArgb);
        var data=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.WriteOnly,bitmap.PixelFormat);
        try{
            int[] row=new int[bounds.Width];
            int span=Math.Max(1,row.Length-1);
            for(int y=0;y<bounds.Height;y++){

                for(int x=0;x<row.Length;x++){
                    // Explorer dithers its backdrop. Distribute the sampled shades across
                    // the interior instead of repeating a single noisy pixel for a whole row.
                    int sample=y;
                    if (y>=3 && y<bounds.Height-2 && x>0 && x<span)
                    {
                        uint mix=unchecked((uint)(x*374761393+y*668265263));
                        mix=unchecked((mix^(mix>>13))*1274126177u);
                        sample=3+(int)(mix%(uint)Math.Max(1,bounds.Height-5));
                    }
                    Color l=Color.FromArgb(a[sample]),r=Color.FromArgb(b[sample]);
                    int red=(l.R*(span-x)+r.R*x+span/2)/span;
                    int green=(l.G*(span-x)+r.G*x+span/2)/span;
                    int blue=(l.B*(span-x)+r.B*x+span/2)/span;
                    row[x]=unchecked((int)0xff000000)|(red<<16)|(green<<8)|blue;
                }
                Marshal.Copy(row,0,IntPtr.Add(data.Scan0,y*data.Stride),row.Length);
            }
        }finally{bitmap.UnlockBits(data);}
        var old=Image;Image=bitmap;if(old!=null)old.Dispose();
        lastLeft=a;lastRight=b;return true;
    }

    internal static Bitmap StartIcon(IntPtr shell,Rectangle button)
    {
        if(button.IsEmpty || GetAncestor(WindowFromPoint(new Point(button.Left+button.Width/2,button.Top+button.Height/2)),2)!=shell)return null;
        using(var src=new Bitmap(button.Width,button.Height))
        {
            using(var g=Graphics.FromImage(src))g.CopyFromScreen(button.Location,Point.Empty,src.Size);
            int left=src.Width,right=-1,top=src.Height,bottom=-1;
            for(int y=2;y<src.Height-2;y++){
                Color bg=src.GetPixel(2,y);
                for(int x=3;x<src.Width-3;x++){
                    var c=src.GetPixel(x,y);
                    if(Math.Max(Math.Max(Math.Abs(c.R-bg.R),Math.Abs(c.G-bg.G)),Math.Abs(c.B-bg.B))<45){src.SetPixel(x,y,Color.Transparent);continue;}
                    left=Math.Min(left,x);right=Math.Max(right,x);top=Math.Min(top,y);bottom=Math.Max(bottom,y);
                }
            }
            if(right<=left || bottom<=top || right-left>src.Height || bottom-top>src.Height*0.8)return null;
            return src.Clone(Rectangle.FromLTRB(left,top,right+1,bottom+1),PixelFormat.Format32bppArgb);
        }
    }
    public void Dispose(){if(Image!=null)Image.Dispose();}
}
