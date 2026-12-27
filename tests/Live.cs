// Local smoke test. The only comparison is a generated target. No image is written or copied.
using System;
using System.Linq;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading;
using LumaPin;
static class Live {
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr handle,int msg,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    static void Pump(int ms){
        Stopwatch t=Stopwatch.StartNew();do {Application.DoEvents();Thread.Sleep(4);}while(t.ElapsedMilliseconds<ms);
    }
    static void Mouse(Form f,int kind,Point pt){
        Point p=f.PointToClient(pt);SendMessage(f.Handle,kind,(IntPtr)(kind==0x202?0:1),(IntPtr)((p.Y<<16)|(p.X&65535)));
    }
    [STAThread]static int Main(){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        IntPtr original=GetForegroundWindow();
        try{
            using(Desk app=new Desk(true,true))
            using(Form target=new Form()){
                for(int i=0;i<5;i++)Console.WriteLine("{0} registered {1}",app.KeysMap.Text(i),app.KeysMap.Active[i]);
                if(!app.KeysMap.Active[0])return 3;
                var primary=Screen.PrimaryScreen.Bounds;
                int x=primary.Right-120,y=primary.Top+124;
                if(!Screen.AllScreens.Any(sc=>sc.Bounds.Contains(x+239,y+140)))x-=300;
                target.AutoScaleMode=AutoScaleMode.None;target.StartPosition=FormStartPosition.Manual;
                target.FormBorderStyle=FormBorderStyle.None;target.ShowInTaskbar=false;target.TopMost=true;
                target.Bounds=new Rectangle(x-12,y-12,264,164);
                Color a=Color.FromArgb(17,127,109),b=Color.FromArgb(243,195,81);
                target.Paint+=delegate(object s,PaintEventArgs e){
                    e.Graphics.Clear(a);
                    using(Brush brush=new SolidBrush(b))e.Graphics.FillRectangle(brush,68,31,106,104);
                };
                target.Show();target.Activate();Pump(155);
                if(WindowFromPoint(new Point(x+22,y+22))!=target.Handle){Console.WriteLine("Test target not available");return 4;}
                var startWin=GetForegroundWindow();Console.WriteLine("Focus before: target={0}, original={1}",startWin==target.Handle,startWin==original);
                Stopwatch t=Stopwatch.StartNew();
                int first=(int)typeof(Hotkeys).GetField("BaseID",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetRawConstantValue();
                SendMessage(app.KeysMap.Handle,0x312,(IntPtr)first,IntPtr.Zero);
                while(t.ElapsedMilliseconds<2300 && !Application.OpenForms.OfType<CaptureForm>().Any())Pump(8);
                var f=Application.OpenForms.OfType<CaptureForm>().SingleOrDefault();
                if(f==null)throw new Exception("Overlay is missing");
                Console.WriteLine("Overlay bounds={0} focus={1}",f.Bounds,GetForegroundWindow()==f.Handle);
                f.Output+=delegate(string v,Rectangle rect, Color c){ Console.WriteLine("Selected "+v+" "+rect); };
                Console.WriteLine("Overlay ready {0} ms",t.ElapsedMilliseconds);
                Mouse(f,0x201,new Point(x,y));Mouse(f,0x200,new Point(x+239,y+139));Mouse(f,0x202,new Point(x+239,y+139));Pump(55);
                var pin=app.Pins.SingleOrDefault(); if(pin==null)throw new Exception("Missing pin, overlay closed? "+f.IsDisposed);
                int wrong=0;
                using(Bitmap result=pin.Snapshot()){
                    if(result.Width!=240||result.Height!=140)throw new Exception("Wrong size "+result.Size+" pos "+pin.Location);
                    for(int j=0;j<140;j++)for(int i=0;i<240;i++){
                        Color expected=i>=56&&i<162&&j>=19&&j<123?b:a;
                        if(result.GetPixel(i,j).ToArgb()!=expected.ToArgb())wrong++;
                    }
                }
                bool focus=GetForegroundWindow()==startWin;Console.WriteLine("After: pin={0} original={1} target={2} null={3}",GetForegroundWindow()==pin.Handle,GetForegroundWindow()==original,GetForegroundWindow()==target.Handle,GetForegroundWindow()==IntPtr.Zero);
                Console.WriteLine("Topmost={0} | Test focus retained={1} | Screens touched={2}",pin.TopMost,focus,Screen.AllScreens.Count(sc=>sc.Bounds.IntersectsWith(pin.Bounds)));
                Console.WriteLine("Generated target 240x140, mismatching pixels = {0} / 33600",wrong);
                bool good=pin.TopMost&&pin.Visible&&wrong==0;
                pin.Close();app.ClearHistory();
                return good?0:5;
            }
        }catch(Exception ex){Console.WriteLine(ex);return 1;}
        finally{if(original!=IntPtr.Zero)SetForegroundWindow(original);}
    }
}
