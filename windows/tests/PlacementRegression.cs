using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class PlacementRegression
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,uint access,IntPtr security);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Startup { public int Size;public string Reserved,Desktop,Title;public int X,Y,W,H,Cols,Rows,Fill,Flags;public short Show,ReservedSize;public IntPtr Bytes,Input,Output,Error; }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo {public IntPtr Process,Thread;public int Pid,Tid;}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateProcess(string exe,string args,IntPtr p,IntPtr t,bool inherit,int flags,IntPtr env,string cwd,ref Startup startup,out ProcessInfo info);
    [DllImport("kernel32.dll")] static extern void CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle,uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr handle,out int code);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr handle);
    static readonly uint pid=(uint)Process.GetCurrentProcess().Id;
    static Form Window(string title,Rectangle bounds)
    {
        var form=new Form{Text=title,StartPosition=FormStartPosition.Manual,Bounds=bounds};
        form.Show();Application.DoEvents();return form;
    }
    static void Scan(WindowDesktop desktop,params Form[] forms)
    {
        foreach(var form in forms)
            desktop.ObserveWindow(form.Handle,pid,"SameWindowClass",form.Text,Screen.AllScreens,IntPtr.Zero,new HashSet<string>());
        desktop.FinishScan(new HashSet<IntPtr>(forms.Select(f=>f.Handle)));
    }
    static void Equal(Rectangle expected,Form form,string label)
    {
        if(form.Bounds!=expected)throw new Exception(label+" expected "+expected+" got "+form.Bounds);
        Console.WriteLine(label+" passed");
    }
    [STAThread] public static void Main(string[] args)
    {
        if(args.Length==0){
            var name="UltraSplit-Placement-"+Guid.NewGuid().ToString("N");
            var desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
            if(desktop==IntPtr.Zero)throw new Exception("Cannot create private desktop");
            try{
                var si=new Startup{Size=Marshal.SizeOf(typeof(Startup)),Desktop=name};ProcessInfo pi;
                if(!CreateProcess(Application.ExecutablePath,"test --child",IntPtr.Zero,IntPtr.Zero,true,0,IntPtr.Zero,null,ref si,out pi))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                CloseHandle(pi.Thread);
                try{WaitForSingleObject(pi.Process,30000);int code;GetExitCodeProcess(pi.Process,out code);Environment.ExitCode=code;}finally{CloseHandle(pi.Process);}
            }finally{CloseDesktop(desktop);}
            return;
        }
        var key=@"Software\UltraSplit-PlacementTest-"+Guid.NewGuid().ToString("N");
        try {
            var area=Screen.PrimaryScreen.WorkingArea;
            var one=new Rectangle(area.Left+50,area.Top+80,340,220);
            var two=new Rectangle(area.Left+area.Width/2+30,area.Top+120,430,270);
            var chosen=new Rectangle(area.Left+180,area.Top+160,380,240);
            using(var a=Window("Budget - Browser",one))
            using(var b=Window("Calendar - Browser",two))
            {
                using(var first=new WindowDesktop(key)){Scan(first,a,b);a.Text="Invoices - Browser";Scan(first,a,b);}
                a.Bounds=chosen;
                using(var next=new WindowDesktop(key)){
                    Scan(next,b,a);
                    Equal(chosen,a,"Startup kept existing user position");Equal(two,b,"Startup kept second window");
                    b.Close();Scan(next,a);
                    using(var extra=Window("Calendar - Browser",one))
                    {
                        Scan(next,a,extra);Thread.Sleep(1100);Scan(next,a,extra);
                        Equal(one,extra,"New window in already-open app stayed in place");
                        extra.Bounds=two;Scan(next,a,extra);
                    }
                    a.Close();Scan(next);
                    using(var reopenedB=Window("Calendar - Browser",one))
                    using(var reopenedA=Window("Loading",two)){
                        Scan(next,reopenedB,reopenedA);
                        Thread.Sleep(1050);
                        reopenedA.Text="Budget - Browser";Scan(next,reopenedB,reopenedA);
                        Equal(two,reopenedB,"Second window reopened first");
                        Equal(chosen,reopenedA,"First window reopened second using prior title");
                        reopenedA.Text="Shared";reopenedB.Text="Shared";Scan(next,reopenedB,reopenedA);
                    }
                    Scan(next);
                    using(var ambiguous=Window("Shared",one)){
                        Scan(next,ambiguous);Thread.Sleep(4100);Scan(next,ambiguous);
                        Equal(one,ambiguous,"Ambiguous identity left in place");
                    }
                }
            }
        } finally {Registry.CurrentUser.DeleteSubKeyTree(key,false);}
    }
}
