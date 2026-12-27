using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LumaPin
{
    // The desktop bitmap belongs to the caller. All internal coordinates are local,
    // unscaled bitmap pixels. Convert to virtual screen coordinates only at the edges.
    internal sealed class CaptureForm : Form
    {
        public event Action<string, Rectangle, Color> Output;

        readonly Bitmap frame;
        readonly Rectangle desktop, canvas, lastArea;
        readonly bool direct;
        readonly List<Target> windows = new List<Target>();
        readonly List<Rectangle> levels = new List<Rectangle>();
        readonly Rectangle[] buttons = new Rectangle[6];
        readonly string[] labels = { "贴图", "复制", "保存", "标注", "重选", "取消" };
        readonly string[] actions = { "pin", "copy", "save", "edit", "reset", "cancel" };
        readonly Color dark = Color.FromArgb(22, 34, 48), mint = Color.FromArgb(69, 231, 201);
        readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        readonly Dictionary<string, float> scales = new Dictionary<string, float>();
        Rectangle pick, seed, panel, monitor, lens, hint, badge;
        Point cursor, origin;
        int level, hover = -1, pressed = -1;
        bool ready, dragging, moved, done;
        const int CreateBox = 16, MoveBox = 32, West = 1, North = 2, East = 4, South = 8;
        int mode;
        float dpi = 1f;

        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect
        {
            public int Left, Top, Right, Bottom;
            public Rectangle Rect { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }
        struct Target { public IntPtr Handle; public Rectangle Area; }
        delegate bool EnumWindowProc(IntPtr h, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowProc callback, IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out NativeRect rect);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint id);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref Point point);
        [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr h, Point point, uint flags);
        [DllImport("dwmapi.dll", EntryPoint="DwmGetWindowAttribute")] static extern int GetFrame(IntPtr h, int attr, out NativeRect rect, int size);
        [DllImport("dwmapi.dll", EntryPoint="DwmGetWindowAttribute")] static extern int GetCloaked(IntPtr h, int attr, out int value, int size);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr insertAfter, int x, int y, int w, int height, uint flags);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

        public CaptureForm(Bitmap full, Rectangle bounds, Rectangle last, bool fastPin)
        {
            if (full == null || full.Size != bounds.Size) throw new ArgumentException("截图与桌面尺寸不一致");
            frame = full; desktop = bounds; canvas = new Rectangle(Point.Empty, full.Size);
            lastArea = Within(last);
            direct = fastPin;
            Text = "选取截图区域";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Bounds = bounds;
            DoubleBuffered = true;
            SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            Cursor = Cursors.Cross;
            // Snapshot the Z order *before* showing our own transparent-looking overlay.
            uint own = GetCurrentProcessId();
            EnumWindows(delegate(IntPtr h, IntPtr ignored)
            {
                if (!IsWindowVisible(h) || IsIconic(h)) return true;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == own) return true;
                NativeRect r;
                int hidden;
                if (GetCloaked(h, 14, out hidden, 4) == 0 && hidden != 0) return true;
                if (GetFrame(h, 9, out r, 16) != 0 && !GetWindowRect(h, out r)) return true;
                Rectangle area = Within(r.Rect);
                if (area.Width > 2 && area.Height > 2)
                    windows.Add(new Target { Handle = h, Area = area });
                return true;
            }, IntPtr.Zero);
            UpdatePointer(LocalPoint(System.Windows.Forms.Cursor.Position), true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SetWindowPos(Handle, new IntPtr(-1), desktop.X, desktop.Y, desktop.Width, desktop.Height, 0x40);
            SetForegroundWindow(Handle);
            Activate();
            UpdatePointer(LocalPoint(System.Windows.Forms.Cursor.Position), true);
            Invalidate();
        }
        protected override void WndProc(ref Message m)
        {
            // One flat bitmap spans all monitors. Never resize it to a new DPI.
            if (m.Msg == 0x02E0) { m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { foreach (Font f in fonts.Values) f.Dispose(); fonts.Clear(); }
            base.Dispose(disposing);
        }
        static int Limit(int x, int lo, int hi) { return Math.Max(lo, Math.Min(hi, x)); }
        Point LocalPoint(Point p) { return new Point(p.X - desktop.X, p.Y - desktop.Y); }
        Point GlobalPoint(Point p) { return new Point(p.X + desktop.X, p.Y + desktop.Y); }
        Rectangle Within(Rectangle r)
        {
            r.Offset(-desktop.X, -desktop.Y);
            return Rectangle.Intersect(r, canvas);
        }
        int Px(int n) { return (int)Math.Round(n * dpi); }
        Font UiFont(int n, bool bold)
        {
            int size = Math.Max(9, Px(n));
            string key = size.ToString() + (bold ? "b" : "r");
            Font f;
            if (!fonts.TryGetValue(key, out f))
                fonts.Add(key, f = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel));
            return f;
        }
        void UseMonitor(Point p)
        {
            Point global = GlobalPoint(p);
            Screen screen = Screen.FromPoint(global);
            monitor = Within(screen.Bounds);
            if (monitor.Width < 2 || monitor.Height < 2) monitor = canvas;
            if (!scales.TryGetValue(screen.DeviceName, out dpi))
            {
                dpi = 1;
                try
                {
                    uint dx, dy;
                    if (GetDpiForMonitor(MonitorFromPoint(global, 2), 0, out dx, out dy) == 0 && dx >= 96)
                        dpi = dx / 96f;
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
                scales.Add(screen.DeviceName, dpi);
            }
            dpi = Math.Min(dpi, Math.Max(.75f, (monitor.Width - 12) / 428f));
        }
        void Detect()
        {
            level = 0;
            levels.Clear();
            foreach (Target target in windows)
            {
                if (!target.Area.Contains(cursor)) continue;
                IntPtr parent = target.Handle;
                Rectangle clipped = target.Area;
                if (clipped != canvas || monitor == canvas) levels.Add(clipped);
                for (int i = 0; i < 16; i++)
                {
                    Point p = GlobalPoint(cursor);
                    if (!ScreenToClient(parent, ref p)) break;
                    IntPtr child = ChildWindowFromPointEx(parent, p, 7);
                    NativeRect r;
                    if (child == IntPtr.Zero || child == parent || !GetWindowRect(child, out r)) break;
                    parent = child;
                    clipped = Rectangle.Intersect(clipped, Within(r.Rect));
                    if (clipped.Width < 5 || clipped.Height < 5 || !clipped.Contains(cursor)) break;
                    if (!levels.Contains(clipped) && clipped != canvas) levels.Add(clipped);
                }
                break;
            }
            levels.Reverse();
            if (!levels.Contains(monitor)) levels.Add(monitor);
            pick = levels[0];
        }
        void UpdatePointer(Point p, bool detect)
        {
            cursor = new Point(Limit(p.X, 0, canvas.Width - 1), Limit(p.Y, 0, canvas.Height - 1));
            if (!ready || dragging) UseMonitor(cursor);
            if (!ready && !dragging && detect) Detect();
            hover = ready && !dragging ? HitItem(cursor) : -1;
            Cursor = hover >= 0 ? Cursors.Hand :
                !ready || (dragging && mode == CreateBox) ? Cursors.Cross : HintCursor(dragging ? mode : HitBox(cursor));
        }
        int HitItem(Point p)
        {
            for (int i = 0; i < buttons.Length; i++) if (buttons[i].Contains(p)) return i;
            return -1;
        }
        int HitBox(Point p)
        {
            int d = Px(6), edge = 0;
            if (!Rectangle.Inflate(pick, d, d).Contains(p)) return CreateBox;
            int lx = Math.Abs(p.X - pick.Left), rx = Math.Abs(p.X - pick.Right + 1);
            int ty = Math.Abs(p.Y - pick.Top), by = Math.Abs(p.Y - pick.Bottom + 1);
            if (Math.Min(lx, rx) <= d) edge |= lx < rx ? West : East;
            if (Math.Min(ty, by) <= d) edge |= ty < by ? North : South;
            return edge == 0 ? MoveBox : edge;
        }
        static Cursor HintCursor(int side)
        {
            switch (side)
            {
                case West: case East: return Cursors.SizeWE;
                case North: case South: return Cursors.SizeNS;
                case North | West: case South | East: return Cursors.SizeNWSE;
                case North | East: case South | West: return Cursors.SizeNESW;
                case MoveBox: return Cursors.SizeAll;
                default: return Cursors.Cross;
            }
        }
        void ShiftSelection(int dx, int dy, int action)
        {
            if (action == MoveBox)
            {
                pick.X = Limit(seed.X + dx, 0, canvas.Width - seed.Width);
                pick.Y = Limit(seed.Y + dy, 0, canvas.Height - seed.Height);
                return;
            }
            int l = seed.Left, t = seed.Top, r = seed.Right, b = seed.Bottom;
            if ((action & West) != 0) l = Limit(l + dx, 0, r - 1);
            if ((action & East) != 0) r = Limit(r + dx, l + 1, canvas.Right);
            if ((action & North) != 0) t = Limit(t + dy, 0, b - 1);
            if ((action & South) != 0) b = Limit(b + dy, t + 1, canvas.Bottom);
            pick = Rectangle.FromLTRB(l, t, r, b);
        }
        void DragTo(Point p)
        {
            UpdatePointer(p, false);
            int dx = cursor.X - origin.X, dy = cursor.Y - origin.Y;
            if (mode == CreateBox)
            {
                moved |= dx != 0 || dy != 0;
                if (moved) pick = Rectangle.FromLTRB(Math.Min(cursor.X, origin.X), Math.Min(cursor.Y, origin.Y),
                    Math.Max(cursor.X, origin.X) + 1, Math.Max(cursor.Y, origin.Y) + 1);
            }
            else ShiftSelection(dx, dy, mode);
        }
        void SelectArea(Rectangle rect)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return;
            pick = rect;
            ready = true;
            dragging = false;
            pressed = -1;
            if (Capture) Capture = false;
            Point anchor = new Point(Limit(cursor.X, pick.Left, pick.Right - 1), Limit(cursor.Y, pick.Top, pick.Bottom - 1));
            UseMonitor(anchor);
            LayoutBar();
            UpdatePointer(cursor, false);
            Invalidate();
        }
        void ResetSelection()
        {
            pressed = -1; ready = dragging = false;
            if (Capture) Capture = false;
            panel = Rectangle.Empty;
            UpdatePointer(cursor, true);
            Invalidate();
        }
        void RunAction(string verb)
        {
            if (done) return;
            if (verb == "reset") { ResetSelection(); return; }
            if (verb == "cancel") { done = true; Close(); return; }
            Rectangle result = pick;
            result.Offset(desktop.Location);
            bool color = verb == "color";
            if (!color && (result.Width < 1 || result.Height < 1)) return;
            done = true;
            try
            {
                Action<string, Rectangle, Color> handler = Output;
                if (handler != null) handler(verb, color ? Rectangle.Empty : result, color ? frame.GetPixel(cursor.X, cursor.Y) : Color.Empty);
            }
            finally { Close(); }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (done) return;
            if (e.Button == MouseButtons.Right)
            {
                if (ready || dragging) ResetSelection();
                else RunAction("cancel");
                return;
            }
            if (e.Button != MouseButtons.Left || dragging) return;
            if (e.Location != cursor) UpdatePointer(e.Location, true);
            if (ready && hover >= 0) { pressed = hover; Invalidate(panel); return; }
            if (ready && panel.Contains(cursor)) return;
            if (ready && e.Clicks == 2 && pick.Contains(cursor)) { RunAction("pin"); return; }
            mode = ready ? HitBox(cursor) : CreateBox;
            seed = pick; origin = cursor;
            if (mode == CreateBox && ready) { UseMonitor(cursor); Detect(); }
            moved = false; dragging = true;
            Capture = true;
            Invalidate();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture || done || Disposing || IsDisposed) return;
            // A popup or WM_CANCELMODE can end a drag before WM_LBUTTONUP.
            // Normal release clears dragging/pressed before dropping capture.
            if (dragging)
            {
                if (ready) SelectArea(seed);
                else ResetSelection();
            }
            else if (pressed >= 0)
            {
                pressed = -1;
                Invalidate(panel);
            }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (done || cursor == e.Location) return;
            Rectangle before = pick, oldMonitor = monitor;
            int oldHover = hover;
            if (dragging) DragTo(e.Location); else UpdatePointer(e.Location, true);
            if (ready && !dragging)
            {
                if (oldHover != hover) Invalidate(panel);
                return;
            }
            if (monitor != oldMonitor) { Invalidate(); return; }
            // A drag on one display should not repaint the entire virtual desktop.
            if (before != pick)
            {
                Invalidate(Rectangle.Inflate(Rectangle.Union(before, pick), Px(7), Px(7)));
                if (!badge.IsEmpty) Invalidate(Rectangle.Inflate(badge, 2, 2));
                Invalidate(Rectangle.Inflate(BadgeBox(), 2, 2));
            }
            if (!lens.IsEmpty) Invalidate(Rectangle.Inflate(lens, 2, 2));
            Rectangle nextLens = LensBox();
            Invalidate(Rectangle.Inflate(nextLens, 2, 2));
            if (!dragging)
            {
                string instruction;
                Rectangle nextHint = HintBox(nextLens, out instruction);
                if (nextHint != hint)
                {
                    if (!hint.IsEmpty) Invalidate(Rectangle.Inflate(hint, 2, 2));
                    Invalidate(Rectangle.Inflate(nextHint, 2, 2));
                }
            }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (done || e.Button != MouseButtons.Left) return;
            if (pressed >= 0)
            {
                int index = pressed; pressed = -1;
                if (HitItem(e.Location) == index) RunAction(actions[index]);
                else Invalidate(panel);
                return;
            }
            if (!dragging) return;
            DragTo(e.Location);
            dragging = false;
            if (Capture) Capture = false;
            if (mode == CreateBox && !ready && direct && (ModifierKeys & Keys.Shift) == 0)
                RunAction("pin");
            else SelectArea(pick);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (done) return true;
            if (key == Keys.Escape) { RunAction("cancel"); return true; }
            if (key == Keys.C) { RunAction("color"); return true; }
            if (dragging) return true;
            if (key == Keys.Return || key == Keys.P) { RunAction("pin"); return true; }
            if (key == (Keys.Control | Keys.C)) { RunAction("copy"); return true; }
            if (key == (Keys.Control | Keys.S)) { RunAction("save"); return true; }
            if (key == Keys.E || key == Keys.Space) { RunAction("edit"); return true; }
            if (key == Keys.Back) { ResetSelection(); return true; }
            if (key == Keys.R) { SelectArea(lastArea); return true; }
            if (key == Keys.A || key == (Keys.Control | Keys.A))
            {
                UseMonitor(cursor);
                SelectArea(key == Keys.A ? monitor : canvas);
                return true;
            }
            if (key == Keys.Tab && !ready && levels.Count > 0)
            {
                level = (level + 1) % levels.Count; pick = levels[level]; Invalidate(); return true;
            }
            Keys k = key & Keys.KeyCode;
            int step = (key & Keys.Control) == 0 ? 1 : 10;
            int dx = k == Keys.Left ? -step : k == Keys.Right ? step : 0;
            int dy = k == Keys.Up ? -step : k == Keys.Down ? step : 0;
            if (dx != 0 || dy != 0)
            {
                if (ready)
                {
                    seed = pick;
                    ShiftSelection(dx, dy, (key & Keys.Shift) == 0 ? MoveBox : East | South);
                    SelectArea(pick);
                }
                else
                {
                    UpdatePointer(new Point(cursor.X + dx, cursor.Y + dy), true);
                    System.Windows.Forms.Cursor.Position = GlobalPoint(cursor);
                    Invalidate();
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        Rectangle Fit(int x, int y, int w, int h)
        {
            int m = Px(6);
            w = Math.Min(w, Math.Max(1, monitor.Width - m * 2));
            h = Math.Min(h, Math.Max(1, monitor.Height - m * 2));
            return new Rectangle(Limit(x, monitor.Left + m, monitor.Right - m - w),
                Limit(y, monitor.Top + m, monitor.Bottom - m - h), w, h);
        }
        void LayoutBar()
        {
            int h = Px(46), w = Px(426), margin = Px(12);
            int y = pick.Bottom + margin;
            if (y + h + margin > monitor.Bottom)
            {
                y = pick.Top - margin - h;
                if (y < monitor.Top + margin) y = Math.Min(monitor.Bottom, pick.Bottom) - margin - h;
            }
            panel = Fit(pick.Right - w, y, w, h);
            int pad = Px(5), slot = (panel.Width - 2 * pad) / 6;
            for (int i = 0; i < buttons.Length; i++)
                buttons[i] = new Rectangle(panel.X + pad + slot * i, panel.Y + pad, slot, panel.Height - pad * 2);
        }
        Rectangle LensBox()
        {
            int cell = Px(9), w = cell * 15 + Px(12), h = cell * 11 + Px(60), off = Px(24);
            int x = cursor.X + off, y = cursor.Y + off;
            if (x + w + off > monitor.Right) x = cursor.X - off - w;
            if (y + h + off > monitor.Bottom) y = cursor.Y - off - h;
            return Fit(x, y, w, h);
        }
        static void FillRound(Graphics g, Color color, Rectangle r, int radius)
        {
            if (r.Width < 1 || r.Height < 1) return;
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            using (GraphicsPath path = new GraphicsPath())
            using (SolidBrush fill = new SolidBrush(color))
            {
                path.AddArc(r.Left, r.Top, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(fill, path);
            }
        }
        void Label(Graphics g, Rectangle r, string s, int size, Color color, bool bold)
        {
            TextRenderer.DrawText(g, s, UiFont(size, bold), r, color,
                TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
        void DrawBar(Graphics g)
        {
            FillRound(g, Color.FromArgb(72, Color.Black), Rectangle.Inflate(panel, 2, 2), Px(11));
            FillRound(g, dark, panel, Px(10));
            for (int i = 0; i < buttons.Length; i++)
            {
                Rectangle slot = buttons[i];
                bool over = hover == i;
                if (i == 0 || over)
                {
                    Color fill = i == 0 ? (over ? Color.FromArgb(9, 153, 130) : Color.FromArgb(8, 127, 112))
                                         : Color.FromArgb(51, 68, 85);
                    FillRound(g, pressed == i ? ControlPaint.Dark(fill) : fill, slot, Px(6));
                }
                Label(g, slot, labels[i], 14, i == 5 ? Color.FromArgb(204, 215, 226) : Color.White, i == 0);
            }
        }
        void DrawLens(Graphics g)
        {
            lens = LensBox();
            int cell = Px(9);
            Rectangle view = new Rectangle(lens.X + Px(6), lens.Y + Px(6), 15 * cell, 11 * cell);
            FillRound(g, dark, lens, Px(8));
            Rectangle src = new Rectangle(cursor.X - 7, cursor.Y - 5, 15, 11);
            Rectangle valid = Rectangle.Intersect(src, canvas);
            Rectangle dst = new Rectangle(view.Left + (valid.Left - src.Left) * cell, view.Top + (valid.Top - src.Top) * cell,
                valid.Width * cell, valid.Height * cell);
            GraphicsState saved = g.Save();
            g.SmoothingMode = SmoothingMode.None;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(frame, dst, valid, GraphicsUnit.Pixel);
            g.PixelOffsetMode = PixelOffsetMode.None;
            Rectangle sample = new Rectangle(view.Left + 7 * cell, view.Top + 5 * cell, cell, cell);
            using (SolidBrush track = new SolidBrush(Color.FromArgb(112, mint)))
            {
                g.FillRectangle(track, sample.X, view.Top, cell, sample.Y - view.Top);
                g.FillRectangle(track, sample.X, sample.Bottom, cell, view.Bottom - sample.Bottom);
                g.FillRectangle(track, view.Left, sample.Top, sample.Left - view.Left, cell);
                g.FillRectangle(track, sample.Right, sample.Top, view.Right - sample.Right, cell);
            }
            g.DrawRectangle(Pens.Black, Rectangle.Inflate(sample, 1, 1));
            g.DrawRectangle(Pens.White, sample);
            g.Restore(saved);
            Color swatch = frame.GetPixel(cursor.X, cursor.Y);
            FillRound(g, swatch, new Rectangle(lens.Left + Px(11), view.Bottom + Px(8), Px(16), Px(16)), Px(3));
            string hex = String.Format("#{0:X2}{1:X2}{2:X2}", swatch.R, swatch.G, swatch.B);
            Label(g, new Rectangle(lens.Left + Px(30), view.Bottom + Px(4), lens.Width - Px(36), Px(23)), hex + "  C", 13, Color.White, true);
            Point absolute = GlobalPoint(cursor);
            Label(g, new Rectangle(lens.Left, view.Bottom + Px(26), lens.Width, Px(22)), "X " + absolute.X + "    Y " + absolute.Y, 12, mint, false);
        }
        Rectangle HintBox(Rectangle targetLens, out string instruction)
        {
            string s = direct ? "框选即贴图    ·    按住 Shift 再松开可编辑" : "拖动框选    ·    单击选中窗口或控件";
            string tail = "    Tab 切换范围    C 取色" + (lastArea.Width > 0 ? "    R 上次选区" : "") + "    Esc 退出";
            int w = TextRenderer.MeasureText(s + tail, UiFont(13, false)).Width + Px(30);
            if (w > monitor.Width - Px(18)) tail = "    Esc 退出";
            w = TextRenderer.MeasureText(s + tail, UiFont(13, false)).Width + Px(30);
            int x = monitor.Left + (monitor.Width - w) / 2;
            Rectangle r = Fit(x, monitor.Top + Px(20), w, Px(38));
            if (r.IntersectsWith(targetLens) || Rectangle.Inflate(r, Px(10), Px(10)).Contains(cursor))
                r = Fit(x, monitor.Bottom - Px(58), w, Px(38));
            instruction = s + tail;
            return r;
        }
        void DrawHint(Graphics g)
        {
            if (dragging) { hint = Rectangle.Empty; return; }
            string instruction;
            hint = HintBox(lens, out instruction);
            FillRound(g, dark, hint, Px(12));
            Label(g, hint, instruction, 13, Color.White, false);
        }
        void DrawBoundary(Graphics g)
        {
            Rectangle outer = Rectangle.Inflate(pick, 1, 1);
            using (Pen pen = new Pen(mint, Math.Max(1, Px(2))))
                g.DrawRectangle(pen, outer.X, outer.Y, outer.Width - 1, outer.Height - 1);
            if (ready && !dragging)
            {
                int side = Math.Max(5, Px(7));
                for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    if (i == 1 && j == 1) continue;
                    int x = pick.Left + i * (pick.Width - 1) / 2;
                    int y = pick.Top + j * (pick.Height - 1) / 2;
                    Rectangle grip = new Rectangle(x - side / 2, y - side / 2, side, side);
                    g.FillRectangle(Brushes.White, grip);
                    g.DrawRectangle(Pens.Teal, grip);
                }
            }
            badge = BadgeBox();
            if ((ready && !dragging && panel.IntersectsWith(badge)) || (!ready && !dragging && pick == monitor)) return;
            FillRound(g, dark, badge, Px(5));
            Label(g, badge, SizeLabel(), 13, mint, true);
        }
        string SizeLabel() { return pick.Width + " × " + pick.Height + " px"; }
        Rectangle BadgeBox()
        {
            int h = Px(28);
            int w = TextRenderer.MeasureText(SizeLabel(), UiFont(13, true)).Width + Px(16);
            int top = pick.Top - h - Px(8);
            if (top < monitor.Top + Px(6)) top = pick.Top + Px(8);
            return Fit(pick.Left, top, w, h);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle clip = Rectangle.Intersect(e.ClipRectangle, canvas);
            if (clip.Width < 1 || clip.Height < 1) return;
            // Restrict bitmap copies to invalidated pixels while hovering on a large desktop.
            g.DrawImage(frame, clip, clip, GraphicsUnit.Pixel);
            GraphicsState saved = g.Save();
            g.ExcludeClip(pick);
            using (SolidBrush shade = new SolidBrush(Color.FromArgb(116, 8, 18, 31)))
                g.FillRectangle(shade, clip);
            g.Restore(saved);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawBoundary(g);
            if (ready && !dragging) DrawBar(g);
            else { DrawLens(g); DrawHint(g); }
        }
    }
}
