using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Reflection;
using LumaPin;

internal static class PinTest
{
    private const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetStyle(IntPtr h, int n);
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetFocus();
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    static int checks;
    private static void Check(bool ok, string info)
    {
        if (!ok) throw new Exception("FAIL: " + info);
        Console.WriteLine("PASS: " + info); checks++;
    }

    private static void Press(PinForm pin, Keys key)
    {
        object[] args = { new Message(), key };
        if (!((bool)typeof(PinForm).GetMethod("ProcessCmdKey", flags).Invoke(pin,args)))
            throw new Exception("Key not handled: " + key);
        Application.DoEvents();
    }

    private static void Mouse(PinForm pin, int msg, int buttons, int x, int y)
    {
        SendMessage(pin.Handle, msg, (IntPtr)buttons, (IntPtr)(x | (y << 16)));
        Application.DoEvents();
    }

    [STAThread]
    public static void Main() {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        try { Run(); }
        catch(Exception ex) {
            for (Exception t=ex; t!=null; t=t.InnerException) {
                Console.WriteLine(t.GetType().Name);
                Console.WriteLine(t.Message);
                Console.WriteLine(t.StackTrace);
            }
            Environment.ExitCode=1;
        }
    }
    public static void Run()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Bitmap source = new Bitmap(192, 128);
        source.SetResolution(300,300);
        for (int x = 0; x < source.Width; x++)
            for (int y = 0; y < source.Height; y++)
                source.SetPixel(x, y, Color.FromArgb(x, y, 24));
        Rectangle screen = Screen.PrimaryScreen.Bounds;
        Console.WriteLine("Synthetic bitmap on {0} screens. Primary bounds {1}", Screen.AllScreens.Length,screen);
        Point location = new Point(screen.Left + 110, screen.Top + 100);
        using(Form under = new Form())
        using (PinForm pin = new PinForm(source, location))
        {
            source.Dispose();
            string command = "";
            pin.Command += delegate(string c) { command = c; if (c=="pass") pin.SetPass(!pin.IsPass); };

            under.Text = "Synthetic input target";
            under.StartPosition = FormStartPosition.Manual;
            under.Bounds = new Rectangle(location.X - 40, location.Y-40, 300,230);
            under.ShowInTaskbar = false;
            TextBox text = new TextBox { Dock = DockStyle.Fill, Multiline = true };
            under.Controls.Add(text);
            under.Show();
            under.Activate();
            Application.DoEvents();
            text.Focus();
            Application.DoEvents();
            Console.WriteLine("Before pin show, under focused={0}, active={1}",GetForegroundWindow()==under.Handle,GetActiveWindow()==under.Handle);
            pin.Show();

            Application.DoEvents();
            Check(GetForegroundWindow()!=pin.Handle && GetActiveWindow()!=pin.Handle,"no focus stolen on show");
            IntPtr response = SendMessage(pin.Handle,0x21,pin.Handle,(IntPtr)0x2010001);
            Check(response == (IntPtr)1 && (GetStyle(pin.Handle,-20)&0x08000000)==0,"mouse activation enabled on click");

            pin.Activate();
            Application.DoEvents();
            Check(GetActiveWindow()==pin.Handle,"can activate after click");
            Mouse(pin,0x201,1,24,24); Mouse(pin,0x202,0,24,24);
            Mouse(pin,0x203,1,24,24); Mouse(pin,0x202,0,24,24);
            Check(!pin.Visible && !pin.IsDisposed,"WM double click hides without disposal");
            pin.Reveal(); Application.DoEvents();
            Console.WriteLine("Reveal: foreground pin={0} active pin={1} visible={2}",GetForegroundWindow()==pin.Handle,GetActiveWindow()==pin.Handle,pin.Visible);
            Check(pin.Visible && GetForegroundWindow()!=pin.Handle && GetActiveWindow()!=pin.Handle,"no focus stolen on reveal");
            response=SendMessage(pin.Handle,0x21,pin.Handle,(IntPtr)0x2010001);
            pin.Activate();
            Application.DoEvents();
            Check(GetActiveWindow()==pin.Handle,"revealed pin activates on next click");
            Check(pin.Visible && pin.TopMost && !pin.ShowInTaskbar, "visible, topmost, no taskbar icon");
            Check(pin.Bounds == new Rectangle(location.X-1,location.Y-1,194,130), "exact physical position and border");
            using (Bitmap b = pin.Snapshot()) Check(b.GetPixel(30,40).ToArgb()==Color.FromArgb(30,40,24).ToArgb(),"deep copy independent of source");
            using (Bitmap b = pin.Preview(88,32)) Check(b.Size == new Size(48,32),"preview aspect ratio");
            using (Bitmap b = new Bitmap(pin.Width,pin.Height))
            {
                pin.DrawToBitmap(b,pin.ClientRectangle);
                Check(b.GetPixel(31,41).ToArgb()==Color.FromArgb(30,40,24).ToArgb(),"pixel-perfect painted content");
            }

            foreach (Screen s in Screen.AllScreens)
            {
                Point target=new Point(s.WorkingArea.Left+100,s.WorkingArea.Top+110);
                pin.Location=target;
                Application.DoEvents();
                Check(pin.Location==target && pin.Size==new Size(194,130),"monitor placement "+s.Bounds);
            }
            pin.Location = new Point(location.X-1,location.Y-1);
            Mouse(pin,0x204,2,31,41);
            ContextMenuStrip menu = (ContextMenuStrip)typeof(PinForm).GetField("menu",flags).GetValue(pin);
            Check(menu.Visible && menu.Items.Count>=15,"right-click menu");
            using (Bitmap preview=new Bitmap(menu.Width,menu.Height))
            {
                menu.DrawToBitmap(preview,menu.ClientRectangle);
                preview.Save(@"tests\PinMenu.png",System.Drawing.Imaging.ImageFormat.Png);
            }
            menu.Close();
            Application.DoEvents();
            Press(pin, Keys.Control|Keys.C); Check(command=="copy","copy callback");
            Press(pin, Keys.Control|Keys.S); Check(command=="save","save callback");
            Press(pin, Keys.Control|Keys.D); Check(command=="duplicate","duplicate callback");
            Press(pin, Keys.Space); Check(command=="edit","edit callback");
            Press(pin, Keys.D2); Check(pin.ImageSize==new Size(128,192),"rotate 90");
            Press(pin, Keys.D1); Press(pin, Keys.D3);
            using (Bitmap b = pin.Snapshot()) Check(b.GetPixel(161,40).ToArgb()==Color.FromArgb(30,40,24).ToArgb(),"horizontal flip");
            Press(pin, Keys.D3);
            Press(pin, Keys.Add); Check(pin.Width>194,"keyboard zoom in");
            Press(pin, Keys.D0); Check(pin.Width==194,"1:1");
            Press(pin, Keys.Control|Keys.Subtract); Check(Math.Abs(pin.Opacity-.95)<.001,"opacity");
            Press(pin, Keys.Control|Keys.Add);
            Point start = pin.Location;
            Mouse(pin,0x201,1,32,32); Mouse(pin,0x200,1,72,52); Mouse(pin,0x202,0,32,32);
            Check(pin.Left==start.X+40 && pin.Top==start.Y+20,"WM mouse drag");
            start = pin.Location;
            Press(pin, Keys.X); Mouse(pin,0x201,1,31,41); Mouse(pin,0x200,1,101,101); Mouse(pin,0x202,0,101,101);
            Check(pin.ImageSize==new Size(70,60) && pin.Left==start.X+30 && pin.Top==start.Y+40,"WM crop");
            using (Bitmap b = pin.Snapshot()) Check(b.GetPixel(0,0).ToArgb()==Color.FromArgb(30,40,24).ToArgb(),"crop data");
            Press(pin, Keys.Control|Keys.Z); Check(pin.ImageSize==new Size(192,128) && pin.Location==start,"undo crop");
            typeof(PinForm).GetMethod("CopyColor",flags).Invoke(pin,new object[]{new Point(31,41)});
            Check(command=="color" && pin.SampleColor.ToArgb()==Color.FromArgb(30,40,24).ToArgb(),"color picker");
            Press(pin, Keys.T); Check(!pin.TopMost,"unpin");
            Press(pin, Keys.T); Check(pin.TopMost,"repin");
            Point inside = new Point(pin.Left+24,pin.Top+24);
            bool testHit = WindowFromPoint(inside)==pin.Handle;
            under.Activate(); text.Focus(); Application.DoEvents();
            pin.Activate(); Application.DoEvents();
            Check(GetActiveWindow()==pin.Handle,"pin focused before pass");
            Press(pin, Keys.P);
            Check(GetActiveWindow()==under.Handle,"yield activation to underlying window when enabling pass");
            Check(GetFocus()==text.Handle,"textbox regained keyboard focus");
            SendMessage(text.Handle, 0x102, (IntPtr)65, (IntPtr)1);
            Check(text.Text=="A","underlying textbox accepts a WM_CHAR");
            Check(pin.IsPass && (GetStyle(pin.Handle,-20)&0x80020)==0x80020,"transparent layered style");
            if (testHit) Check(WindowFromPoint(inside)!=pin.Handle,"native hit testing passes through pin");
            pin.Hide(); Application.DoEvents();
            pin.RestoreVisibility(); Application.DoEvents();
            Check(pin.IsPass && pin.Visible && GetActiveWindow()!=pin.Handle && WindowFromPoint(inside)!=pin.Handle, "global show keeps pass");
            pin.Reveal(); Application.DoEvents();
            Check(!pin.IsPass && (GetStyle(pin.Handle,-20)&0x20)==0,"input restored");
            if (testHit) Check(WindowFromPoint(inside)==pin.Handle,"native hit testing restored");
            Press(pin, Keys.Escape); Check(!pin.Visible && !pin.IsDisposed,"Esc hides");
            pin.Location = new Point(29500,29500);
            pin.Reveal(); Application.DoEvents();
            Check(pin.Visible && SystemInformation.VirtualScreen.IntersectsWith(pin.Bounds), "recover offscreen pin");
            using (Bitmap b = new Bitmap(120,60)) pin.ReplaceImage(b);
            Check(pin.ImageSize==new Size(120,60),"apply edit");

            Press(pin,Keys.Control|Keys.W); Check(pin.IsDisposed,"Ctrl+W disposes");
        }
        Console.WriteLine("All " + checks + " checks passed.");
    }
}
