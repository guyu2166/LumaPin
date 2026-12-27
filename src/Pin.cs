using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LumaPin
{
    /// <summary>A borderless, independently movable reference image. Public rectangles are in screen pixels.</summary>
    internal sealed class PinForm : Form
    {
        public event Action<string> Command;
        public event Action<string[]> FilesDropped;
        public Color SampleColor { get; private set; }
        public bool IsPass { get; private set; }

        private const int Frame = 1;
        private const int ExStyle = -20, TransparentStyle = 0x20, LayeredStyle = 0x80000;
        private const int NoActivateStyle = 0x08000000;
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetStyle(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetStyleBits(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr SetActiveWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after,
            int x, int y, int w, int h, uint flags);
        private IntPtr previousFocus;

        private static readonly Color Teal = Color.FromArgb(8, 127, 112);
        private static readonly Color Ink = Color.FromArgb(32, 50, 60);
        private Bitmap image, beforeCrop;
        private Point cropOrigin, dragOrigin, dragStart, cutStart;
        private double zoom = 1, normalZoom = 1;
        private int opacityPercent = 100;
        private bool dragging, miniature, cutting, selecting, over;
        private bool passive = true;
        private Rectangle cut;
        private string message;
        private readonly Timer expiry = new Timer();
        private readonly Font ui = new Font("Microsoft YaHei UI", 9F);
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private ToolStripLabel details;
        private ToolStripMenuItem alwaysTop, mini, undoCut, transparency;

        public PinForm(Bitmap input, Point location)
        {
            if (input == null) throw new ArgumentNullException("input");
            image = Copy(input);
            Text = "贴图";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            AllowDrop = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Opaque |
                     ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
            BackColor = Color.White;
            Font = ui;
            Cursor = Cursors.SizeAll;
            expiry.Interval = 1200;
            expiry.Tick += delegate { ClearMessage(); };
            CreateMenu();
            zoom = Fit(location);
            SetGeometry(location);
            KeepReachable();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                if (passive || IsPass) cp.ExStyle |= NoActivateStyle;
                return cp;
            }
        }


        private void YieldFocus(IntPtr target)
        {
            if (!IsHandleCreated || GetActiveWindow() != Handle) return;
            if (target != IntPtr.Zero && target != Handle && IsWindowVisible(target) && !IsIconic(target)
                && (GetStyle(target, ExStyle) & NoActivateStyle) == 0)
            {
                if (Control.FromHandle(target) is Form)
                {
                    SetActiveWindow(target);
                    if (GetActiveWindow() != Handle) return;
                }
                if (GetForegroundWindow() == Handle) SetForegroundWindow(target);
                if (GetActiveWindow() != Handle) return;
            }
            SetActiveWindow(IntPtr.Zero);
        }

        protected override void SetVisibleCore(bool value)
        {
            if (value && !Visible)
            {
                // WinForms can explicitly activate a modeless form on the same UI thread.
                IntPtr prior = GetActiveWindow();
                if (prior == IntPtr.Zero) prior = GetForegroundWindow();
                if (IsHandleCreated && prior == Handle) prior = previousFocus;
                base.SetVisibleCore(true);
                if (passive) YieldFocus(prior);
            }
            else
            {
                if (!value && Visible && IsHandleCreated)
                {
                    passive = true;
                    ApplyPassStyle();
                    YieldFocus(previousFocus);
                }
                base.SetVisibleCore(value);
            }
        }

        protected override void WndProc(ref Message m)
        {
            // Remember the window displaced by a user click, including across processes.
            if (m.Msg == 0x06 && (m.WParam.ToInt64() & 0xffff) != 0 && m.LParam != IntPtr.Zero)
                previousFocus = m.LParam;
            // WM_MOUSEACTIVATE: only allow activation after an intentional click.
            if (m.Msg == 0x21 && !IsPass && passive)
            {
                IntPtr prior = GetForegroundWindow();
                if (prior != IntPtr.Zero && prior != Handle) previousFocus = prior;
                passive = false;
                ApplyPassStyle();
                m.Result = new IntPtr(1);
                return;
            }
            base.WndProc(ref m);
        }

        private static Bitmap Copy(Bitmap source)
        {
            // Own the pixel buffer, including for indexed images loaded from a file.
            Bitmap b = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            try
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(source, new Rectangle(0, 0, b.Width, b.Height),
                        0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
                }
                return b;
            }
            catch { b.Dispose(); throw; }
        }

        public Bitmap Snapshot() { return (Bitmap)image.Clone(); }

        public void ReplaceImage(Bitmap input)
        {
            if (input == null) throw new ArgumentNullException("input");
            Bitmap next = Copy(input);
            EndGesture();
            ClearMessage();
            if (beforeCrop != null) { beforeCrop.Dispose(); beforeCrop = null; }
            image.Dispose();
            image = next;
            zoom = miniature ? SmallZoom() : Limit(zoom);
            SetGeometry(ImageOrigin);
            KeepReachable();
        }

        public void SetPass(bool enabled)
        {
            if (IsPass == enabled) return;
            EndGesture();
            IsPass = enabled;
            if (enabled) passive = true;
            ApplyOpacity();
            ApplyPassStyle();
            if (enabled) YieldFocus(previousFocus);
            over = false;
            Toast(enabled ? "鼠标已穿透" : "可拖动贴图");
        }

        // A transparent *layered* window is required for input to reach other processes.
        private void ApplyPassStyle()
        {
            if (!IsHandleCreated) return;
            int style = GetStyle(Handle, ExStyle);
            int updated = IsPass ? style | TransparentStyle | LayeredStyle | NoActivateStyle
                                 : style & ~(TransparentStyle | NoActivateStyle);
            if (passive) updated |= NoActivateStyle;
            if (updated != style) SetStyleBits(Handle, ExStyle, updated);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (IsPass) ApplyPassStyle();
        }

        private void ApplyOpacity()
        {
            // With 100% opacity WinForms removes WS_EX_LAYERED, so reserve one alpha step in pass mode.
            Opacity = IsPass && opacityPercent == 100 ? 254.0 / 255 : opacityPercent / 100.0;
        }

        public void Reveal()
        {
            SetPass(false);
            RestoreVisibility();
        }

        public void RestoreVisibility()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            KeepReachable();
            if (!Visible) Show();
            SetWindowPos(Handle, new IntPtr(TopMost ? -1 : 0), 0, 0, 0, 0, 0x13);
            if (passive) YieldFocus(previousFocus);
        }

        private Point ImageOrigin { get { return new Point(Left + Frame, Top + Frame); } }
        private Rectangle View
        {
            get { return new Rectangle(Frame, Frame, Math.Max(1, ClientSize.Width - 2 * Frame),
                                        Math.Max(1, ClientSize.Height - 2 * Frame)); }
        }

        private double Fit(Point location)
        {
            Rectangle area = Screen.FromPoint(location).Bounds;
            double fit = Math.Min(area.Width / (double)image.Width, area.Height / (double)image.Height);
            return Limit(fit < 1 ? .95 * fit : 1);
        }

        private double SmallZoom()
        {
            return Limit(Math.Min(1, Math.Min(160.0 / image.Width, 115.0 / image.Height)));
        }

        private double Limit(double value)
        {
            int longest = Math.Max(image.Width, image.Height);
            return Math.Min(Math.Min(32, 16000.0 / longest), Math.Max(Math.Min(1, 24.0 / longest), value));
        }

        private void SetGeometry(Point origin)
        {
            int w = Math.Max(1, (int)Math.Round(image.Width * zoom));
            int h = Math.Max(1, (int)Math.Round(image.Height * zoom));
            SetBounds(origin.X - Frame, origin.Y - Frame, w + 2 * Frame, h + 2 * Frame);
            Invalidate();
        }

        // Allow a pin to straddle monitors, but ensure a grab area survives topology changes.
        private void KeepReachable()
        {
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle r = Rectangle.Intersect(screen.Bounds, Bounds);
                if (r.Width >= Math.Min(24, Width) && r.Height >= Math.Min(24, Height)) return;
            }
            Rectangle a = Screen.FromRectangle(Bounds).WorkingArea;
            Location = new Point(Math.Max(a.Left, Math.Min(Left, a.Right - Width)),
                                 Math.Max(a.Top, Math.Min(Top, a.Bottom - Height)));
        }

        private Point Center { get { return new Point(Width / 2, Height / 2); } }

        private void ScaleAt(double value, Point anchor)
        {
            if (cutting) return;
            Rectangle view = View;
            int x = Math.Max(0, Math.Min(view.Width, anchor.X - Frame));
            int y = Math.Max(0, Math.Min(view.Height, anchor.Y - Frame));
            zoom = Limit(value);
            int w = Math.Max(1, (int)Math.Round(image.Width * zoom));
            int h = Math.Max(1, (int)Math.Round(image.Height * zoom));
            SetGeometry(new Point(Left + Frame + x - (int)Math.Round(x * (double)w / view.Width),
                                  Top + Frame + y - (int)Math.Round(y * (double)h / view.Height)));
            KeepReachable();
            Toast(miniature ? "缩略图" : zoom.ToString("0.#%"));
        }

        private void ScaleBy(double factor, Point anchor)
        {
            miniature = false;
            ScaleAt(zoom * factor, anchor);
        }

        private void OriginalSize()
        {
            miniature = false;
            ScaleAt(1, Center);
        }

        private void ToggleMini()
        {
            if (!miniature) normalZoom = zoom;
            miniature = !miniature;
            ScaleAt(miniature ? SmallZoom() : normalZoom, Center);
        }

        private void Transform(RotateFlipType transform)
        {
            Point center = new Point(Left + Width / 2, Top + Height / 2);
            image.RotateFlip(transform);
            if (miniature) zoom = SmallZoom();
            SetGeometry(new Point(center.X - (int)Math.Round(image.Width * zoom) / 2,
                                  center.Y - (int)Math.Round(image.Height * zoom) / 2));
            KeepReachable();
        }

        private void SetOpacityPercent(int value)
        {
            opacityPercent = Math.Min(100, Math.Max(10, value));
            ApplyOpacity();
            Toast("不透明度 " + opacityPercent + "%");
        }

        private void ToggleTop()
        {
            TopMost = !TopMost;
            Toast(TopMost ? "已置顶" : "取消置顶");
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (cutting || dragging || IsPass || e.Delta == 0) return;
            if ((ModifierKeys & Keys.Control) != 0)
                SetOpacityPercent(opacityPercent + 5 * Math.Sign(e.Delta));
            else
                ScaleBy(Math.Pow(1.12, e.Delta / 120.0), e.Location);
            base.OnMouseWheel(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (IsPass) return;
            if (e.Button == MouseButtons.Right)
            {
                if (cutting) EndGesture();
                else
                {
                    EndGesture();
                    Pick(e.Location);
                    ClearMessage();
                    ShowMenu(e.Location);
                }
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (cutting)
            {
                selecting = true;
                cutStart = BoundPoint(e.Location);
                Capture = true;
                ClearMessage();
                return;
            }
            if ((ModifierKeys & Keys.Alt) != 0) { CopyColor(e.Location); return; }
            if (e.Clicks >= 2)
            {
                EndGesture();
                if ((ModifierKeys & Keys.Shift) != 0) ToggleMini();
                else Hide();
                return;
            }
            dragStart = PointToScreen(e.Location);
            dragOrigin = Location;
            dragging = true;
            Capture = true;
            ClearMessage();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (IsPass) return;
            if (dragging)
            {
                Point p = PointToScreen(e.Location);
                Location = new Point(dragOrigin.X + p.X - dragStart.X, dragOrigin.Y + p.Y - dragStart.Y);
            }
            else if (selecting) UpdateCut(e.Location);
            else if (!cutting && (ModifierKeys & Keys.Alt) != 0)
            {
                Pick(e.Location);
                Toast(Hex);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (selecting)
            {
                UpdateCut(e.Location);
                Rectangle r = cut;
                EndGesture();
                if (r.Width > 1 && r.Height > 1) CommitCut(r);
            }
            else if (dragging) { EndGesture(); KeepReachable(); }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && (dragging || selecting)) EndGesture();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible)
            {
                EndGesture();
                ClearMessage();
                passive = true;
                ApplyPassStyle();
            }
            base.OnVisibleChanged(e);
        }

        private void EndGesture()
        {
            dragging = selecting = cutting = false;
            cut = Rectangle.Empty;
            if (Capture) Capture = false;
            Cursor = Cursors.SizeAll;
            Invalidate();
        }

        private string Hex { get { return "#" + (SampleColor.ToArgb() & 0xFFFFFF).ToString("X6"); } }

        private void Pick(Point here)
        {
            Rectangle r = View;
            int x = (int)Math.Floor((here.X - r.Left + .5) * image.Width / r.Width);
            int y = (int)Math.Floor((here.Y - r.Top + .5) * image.Height / r.Height);
            SampleColor = image.GetPixel(Math.Min(image.Width - 1, Math.Max(0, x)),
                                         Math.Min(image.Height - 1, Math.Max(0, y)));
        }

        private void CopyColor(Point here)
        {
            Pick(here);
            Toast(Hex);
            Send("color");
        }

        private void BeginCut()
        {
            cutting = true;
            Cursor = Cursors.Cross;
            Toast("拖选裁切 · Esc 取消");
        }

        private Point BoundPoint(Point p)
        {
            Rectangle r = View;
            return new Point(Math.Min(r.Right, Math.Max(r.Left, p.X)),
                             Math.Min(r.Bottom, Math.Max(r.Top, p.Y)));
        }

        private void UpdateCut(Point here)
        {
            Point p = BoundPoint(here);
            cut = Rectangle.FromLTRB(Math.Min(p.X, cutStart.X), Math.Min(p.Y, cutStart.Y),
                                     Math.Max(p.X, cutStart.X), Math.Max(p.Y, cutStart.Y));
            Invalidate();
        }

        private void CommitCut(Rectangle r)
        {
            Rectangle v = View;
            double sx = image.Width / (double)v.Width, sy = image.Height / (double)v.Height;
            Rectangle region = Rectangle.FromLTRB((int)Math.Floor((r.Left - Frame) * sx),
                              (int)Math.Floor((r.Top - Frame) * sy),
                              Math.Min(image.Width, (int)Math.Ceiling((r.Right - Frame) * sx)),
                              Math.Min(image.Height, (int)Math.Ceiling((r.Bottom - Frame) * sy)));
            if (region.Width < 1 || region.Height < 1) return;
            Bitmap next = image.Clone(region, PixelFormat.Format32bppArgb);
            if (beforeCrop != null) beforeCrop.Dispose();
            beforeCrop = image;
            cropOrigin = ImageOrigin;
            image = next;
            miniature = false;
            SetGeometry(new Point(Left + r.Left, Top + r.Top));
            KeepReachable();
        }

        private void UndoCut()
        {
            if (beforeCrop == null) return;
            image.Dispose();
            image = beforeCrop;
            beforeCrop = null;
            zoom = miniature ? SmallZoom() : Limit(zoom);
            SetGeometry(cropOrigin);
            KeepReachable();
        }

        private void Toast(string text)
        {
            message = text;
            expiry.Stop();
            expiry.Start();
            Invalidate();
        }

        private void ClearMessage()
        {
            expiry.Stop();
            if (message != null) { message = null; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (image == null) return;
            Graphics g = e.Graphics;
            Rectangle v = View;
            g.Clear(Color.White);
            if (image.Size == v.Size)
                g.DrawImage(image, v, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
            else
            {
                g.InterpolationMode = zoom >= 2 ? InterpolationMode.NearestNeighbor :
                    (zoom < 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.HighQualityBilinear);
                g.PixelOffsetMode = PixelOffsetMode.Half;
                using (ImageAttributes wrap = new ImageAttributes())
                {
                    wrap.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(image, v, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, wrap);
                }
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }
            if (selecting && !cut.IsEmpty)
            {
                GraphicsState state = g.Save();
                g.ExcludeClip(cut);
                using (Brush dim = new SolidBrush(Color.FromArgb(112, Ink))) g.FillRectangle(dim, v);
                g.Restore(state);
                using (Pen p = new Pen(Color.FromArgb(19, 211, 179), 2)) g.DrawRectangle(p, cut);
            }
            using (Pen p = new Pen(IsPass ? Color.FromArgb(230, 166, 60) : over || cutting ? Teal : Ink))
                g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            if (message != null)
            {
                Size s = TextRenderer.MeasureText(message, ui);
                if (v.Width >= s.Width + 12 && v.Height >= s.Height + 8)
                {
                    Rectangle box = new Rectangle((Width - s.Width - 12) / 2,
                        (Height - s.Height - 8) / 2, s.Width + 12, s.Height + 8);
                    using (Brush b = new SolidBrush(Color.FromArgb(229, Ink))) g.FillRectangle(b, box);
                    TextRenderer.DrawText(g, message, ui, box, Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
        }

        public Size ImageSize { get { return image.Size; } }

        public Bitmap Preview(int maxWidth, int maxHeight)
        {
            if (maxWidth < 1 || maxHeight < 1) throw new ArgumentOutOfRangeException();
            double factor = Math.Min(1, Math.Min(maxWidth / (double)image.Width, maxHeight / (double)image.Height));
            int w = Math.Max(1, (int)Math.Round(image.Width * factor));
            int h = Math.Max(1, (int)Math.Round(image.Height * factor));
            Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            using (ImageAttributes wrap = new ImageAttributes())
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                wrap.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(image, new Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, wrap);
            }
            return b;
        }

        private void Send(string name)
        {
            Action<string> action = Command;
            if (action != null) action(name);
        }

        private sealed class PinColors : ProfessionalColorTable
        {
            public PinColors() { UseSystemColors = false; }
            public override Color ToolStripDropDownBackground { get { return Color.White; } }
            public override Color MenuBorder { get { return Color.FromArgb(204, 218, 219); } }
            public override Color MenuItemSelected { get { return Color.FromArgb(226, 245, 240); } }
            public override Color MenuItemBorder { get { return MenuItemSelected; } }
            public override Color CheckBackground { get { return Color.FromArgb(192, 239, 226); } }
            public override Color CheckSelectedBackground { get { return CheckBackground; } }
            public override Color ImageMarginGradientBegin { get { return Color.White; } }
            public override Color ImageMarginGradientMiddle { get { return Color.White; } }
            public override Color ImageMarginGradientEnd { get { return Color.White; } }
            public override Color SeparatorDark { get { return Color.FromArgb(225, 233, 233); } }
            public override Color SeparatorLight { get { return Color.White; } }
        }

        private ToolStripMenuItem Add(ToolStripItemCollection items, string label, string key, Action action)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(label);
            item.ForeColor = Ink;
            item.ShortcutKeyDisplayString = key;
            item.Padding = new Padding(2, 4, 4, 4);
            if (action != null) item.Click += delegate { action(); };
            items.Add(item);
            return item;
        }

        private void CreateMenu()
        {
            menu.Renderer = new ToolStripProfessionalRenderer(new PinColors()) { RoundedEdges = false };
            menu.Font = ui;
            menu.ShowCheckMargin = true;
            menu.ShowImageMargin = false;
            details = new ToolStripLabel();
            details.ForeColor = Teal;
            details.Padding = new Padding(5, 5, 4, 5);
            menu.Items.Add(details);
            menu.Items.Add(new ToolStripSeparator());
            Add(menu.Items, "标注贴图", "空格", delegate { Send("edit"); }).ForeColor = Teal;
            Add(menu.Items, "复制到剪贴板", "Ctrl+C", delegate { Send("copy"); });
            Add(menu.Items, "另存为…", "Ctrl+S", delegate { Send("save"); });
            Add(menu.Items, "再贴一张", "Ctrl+D", delegate { Send("duplicate"); });
            Add(menu.Items, "复制此处颜色", "C", delegate { Send("color"); });
            menu.Items.Add(new ToolStripSeparator());
            Add(menu.Items, "裁切", "X", BeginCut);
            undoCut = Add(menu.Items, "撤销上次裁切", "Ctrl+Z", UndoCut);
            ToolStripMenuItem transform = Add(menu.Items, "旋转与翻转", "", null);
            Add(transform.DropDownItems, "向左旋转 90°", "1", delegate { Transform(RotateFlipType.Rotate270FlipNone); });
            Add(transform.DropDownItems, "向右旋转 90°", "2", delegate { Transform(RotateFlipType.Rotate90FlipNone); });
            Add(transform.DropDownItems, "水平翻转", "3", delegate { Transform(RotateFlipType.RotateNoneFlipX); });
            Add(transform.DropDownItems, "垂直翻转", "4", delegate { Transform(RotateFlipType.RotateNoneFlipY); });
            Add(menu.Items, "原始大小", "0", OriginalSize);
            mini = Add(menu.Items, "缩略图", "Shift+双击", ToggleMini);
            transparency = Add(menu.Items, "不透明度", "", null);
            foreach (int percent in new int[] { 100, 90, 75, 50, 25, 10 })
            {
                int level = percent;
                Add(transparency.DropDownItems, percent + "%", "", delegate { SetOpacityPercent(level); }).Tag = percent;
            }
            menu.Items.Add(new ToolStripSeparator());
            alwaysTop = Add(menu.Items, "窗口置顶", "T", ToggleTop);
            Add(menu.Items, "鼠标穿透", "P", delegate { Send("pass"); });
            Add(menu.Items, "操作帮助", "", delegate { Send("help"); });
            menu.Items.Add(new ToolStripSeparator());
            Add(menu.Items, "隐藏贴图", "Esc / 双击", Hide);
            Add(menu.Items, "关闭贴图", "Ctrl+W", Close).ForeColor = Color.FromArgb(178, 57, 61);
        }

        private void ShowMenu(Point location)
        {
            details.Text = string.Format("{0} × {1}   ·   {2:0.#%}", image.Width, image.Height, zoom);
            alwaysTop.Checked = TopMost;
            mini.Checked = miniature;
            undoCut.Visible = beforeCrop != null;
            transparency.Text = "不透明度  " + opacityPercent + "%";
            foreach (ToolStripMenuItem item in transparency.DropDownItems)
                item.Checked = (int)item.Tag == opacityPercent;
            menu.Show(this, location);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (IsPass || menu.Visible) return base.ProcessCmdKey(ref msg, keys);
            if (keys == (Keys.Control | Keys.W) || keys == Keys.Delete) { Close(); return true; }
            if (keys == Keys.Escape)
            {
                if (cutting || dragging) { EndGesture(); ClearMessage(); }
                else Hide();
                return true;
            }
            if (cutting || dragging) return base.ProcessCmdKey(ref msg, keys);
            switch (keys)
            {
                case Keys.Control | Keys.C: Send("copy"); return true;
                case Keys.Control | Keys.S: Send("save"); return true;
                case Keys.Control | Keys.D: Send("duplicate"); return true;
                case Keys.Control | Keys.Z: UndoCut(); return true;
                case Keys.Space: Send("edit"); return true;
                case Keys.X: BeginCut(); return true;
                case Keys.T: ToggleTop(); return true;
                case Keys.P: Send("pass"); return true;
                case Keys.C:
                    Point p = PointToClient(Cursor.Position);
                    CopyColor(View.Contains(p) ? p : Center);
                    return true;
                case Keys.Apps: case Keys.Shift | Keys.F10: Pick(Center); ShowMenu(Center); return true;
                case Keys.D0: case Keys.NumPad0: OriginalSize(); return true;
                case Keys.D1: case Keys.NumPad1: Transform(RotateFlipType.Rotate270FlipNone); return true;
                case Keys.D2: case Keys.NumPad2: Transform(RotateFlipType.Rotate90FlipNone); return true;
                case Keys.D3: case Keys.NumPad3: Transform(RotateFlipType.RotateNoneFlipX); return true;
                case Keys.D4: case Keys.NumPad4: Transform(RotateFlipType.RotateNoneFlipY); return true;
            }
            Keys code = keys & Keys.KeyCode;
            if ((keys & Keys.Alt) == 0 && (code == Keys.Add || code == Keys.Oemplus ||
                                           code == Keys.Subtract || code == Keys.OemMinus))
            {
                int sign = code == Keys.Add || code == Keys.Oemplus ? 1 : -1;
                if ((keys & Keys.Control) != 0) SetOpacityPercent(opacityPercent + 5 * sign);
                else ScaleBy(Math.Pow(1.12, sign), Center);
                return true;
            }
            if ((keys & (Keys.Control | Keys.Alt)) == 0 && code >= Keys.Left && code <= Keys.Down)
            {
                int step = (keys & Keys.Shift) == 0 ? 1 : 10;
                Location = new Point(Left + (code == Keys.Left ? -step : code == Keys.Right ? step : 0),
                                     Top + (code == Keys.Up ? -step : code == Keys.Down ? step : 0));
                KeepReachable();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keys);
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            e.Effect = !IsPass && e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy & e.AllowedEffect : DragDropEffects.None;
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            Action<string[]> handler = FilesDropped;
            if (IsPass || handler == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths != null && paths.Length > 0) handler(paths);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                expiry.Dispose();
                menu.Dispose();
                if (image != null) { image.Dispose(); image = null; }
                if (beforeCrop != null) { beforeCrop.Dispose(); beforeCrop = null; }
                ui.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
