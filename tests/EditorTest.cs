using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Linq;
using System.Runtime.InteropServices;
namespace LumaPin
{
    class EditorTest
    {
        static EditorForm editor;
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static object Get(string name){return editor.GetType().GetField(name,flags).GetValue(editor);}
        static object Call(string name,params object[] args){return editor.GetType().GetMethod(name,flags).Invoke(editor,args);}
        static void Select(string name)
        {
            Call("SelectTool",Enum.Parse(Get("selected").GetType(),name));
        }
        static Bitmap Current(){return (Bitmap)Get("picture");}
        static void Drag(string name,int x,int y,int x2,int y2)
        {
            Select(name);
            PointF offset=(PointF)editor.GetType().GetProperty("Offset",flags).GetValue(editor,null);
            int left=(int)offset.X,top=(int)offset.Y;
            Control view=(Control)Get("view");
            Call("StartStroke",view,new MouseEventArgs(MouseButtons.Left,1,left+x,top+y,0));
            Call("MoveStroke",view,new MouseEventArgs(MouseButtons.Left,1,left+x2,top+y2,0));
            Call("EndStroke",view,new MouseEventArgs(MouseButtons.Left,1,left+x2,top+y2,0));
        }
        static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("OK "+name);}
        static void SaveView(string name)
        {
            using(Bitmap b=new Bitmap(editor.Width,editor.Height))
            {editor.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size)); b.Save("tests\\Editor"+name+".png");}
        }
        static void Travel(bool undo) { Call("Travel",Get(undo?"past":"future"),Get(undo?"future":"past")); }
        static bool Same(Bitmap a,Bitmap b)
        {
            if(a.Size!=b.Size)return false;
            for(int i=0;i<a.Width;i++)for(int j=0;j<a.Height;j++)
                if(a.GetPixel(i,j)!=b.GetPixel(i,j))return false;
            return true;
        }
        static void Test()
        {
            Application.EnableVisualStyles();
            using(Bitmap b=new Bitmap(840,308))
            {
                using(Graphics g=Graphics.FromImage(b))
                {
                    g.Clear(Color.White);
                    using(Font f=new Font("Microsoft YaHei UI",18))g.DrawString("Q4 · 变化趋势与分析",f,Brushes.DarkSlateGray,38,24);
                    for(int i=0;i<4;i++)g.DrawLine(Pens.LightGray,50,96+i*50,780,96+i*50);
                    using(Pen pen=new Pen(Color.Teal,5))
                    g.DrawCurve(pen,new Point[]{new Point(52,221),new Point(190,127),new Point(312,187),new Point(427,139),new Point(588,87),new Point(777,121)});
                }
                using(editor=new EditorForm(b,true))
                {
                    editor.Location=new Point(-15000,-15000);editor.ShowInTaskbar=false;editor.Show();Application.DoEvents();
                    SaveView("Initial");
                    foreach(string tool in new string[]{"Box","Oval","Arrow","Line","Pen","Highlighter","Number","Mosaic","Blur","Crop"})
                    {
                        Drag(tool,60,90,280,210);
                        Check(!Same(Current(),b),tool+" changed");
                        Travel(true);Check(Same(Current(),b),tool+" undo");
                        Travel(false);Check(!Same(Current(),b),tool+" redo");
                        Travel(true);
                    }
                    Drag("Box",29,17,350,76);
                    Drag("Highlighter",42,51,292,51);
                    Drag("Number",364,40,364,40);
                    Drag("Arrow",503,217,582,118);
                    Drag("Oval",534,60,640,114);
                    Drag("Text",460,220,460,220);
                    ((TextBox)Get("inputBox")).Text="峰值  2026";
                    Call("CommitText");
                    Check(Current().GetPixel(29,28).R>190,"box pixels");
                    SaveView("Marked");
                    Drag("Crop",20,10,620,310);
                    Check(Current().Size==new Size(600,298),"cropped size");
                    Drag("Erase",9,11,9,69);
                    Check(Current().GetPixel(9,27)==b.GetPixel(29,37),"eraser after crop");
                    Travel(true);Travel(true);
                    Check(Current().Size==b.Size,"cropping undo");
                    editor.Width=editor.MinimumSize.Width;SaveView("Minimum");
                    using(Bitmap before=(Bitmap)Current().Clone())
                    {
                        Action<string,Bitmap> fail=delegate {throw new InvalidOperationException("Simulated output error");};
                        editor.Output+=fail;
                        foreach(string action in new string[]{"copy","save"})
                        {
                            bool threw=false;
                            try{Call("Emit",action);}
                            catch(TargetInvocationException ex){threw=ex.InnerException is InvalidOperationException;}
                            Check(threw && editor.Visible && Same(before,Current()),action+" error leaves editor open and marks unchanged");
                        }
                        editor.Output-=fail;
                    }
                    int n=0;
                    editor.Output+=delegate(string a,Bitmap v){
                        n++;Check((a=="save"||a=="apply") && Same(v,Current()),"Output "+a);
                    };
                    Call("Emit","save");Check(editor.Visible,"save keeps open");
                    Call("Emit","apply");Check(!editor.Visible && n==2,"apply closes");
                }
                using(Bitmap img=new Bitmap(51,51))
                {
                    using(Graphics g=Graphics.FromImage(img))g.Clear(Color.Black);
                    img.SetPixel(25,25,Color.White);
                    EditorForm.Filter(img,new Rectangle(9,9,33,33),5,true);
                    Check(img.GetPixel(25,25).R>img.GetPixel(21,25).R && img.GetPixel(21,25).R>0 && img.GetPixel(25,24)==img.GetPixel(24,25) && img.GetPixel(23,25)==img.GetPixel(27,25),"Gaussian profile");
                }
                using(Bitmap img=new Bitmap(11,11))
                {
                    using(Graphics g=Graphics.FromImage(img))g.Clear(Color.Black);
                    img.SetPixel(3,3,Color.White);
                    EditorForm.Filter(img,new Rectangle(2,2,8,8),2,false);
                    Check(img.GetPixel(2,2).R==64 && img.GetPixel(3,3).R==64 && img.GetPixel(4,3).R==0,"Mosaic mean");
                }
            }
        }
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,uint access,IntPtr security);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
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
            try { Test();return 0; }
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

}
