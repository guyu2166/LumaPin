// Compile from project root using csc /main:Integration /target:exe /win32manifest:src\app.manifest /win32icon:src\LumaPin.ico /codepage:65001 /out:tests\Integration.exe src\*.cs tests\Integration.cs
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
static class Integration
{
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,uint access,IntPtr security);

    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr handle,int msg,IntPtr wp,IntPtr lp);
    static int count;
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
    static Color Sample(int x,int y) { return Color.FromArgb(x%256,y%256,(x*31+y*27)%256); }
    static Bitmap Frame(Rectangle area)
    {
        Bitmap b=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
        using(Graphics g=Graphics.FromImage(b))g.Clear(Color.Navy);
        for(int y=60;y<360;y++)for(int x=40;x<500;x++)b.SetPixel(x,y,Sample(x,y));
        return b;
    }
    static bool PixelMatch(Bitmap b,Rectangle local)
    {
        if(b.Size!=local.Size)return false;
        for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++)
            if(b.GetPixel(x,y).ToArgb()!=Sample(x+local.X,y+local.Y).ToArgb())return false;
        return true;
    }
    static void ImagingTests()
    {
        Color c;
        Check(Imaging.ParseColor(" #1A2 ",out c) && Imaging.Hex(c)=="#11AA22","compact HTML color");
        Check(Imaging.ParseColor("rgb( 09, 255, 07 )",out c) && Imaging.Hex(c)=="#09FF07","rgb triplet");
        Check(!Imaging.ParseColor("rgb(0,0,256)",out c) && !Imaging.ParseColor("#abcd",out c),"reject malformed color");
        using(Bitmap color=Imaging.TextImage("#23588b"))Check(Imaging.Hex(color.GetPixel(40,40))=="#23588B","color swatch pixels");
        using(Bitmap txt=Imaging.TextImage("合成测试图片\nTest note"))
        {
            int contrast=0;
            for(int y=0;y<txt.Height;y++)for(int x=0;x<txt.Width;x++)if(txt.GetPixel(x,y).R<145)contrast++;
            Check(contrast>30,"text image rasterizes");
        }
        bool rejected=false;
        try {using(Bitmap text=Imaging.TextImage(new string('X',12001))){}}
        catch(InvalidOperationException){rejected=true;}
        Check(rejected,"text length limit");
        Rectangle shifted=new Rectangle(-800,-40,640,400);
        using(Bitmap b=Frame(shifted))
        {
            Rectangle local=new Rectangle(78,100,128,81);
            Rectangle absolute=local; absolute.Offset(shifted.Location);
            using(Bitmap section=Imaging.Section(b,shifted,absolute))Check(PixelMatch(section,local),"negative screen origin");
            rejected=false;
            try { using(Bitmap section=Imaging.Section(b,shifted,new Rectangle(-801,-40,1,2))){} }
            catch(InvalidOperationException){rejected=true;}
            Check(rejected,"out-of-range section rejected");
        }
    }
    static void Draw(Form f,string path){
        f.Show(); Application.DoEvents();
        using(Bitmap b=new Bitmap(f.Width,f.Height)){
            f.DrawToBitmap(b,new Rectangle(Point.Empty,f.Size));
            b.Save("tests\\"+path+".png",ImageFormat.Png);
        }
    }
    static void Test()
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Check(Hotkeys.Standard().All(Hotkeys.Valid)&&Hotkeys.Standard().Distinct().Count()==5,"distinct default shortcuts");
        Check(Hotkeys.Valid(Keys.F1)&&Hotkeys.Valid(Keys.Control|Keys.D8)&&!Hotkeys.Valid(Keys.A)&&!Hotkeys.Valid(Keys.Shift|Keys.W),"shortcut validation");
        Check(Hotkeys.Label(Keys.Control|Keys.Alt|Keys.D8)=="Ctrl + Alt + 8","shortcut text");
        ImagingTests();
        Rectangle area=SystemInformation.VirtualScreen;
        Console.WriteLine("Isolated screen "+area+" count="+Screen.AllScreens.Length);
        using(Desk app=new Desk(true,true))
        {
            Draw(app.Home,"Home");
            using(OptionsForm opt=new OptionsForm(app.KeysMap,app.Logo)) Draw(opt,"Options");
            app.Home.Hide();
            var keys=app.KeysMap;
            Check(keys.Active.Any(active=>active),"RegisterHotKey on test desktop");
            var initial=(Keys[])keys.Current.Clone();
            var bad=(Keys[])initial.Clone(); bad[1]=bad[0]; bool rejected=false;
            try {keys.Change(bad,false,false);}catch(InvalidOperationException){rejected=true;}
            Check(rejected&&keys.Current.SequenceEqual(initial)&&keys.Remember,"reject duplicate shortcut without changing settings");
            keys.Release();Check(!keys.Active.Any(registered=>registered),"suspend shortcuts while editing");
            keys.Resume();Check(keys.Active.Any(registered=>registered),"resume shortcuts on settings close");
            app.BeginCapture(Frame(area),area,true); Application.DoEvents();
            var f=Application.OpenForms.OfType<CaptureForm>().Single();
            Check(f.Bounds==area&&f.ClientSize==area.Size,"overlay fits virtual screen");
            Drag(f,80,100,315,233);
            Check(f.IsDisposed&&app.Pins.Count==1&&app.Recent.Count==1,"quick selection -> pin + history");
            PinForm p=app.Pins[0];
            Rectangle a=new Rectangle(80,100,236,134);
            using(Bitmap snapshot=p.Snapshot())Check(PixelMatch(snapshot,a),"exact pixels through complete selection and pin path");
            Check(p.TopMost&&p.Visible&&p.Size==new Size(a.Width+2,a.Height+2),"floating window size and topmost");
            app.BeginCapture(Frame(area),area,true); Application.DoEvents();
            app.Execute(0);Application.DoEvents();
            Check(!Application.OpenForms.OfType<CaptureForm>().Any()&&app.Pins.Count==1,"repeated shortcut cancels capture");
            Check(PixelMatch(app.Recent[0].Image,a),"independent history image");
            Size before=p.Size;
            Msg(p,0x20a,120<<16,p.Left+80,p.Top+60);
            Check(p.Width>before.Width&&p.Height>before.Height,"mouse wheel zoom");
            using(Bitmap snapshot=p.Snapshot())Check(PixelMatch(snapshot,a),"zoom preserves source pixels");
            p.SetPass(true); app.Execute(4);Check(!p.IsPass,"restore mouse input globally");
            app.BeginCapture(Frame(area),area,false);Application.DoEvents();
            var second=Application.OpenForms.OfType<CaptureForm>().Single();
            Drag(second,364,292,150,109);
            Check(second.Visible&&app.Pins.Count==1,"manual selection holds for toolbar");
            Rectangle[] buttons=(Rectangle[])typeof(CaptureForm).GetField("buttons",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(second);
            Rectangle pin=buttons[0];int u=pin.Left+pin.Width/2,v=pin.Top+pin.Height/2;
            Drag(second,u,v,u,v);
            Check(second.IsDisposed&&app.Pins.Count==2&&app.Recent.Count==2,"toolbar pin + history");
            using(Bitmap snapshot=app.Pins[0].Snapshot())Check(PixelMatch(snapshot,new Rectangle(150,109,215,184)),"reverse selection pixels");
            if(Screen.AllScreens.Length>1)
            {
                var divider=Screen.AllScreens.Select(s=>s.Bounds.Right-area.Left).FirstOrDefault(x=>x>80&&x+80<area.Width);
                if(divider>0)
                {
                    Rectangle split=new Rectangle(divider-80,115,160,126); Bitmap frame=Frame(area);
                    for(int y=split.Top;y<split.Bottom;y++)for(int x=split.Left;x<split.Right;x++)frame.SetPixel(x,y,Sample(x,y));
                    app.BeginCapture(frame,area,true);Application.DoEvents();
                    var cross=Application.OpenForms.OfType<CaptureForm>().Single();
                    Drag(cross,split.Left,split.Top,split.Right-1,split.Bottom-1);
                    using(Bitmap snapshot=app.Pins[0].Snapshot())Check(PixelMatch(snapshot,split),"pixel-perfect selection across monitor seam");
                }
            }
            if (app.Pins.Count<3)using(Bitmap additional=Frame(new Rectangle(0,0,550,400)))app.Pin(additional,new Point(10,20),true);
            app.ShowHome();Draw(app.Home,"Manager");
            app.Home.Controls.OfType<Button>().First(q=>q.AccessibleName=="最近截图").PerformClick();
            Application.DoEvents();
            Check(app.Home.Controls.OfType<Button>().Count(q=>q.AccessibleName=="重新贴出")==app.Recent.Count,"history navigation");
            int beforeRestore=app.Pins.Count;
            app.Home.Controls.OfType<Button>().First(q=>q.AccessibleName=="重新贴出").PerformClick();
            Check(app.Pins.Count==beforeRestore+1&&!app.Home.Visible,"restore from history");
            app.ShowHome();app.Home.Controls.OfType<Button>().First(q=>q.AccessibleName=="当前贴图").PerformClick();
            Check(app.Home.Controls.OfType<Button>().Any(q=>q.AccessibleName=="下一页"&&q.Visible),"additional pin page");
            app.Home.Controls.OfType<Button>().First(q=>q.AccessibleName=="下一页").PerformClick();
            app.Home.Controls.OfType<Button>().First(q=>q.AccessibleName=="关闭贴图").PerformClick();
            Check(app.Pins.Count==beforeRestore,"close from second page");
            app.Home.Hide();
            app.Pins[0].SetPass(true);
            if(keys.Active[3])
            {
                int keyId=(int)typeof(Hotkeys).GetField("BaseID",BindingFlags.Static|BindingFlags.NonPublic).GetRawConstantValue()+3;
                SendMessage(keys.Handle,0x312,(IntPtr)keyId,IntPtr.Zero);
                Application.DoEvents();
                Check(app.Pins.All(q=>!q.Visible),"WM_HOTKEY to hide all");
            }
            else { app.Execute(3);Check(app.Pins.All(q=>!q.Visible),"hide all"); }
            app.Execute(3);Check(app.Pins.All(q=>q.Visible),"show all");
            Check(app.Pins[0].IsPass,"preserve click-through on hide and show");app.Execute(4);
            using(Bitmap entry=new Bitmap(6,6))
            {
                for(int i=0;i<18;i++)app.Remember(entry,i.ToString());
                Check(app.Recent.Count==12&&app.Recent[0].Label=="17"&&app.Recent[11].Label=="6","bounded recent images");
                app.ClearHistory(); app.KeysMap.Remember=false;app.Remember(entry,"disabled");
                Check(app.Recent.Count==0,"clear history and disable recording");
            }
            foreach(PinForm q in app.Pins.ToArray())q.Close();
            Check(app.Pins.Count==0,"close removes live pins");
        }
        using(Hotkeys next=new Hotkeys(false))Check(next.Active.Any(a=>a),"shortcuts available after disposal");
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
