// Run from project root using csc /codepage:65001 /target:exe /win32manifest:src\app.manifest /out:tests\CaptureTests.exe src\Capture.cs tests\CaptureTests.cs
using System;
using System.Drawing;
using System.Reflection;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LumaPin;

static class CaptureTests
{
    [DllImport("user32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError=true)] static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp);
    const int MouseDown = 0x201, MouseMove = 0x200, MouseUp = 0x202, CancelMode = 0x1F;
    static void Send(CaptureForm f, int message, int x, int y, bool held)
    {
        SendMessage(f.Handle, message, (IntPtr)(held ? 1 : 0), (IntPtr)((x & 65535) | (y << 16)));
        Application.DoEvents();
    }
    static int checks;
    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Method(CaptureForm f, string method, params object[] a)
    {
        return typeof(CaptureForm).GetMethod(method, flags).Invoke(f, a);
    }
    static T Value<T>(CaptureForm f, string name)
    {
        return (T) typeof(CaptureForm).GetField(name, flags).GetValue(f);
    }
    static void Expect(bool yes, string label)
    {
        if (!yes) throw new InvalidOperationException("FAILED " + label);
        checks++;
        Console.WriteLine("PASS " + label);
    }
    static void Mouse(CaptureForm f,string kind, int x, int y)
    {
        Method(f, "OnMouse"+kind, new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
    }
    static void Drag(CaptureForm f, int x, int y, int x2, int y2)
    {
        Mouse(f, "Down", x, y); Mouse(f, "Move", x2, y2); Mouse(f, "Up", x2, y2);
    }
    static void Key(CaptureForm f, Keys k) { Method(f, "ProcessCmdKey", new Message(), k); }
    static string verb; static Rectangle rect; static Color rgb;
    static CaptureForm Make(Bitmap b, Rectangle area, bool auto)
    {
        var form = new CaptureForm(b, area, new Rectangle(area.Left + 22, area.Top + 35, 100, 50), auto);
        verb = ""; rect = Rectangle.Empty; rgb = Color.Empty;
        form.Output += delegate(string s, Rectangle r, Color c)
        {
            verb = s; rect = r; rgb = c;
        };
        form.Show();
        Application.DoEvents();
        return form;
    }
    static void Draw(CaptureForm f, Bitmap dst)
    {
        using (Graphics g = Graphics.FromImage(dst))
            Method(f, "OnPaint", new PaintEventArgs(g, new Rectangle(Point.Empty, dst.Size)));
    }
    static void Region(Bitmap b, Rectangle r, string filename)
    {
        if (Environment.GetEnvironmentVariable("LUMA_CAPTURE_SKIP_PREVIEW") == "1") return;
        if (new Rectangle(Point.Empty,b.Size).Contains(r))
            using (Bitmap c = b.Clone(r, b.PixelFormat)) c.Save("tests\\Capture-" + filename + ".png");
    }

    static void Verify()
    {
        Application.EnableVisualStyles();
        var area = SystemInformation.VirtualScreen;
        Console.WriteLine("Area=" + area + " displays=" + Screen.AllScreens.Length);
        using (var b = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
        using (var render = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
        {
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.FromArgb(237, 241, 248));
                g.FillRectangle(Brushes.LightSlateGray, 100, 100, 400, 250);
                g.FillRectangle(Brushes.DarkCyan, 200, 150, 280, 35);
                g.FillEllipse(Brushes.Tomato, 100, 300, 240, 180);
            }
            b.SetPixel(0, 0, Color.Yellow);
            using (CaptureForm f = Make(b, area, true))
            {
                Console.WriteLine("Client=" + f.ClientSize + " bounds=" + f.Bounds);
                Expect(f.Bounds == area && f.ClientSize == b.Size, "virtual desktop fit");
                Mouse(f, "Move", 210, 160);
                Draw(f, render);
                Region(render, new Rectangle(0, 85, 660, 440), "lens");
                var lens = Value<Rectangle>(f, "lens");
                Expect(Value<Rectangle>(f,"monitor").Contains(lens), "magnifier on monitor");
                if (Environment.GetEnvironmentVariable("LUMAPERF") == "1")
                {
                    Mouse(f,"Down",100,120);
                    Stopwatch sw = Stopwatch.StartNew();
                    for (int i=0; i<45; i++)
                    {
                        Mouse(f, "Move", 800 + i, 560 + i);
                        f.Update();
                    }
                    Console.WriteLine("Average synthetic drag latency " + sw.Elapsed.TotalMilliseconds/45 + " ms");
                    Method(f,"OnMouseDown",new MouseEventArgs(MouseButtons.Right, 1, 845, 605, 0));
                }
                int mid = area.Width/2;
                Drag(f, mid - 100, 75, mid + 99, 174);
                Expect(verb=="pin" && rect == new Rectangle(area.Left + mid - 100, area.Top + 75, 200, 100), "fast pin, across middle seam, inclusive pixels");
            }
            using (CaptureForm f = Make(b, area, false))
            {
                Drag(f, 638, 400, 160, 87);
                Expect(Value<Rectangle>(f, "pick") == new Rectangle(160, 87, 479, 314) && verb == "", "reverse drag and wait");
                Draw(f, render);
                Region(render, new Rectangle(0, 0, 950, 550), "bar");
                Expect(render.GetPixel(260, 160) == b.GetPixel(260, 160), "unscaled source");
                Expect(render.GetPixel(110, 110) != b.GetPixel(110, 110), "dimmer");
                Drag(f, 200, 170, 210, 172);
                Drag(f, 648, 402, 650, 404);
                Key(f,Keys.Right);
                Key(f,Keys.Down | Keys.Shift);
                Expect(Value<Rectangle>(f, "pick") == new Rectangle(171, 89, 481, 317), "move, edge resize, arrows, shift-resize");
                Rectangle copy=Value<Rectangle[]>(f, "buttons")[1];
                Drag(f,copy.X + 10,copy.Y + 10,copy.X + 10,copy.Y + 10);
                Expect(verb=="copy" && rect.Width==481 && rect.Height==317, "toolbar copy");
            }
            using (CaptureForm f = Make(b, area, true))
            {
                Key(f, Keys.R); Key(f, Keys.Enter);
                Expect(verb=="pin" && rect == new Rectangle(area.Left + 22, area.Top + 35, 100, 50), "last area & Enter");
            }
            using (CaptureForm f = Make(b, area, false))
            {
                Drag(f, area.Width+30, area.Height+30, area.Width-32, area.Height-63);
                Expect(Value<Rectangle>(f, "monitor").Contains(Value<Rectangle>(f, "panel")), "toolbar in monitor");
                Key(f, Keys.Control | Keys.S);
                Expect(verb=="save" && rect == new Rectangle(area.Right-32, area.Bottom-63, 32, 63), "clip corner and save");
            }
            using (CaptureForm f = Make(b, area, false))
            {
                Mouse(f, "Move", 0,0);
                Draw(f, render);
                Key(f,Keys.C);
                Expect(verb=="color" && rgb.ToArgb()==Color.Yellow.ToArgb(), "exact top left pixel color");
            }
            using (CaptureForm f = Make(b, area, true))
            {
                Key(f, Keys.Control | Keys.A);
                Key(f, Keys.E);
                Expect(verb=="edit" && rect == area, "all displays then annotate");
            }
            using (CaptureForm f = Make(b, area, true))
            {
                Key(f, Keys.A);
                Key(f, Keys.Escape);
                Expect(verb == "", "Esc never outputs");
            }
            // Native mouse messages exercise WinForms mouse capture and release ordering.
            using (CaptureForm f = Make(b, area, true))
            {
                Send(f, MouseDown, 40, 50, true);
                Send(f, MouseMove, 100, 100, true);
                Expect(f.Capture && Value<bool>(f, "dragging"), "drag starts with mouse capture");
                Send(f, CancelMode, 0, 0, false);
                Send(f, MouseMove, 401, 401, false);
                Expect(!f.Capture && !Value<bool>(f, "dragging") && verb=="", "capture loss cancels interrupted drag");
                Send(f, MouseDown, 410, 415, true);
                Send(f, MouseMove, 510, 520, true);
                Send(f, MouseUp, 510, 520, false);
                Expect(verb=="pin" && rect == new Rectangle(area.Left+410, area.Top+415, 101, 106), "fresh drag after WM_CANCELMODE uses its own origin");
            }
            using (CaptureForm f = Make(b, area, false))
            {
                Send(f, MouseDown, 80, 90, true);
                Send(f, MouseMove, 320, 310, true);
                Send(f, MouseUp, 320, 310, false);
                var expected = new Rectangle(80, 90, 241, 221);
                Expect(Value<bool>(f, "ready") && Value<Rectangle>(f, "pick")==expected, "normal manual mouse up retains selection");
                Send(f, MouseDown, 135, 175, true);
                Send(f, MouseMove, 155, 190, true);
                Send(f, CancelMode, 0, 0, false);
                Expect(Value<bool>(f, "ready") && Value<Rectangle>(f, "pick")==expected && !Value<bool>(f, "dragging"), "interrupted move restores previous rectangle");
                Send(f, MouseDown, 380, 110, true);
                Send(f, MouseMove, 405, 175, true);
                Send(f, CancelMode, 0, 0, false);
                Expect(Value<bool>(f, "ready") && Value<Rectangle>(f, "pick")==expected, "interrupted replacement restores previous rectangle");
                var button = Value<Rectangle[]>(f, "buttons")[1];
                int x = button.X+button.Width/2, y = button.Y+button.Height/2;
                Send(f, MouseDown, x, y, true);
                Expect(Value<int>(f,"pressed")==1 && f.Capture, "toolbar button pressed");
                Send(f, CancelMode, 0, 0, false);
                Send(f, MouseUp, x, y, false);
                Expect(verb=="" && Value<int>(f,"pressed")==-1, "interrupted toolbar click has no output");
                Send(f, MouseDown, x, y, true);
                Send(f, MouseUp, x, y, false);
                expected.Offset(area.Location);
                Expect(verb=="copy" && rect==expected, "fresh toolbar click delivers original selection");
            }
            using (var background = new Form())
            using (var button = new Button())
            {
                var screen = Screen.PrimaryScreen.Bounds;
                background.StartPosition = FormStartPosition.Manual;
                background.FormBorderStyle = FormBorderStyle.None;
                background.Bounds = new Rectangle(screen.Left + 10, screen.Top + 20, 600, 380);
                button.Bounds = new Rectangle(50, 60, 135, 45);
                background.Controls.Add(button);
                background.Show();
                Application.DoEvents();
                using (CaptureForm f = Make(b, area, true))
                {
                    // Constructor explicitly skips local-process windows, so provide our test handle
                    // as the sole candidate without starting another application.
                    var candidates = Value<System.Collections.IList>(f,"windows");
                    Type itemType = candidates.GetType().GetGenericArguments()[0];
                    object candidate = Activator.CreateInstance(itemType);
                    itemType.GetField("Handle").SetValue(candidate,background.Handle);
                    var local = background.Bounds;
                    local.Offset(-area.X, -area.Y);
                    itemType.GetField("Area").SetValue(candidate, local);
                    candidates.Clear(); candidates.Add(candidate);
                    Point p = button.PointToScreen(new Point(10,10));
                    p.Offset(-area.X, -area.Y);
                    Mouse(f,"Move",p.X,p.Y);
                    var cell = button.RectangleToScreen(button.ClientRectangle);
                    cell.Offset(-area.X, -area.Y);
                    Expect(Value<Rectangle>(f,"pick")==cell,"native child detection");
                    Key(f, Keys.Tab);
                    Expect(Value<Rectangle>(f,"pick")==local,"Tab selects parent");
                    Drag(f,p.X,p.Y,p.X,p.Y);
                    Expect(verb=="pin" && rect==background.Bounds,"click pins selected parent");
                }
            }
            var negative = new Rectangle(-area.Width/2, -100, area.Width, area.Height);
            using (CaptureForm f = Make(b, negative, true))
            {
                Drag(f, 0, 0, 15, 9);
                Expect(verb=="pin" && rect==new Rectangle(negative.Left, -100, 16, 10), "negative virtual origin");
            }
        }
    }
    [MTAThread]
    static int Main()
    {
        var home = GetThreadDesktop(GetCurrentThreadId());
        var desk = CreateDesktop("LumaPinSynthetic" + Guid.NewGuid().ToString("N"), IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
        if (desk == IntPtr.Zero || !SetThreadDesktop(desk))
        {
            Console.WriteLine("Separate test desktop unavailable. Win32=" + Marshal.GetLastWin32Error());
            return 2;
        }
        try { Verify(); Console.WriteLine("PASS total " + checks); return 0; }
        catch (Exception ex) { Console.WriteLine(ex.ToString()); return 1; }
        finally { SetThreadDesktop(home); CloseDesktop(desk); }
    }
}
