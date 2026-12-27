// csc /nologo /debug /codepage:65001 /target:exe /main:Shutdown /win32manifest:src\app.manifest /win32icon:src\LumaPin.ico /out:tests\Shutdown.exe tests\Shutdown.cs src\*.cs
// Regression: closing an active reference window while the manager is visible can re-activate
// the manager from inside DestroyWindow. A disposed image must never be read during teardown.
// Only uses generated pixels and an isolated desktop. No clipboard, screen capture or settings writes.
using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LumaPin;

internal static class Shutdown
{
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,uint access,IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr handle,int msg,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();

    static int errors, reactivated, completed;
    static void Check(bool condition,string reason)
    {
        if(!condition)throw new InvalidOperationException(reason);
    }

    static void Exercise(int n,bool recent)
    {
        PinForm[] pins;
        HomeForm home;
        using(var app=new Desk(true,true))
        using(var image=new Bitmap(100,80))
        {
            app.KeysMap.Release();
            using(var g=Graphics.FromImage(image))g.Clear(Color.Teal);
            for(int i=0;i<n;i++)app.Pin(image,new Point(100+120*i,100),recent);
            pins=app.Pins.ToArray();
            home=app.Home;
            app.ShowHome();
            Application.DoEvents();
            if(recent)
            {
                home.Controls.OfType<Button>().Single(b=>b.AccessibleName=="最近截图").PerformClick();
                Application.DoEvents();
            }
            // WM_MOUSEACTIVATE (client-area left click) lets the passive window accept focus.
            SendMessage(pins[0].Handle,0x21,pins[0].Handle,(IntPtr)0x2010001);
            pins[0].Activate();
            Application.DoEvents();
            Check(home.Visible && pins[0].Visible && GetActiveWindow()==pins[0].Handle,
                "Regression setup requires a visible manager and an active pin.");
            home.Activated+=delegate{reactivated++;};
            // Let ApplicationContext.Dispose close the still-active image before the manager.
        }
        Application.DoEvents();
        Check(home.IsDisposed && pins.All(p=>p.IsDisposed),"A test form survived shutdown.");
        Check(Application.OpenForms.Count==0,"An unexpected form survived shutdown.");
        completed++;
    }

    static int Test()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // Mirror production error dispatch and record failures without displaying a modal message.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException+=delegate(object sender,System.Threading.ThreadExceptionEventArgs e){
            if(++errors==1)Console.WriteLine("First shutdown failure: "+e.Exception);
        };
        for(int i=0;i<18;i++)Exercise(1,false);
        for(int i=0;i<3;i++)Exercise(4,false);
        for(int i=0;i<3;i++)Exercise(2,true);
        Console.WriteLine("Completed={0}, manager reactivations={1}, UI thread exceptions={2}.",
            completed,reactivated,errors);
        if(errors>0 || completed!=24)return 1;
        Console.WriteLine("PASS shutdown with visible manager, multiple pins and history.");
        return 0;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Startup
    {
        public int cb;
        public string reserved,desktop,title;
        public int x,y,w,h,col,row,fill,flags;
        public short show,reservedSize;
        public IntPtr reservedData,stdin,stdout,stderr;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Child {public IntPtr process,thread;public int pid,tid;}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string exe,string arguments,IntPtr psec,IntPtr tsec,bool inherit,uint flags,IntPtr env,string cwd,ref Startup startup,out Child child);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h,out int code);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool GetUserObjectInformation(IntPtr h,int index,System.Text.StringBuilder text,int length,out int used);
    // A managed STA may have created an OLE window before Main, which prevents
    // SetThreadDesktop. Launch the contained STA on its private desktop instead.
    [STAThread] static int Main(string[] args)
    {
        if(args.Length==1)
        {
            var name=new System.Text.StringBuilder(512); int used;
            if(!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,name.Capacity*2,out used)
                || !args[0].StartsWith("LumaPinShutdown") || name.ToString()!=args[0])return 2;
            try { return Test(); }
            catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
        string desktop="LumaPinShutdown"+Guid.NewGuid().ToString("N");
        IntPtr d=CreateDesktop(desktop,IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
        if(d==IntPtr.Zero){Console.WriteLine("No private desktop, Win32="+Marshal.GetLastWin32Error());return 2;}
        try
        {
            Startup init=new Startup { cb=Marshal.SizeOf(typeof(Startup)),desktop=desktop };
            Child child;
            string exe=Assembly.GetExecutingAssembly().Location;
            if(!CreateProcess(exe,"\""+exe+"\" "+desktop,IntPtr.Zero,IntPtr.Zero,true,0,IntPtr.Zero,null,ref init,out child))
            {Console.WriteLine("No test process, Win32="+Marshal.GetLastWin32Error());return 2;}
            try
            {
                if(WaitForSingleObject(child.process,60000)!=0)return 3;
                int rc;
                return GetExitCodeProcess(child.process,out rc)?rc:4;
            }
            finally { CloseHandle(child.thread);CloseHandle(child.process); }
        }
        finally {CloseDesktop(d);}
    }
}
