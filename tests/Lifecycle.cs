// Compile from project root using csc /main:Lifecycle /target:exe /win32manifest:src\app.manifest /win32icon:src\LumaPin.ico /codepage:65001 /out:tests\Lifecycle.exe src\*.cs tests\Lifecycle.cs
// No clipboard, screenshot API, or registry changes. DrawToBitmap writes only test panels. Use a separate
// non-visible desktop and inject mouse messages into this process only.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Windows.Forms;
using LumaPin;
static class Lifecycle
{
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,uint access,IntPtr security);

    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr handle,int msg,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string caption);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr root,IntPtr after,string cls,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,System.Text.StringBuilder b,int length);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint owner);
    static int count;
    static void CaptureAfterClose(Desk app){
        Rectangle screen=SystemInformation.VirtualScreen;
        Bitmap b=new Bitmap(screen.Width,screen.Height);
        using(Graphics g=Graphics.FromImage(b))g.Clear(Color.SkyBlue);
        int before=app.Pins.Count,dialogs=0;
        using(Timer timer=new Timer{Interval=50}){
            timer.Tick+=delegate{
                IntPtr h=FindWindow("#32770","浮贴");uint owner;
                if(h==IntPtr.Zero || GetWindowThreadProcessId(h,out owner)==0 ||
                   owner!=(uint)System.Diagnostics.Process.GetCurrentProcess().Id)return;
                timer.Stop();dialogs++;
                IntPtr text=IntPtr.Zero;
                while((text=FindWindowEx(h,text,"Static",null))!=IntPtr.Zero){
                    var value=new System.Text.StringBuilder(512);GetWindowText(text,value,value.Capacity);
                    if(value.Length>0)Console.WriteLine("Captured error: "+value);
                }
                SendMessage(FindWindowEx(h,IntPtr.Zero,"Button",null),0xF5,IntPtr.Zero,IntPtr.Zero);
            };
            timer.Start();
            app.BeginCapture(b,screen,true);Application.DoEvents();
            var overlay=Application.OpenForms.OfType<CaptureForm>().Single();
            Drag(overlay,100,111,290,260);Application.DoEvents();
            timer.Stop();
            Console.WriteLine("Error dialogs={0}, new pins={1}",dialogs,app.Pins.Count-before);
            Check(dialogs==0&&app.Pins.Count==before+1,"WM_CLOSE then quick capture returns a pin with no error dialog");
            using(Bitmap sample=app.Pins[0].Snapshot())
                Check(sample.Width==191 && sample.Height==150 && sample.GetPixel(0,0).ToArgb()==Color.SkyBlue.ToArgb(),"correct pixels after WM_CLOSE");
            app.Pins[0].Close();app.ClearHistory();
        }
    }
    static void Check(bool condition,string what)
    {
        if(!condition)throw new InvalidOperationException("FAILED "+what);
        Console.WriteLine("PASS "+what);count++;
    }
    static void Msg(Control c,int message,int state,int x,int y)
    {
        SendMessage(c.Handle,message,(IntPtr)state,(IntPtr)((x&65535)|(y<<16)));
        Application.DoEvents();
    }
    static void Drag(Control c,int x,int y,int x2,int y2)
    {
        Msg(c,0x201,1,x,y); Msg(c,0x200,1,x2,y2); Msg(c,0x202,0,x2,y2);
    }
    static void Test(){
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        using(Desk app=new Desk(true,true)){
            app.ShowHome();Application.DoEvents();
            // Two requests arriving before the delay elapses should cancel each other.
            app.Execute(0); app.Execute(0);
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var pending=(Timer)typeof(Desk).GetField("delay",flags).GetValue(app);
            Check(!pending.Enabled&&!(bool)typeof(Desk).GetField("busy",flags).GetValue(app),
                "second request cancels a pending capture before screen access");
            app.ShowHome();Application.DoEvents();
            var panel=app.Home;
            panel.FormClosing+=delegate(object s,FormClosingEventArgs e){Console.WriteLine("Closing reason "+e.CloseReason+" canceled="+e.Cancel);};
            panel.Disposed+=delegate{Console.WriteLine("Initial panel disposed");};
            Check(panel.Visible,"initial dashboard visible");
            SendMessage(panel.Handle,0x10,IntPtr.Zero,IntPtr.Zero);
            Application.DoEvents();
            Console.WriteLine("After WM_CLOSE: visible={0}, disposed={1}, handle={2}",panel.Visible,panel.IsDisposed,panel.IsHandleCreated);
            CaptureAfterClose(app);
            app.ShowHome(); Application.DoEvents();
            Check(app.Home.Visible&&!app.Home.IsDisposed,"reopen panel after WM_CLOSE");
            Check(panel==app.Home,"WM_CLOSE only hides manager, matching title-bar close");
            for(int k=0;k<5;k++){
                app.Home.Close();Application.DoEvents();
                Check(!app.Home.Visible&&!app.Home.IsDisposed,"Alt+F4 style close sends panel to tray");
                app.ShowHome();Application.DoEvents();
                Check(app.Home.Visible,"tray opens manager again");
            }
            // Simulate disposal independently from WM_CLOSE. Commands must still work.
            app.Home.Dispose();
            Rectangle screen=SystemInformation.VirtualScreen;
            Bitmap b=new Bitmap(screen.Width,screen.Height);
            using(Graphics g=Graphics.FromImage(b))g.Clear(Color.Coral);
            app.BeginCapture(b,screen,true);Application.DoEvents();
            var overlay=Application.OpenForms.OfType<CaptureForm>().Single();
            Drag(overlay,60,70,220,206);
            Check(overlay.IsDisposed&&app.Pins.Count==1,"capture routed after panel disposal");
            using(Bitmap snap=app.Pins[0].Snapshot()){
                Check(snap.Width==161&&snap.Height==137&&snap.GetPixel(17,25).ToArgb()==Color.Coral.ToArgb(),"same pixels after disposal");
            }
            app.ShowHome();Application.DoEvents();
            Check(app.Home.Visible&&!app.Home.IsDisposed&&app.Home!=panel,"recreate manager after disposal");
            Check(app.Recent.Count==1&&app.Pins[0].Visible,"preserve pins and history across manager recreation");
            app.Home.Controls.OfType<Button>().First(q=>q.AccessibleName.StartsWith("关闭面板")).PerformClick();
            Check(!app.Home.Visible&&!app.Home.IsDisposed,"close button keeps dashboard available");
            foreach(PinForm pin in app.Pins.ToArray())pin.Close();
        }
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
                || !args[0].StartsWith("LumaPinTest") || name.ToString()!=args[0])return 2;
            try { Test();Console.WriteLine("PASS total "+count);return 0; }
            catch(Exception ex){Console.WriteLine(ex);return 1;}
        }
        string desktop="LumaPinTest"+Guid.NewGuid().ToString("N");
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
