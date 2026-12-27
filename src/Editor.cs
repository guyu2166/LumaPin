using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LumaPin
{
    // Editors work on a private copy. Consumers must finish using the output
    // (or make their own clone) synchronously before the callback returns.
    internal sealed class EditorForm : Form
    {
        public event Action<string, Bitmap> Output;

        enum Tool { Box, Oval, Arrow, Line, Pen, Highlighter, Text, Number, Mosaic, Blur, Erase, Crop }
        static readonly string[] Labels = { "矩形", "椭圆", "箭头", "直线", "画笔", "荧光笔", "文字", "序号", "马赛克", "模糊", "橡皮擦", "裁剪" };
        static readonly string[] Hints = {
            "拖动绘制矩形，按住 Shift 绘制正方形", "拖动绘制椭圆，按住 Shift 绘制正圆",
            "拖动绘制箭头，按住 Shift 限制方向", "拖动绘制直线，按住 Shift 限制方向",
            "按住鼠标左键自由绘制", "拖动添加半透明标记", "单击输入文字，Ctrl + Enter 确认，Esc 取消",
            "单击添加连续编号", "框选要像素化的区域", "框选要高斯模糊的区域",
            "拖动恢复原图像素", "拖动框选，松开完成裁剪" };
        static readonly Keys[] Shortcuts = { Keys.R, Keys.O, Keys.A, Keys.L, Keys.P, Keys.H, Keys.T, Keys.N, Keys.M, Keys.B, Keys.E, Keys.X };
        static readonly Color Ink = Color.FromArgb(29, 45, 56), Muted = Color.FromArgb(80, 98, 112),
            Accent = Color.FromArgb(8,127,112), ActiveBg = Color.FromArgb(222,245,239), Rule = Color.FromArgb(224,231,235);
        readonly Color[] colors = { Color.FromArgb(228, 60, 66), Color.FromArgb(251, 147, 45), Color.FromArgb(255,216,55), Color.FromArgb(7,157,113),
            Color.FromArgb(35,113,230), Color.FromArgb(140,81,210), Color.FromArgb(30,42,55), Color.White };
        readonly int[] sizes = {3,3,4,3,3,20,24,30,12,8,28,0};
        readonly int[] limits = {24,24,24,24,48,96,144,112,96,32,180,0};
        readonly int[] minimums = {1,1,1,1,1,3,8,12,2,2,3,0};
        readonly ToolTip tips = new ToolTip { InitialDelay = 350, ReshowDelay = 100, AutoPopDelay = 6000 };
        readonly Panel tools = new Panel(), options = new Panel(), footer = new Panel();
        readonly List<Command> choices = new List<Command>(), actions = new List<Command>(), palette = new List<Command>();
        readonly View view = new View();
        readonly Label hint = new Label(), info = new Label(), parameter = new Label(), scale = new Label();
        readonly TextBox inputBox = new TextBox();
        readonly List<PointF> path = new List<PointF>();
        readonly List<Change> past = new List<Change>(), future = new List<Change>();
        Command undo, redo, custom, less, more, zoomIn, zoomOut, fit;
        Tool selected;
        Color current, highlight;
        Bitmap original, picture;
        Point origin, panAnchor, textOrigin;
        PointF start, end, pan, panStart;
        bool drawing, panning, spaceDown, autoFit = true, ready;
        int nextNumber = 1;
        float zoom = 1, dpi;
        Font small, labelFont, textFont;
        Icon appIcon;

        static Bitmap CopyPixels(Bitmap src, Rectangle area)
        {
            return src.Clone(area, PixelFormat.Format32bppArgb);
        }
        static Bitmap Normalize(Bitmap src)
        {
            Bitmap copy = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(copy))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(src, new Rectangle(Point.Empty, src.Size), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
            }
            return copy;
        }
        public EditorForm(Bitmap input, bool editingPin)
        {
            original = Normalize(input);
            picture = CopyPixels(original, new Rectangle(Point.Empty, original.Size));
            current = colors[0]; highlight = colors[2];
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            StartPosition = FormStartPosition.Manual;
            Text = editingPin ? "编辑贴图" : "标注截图";
            BackColor = Color.White;
            try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); Icon = appIcon; } catch {}
            using (Graphics g = CreateGraphics()) dpi = Math.Max(.8f, g.DpiX/96f);
            Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;
            // Preserve room for all commands in small or highly scaled desktops.
            dpi = Math.Min(dpi, Math.Max(.65f, (work.Width-46)/835f));
            small = new Font("Microsoft YaHei UI", D(12), FontStyle.Regular, GraphicsUnit.Pixel);
            labelFont = new Font("Microsoft YaHei UI", D(13), FontStyle.Regular, GraphicsUnit.Pixel);

            Font = labelFont;
            Controls.AddRange(new Control[]{tools, options, view, footer});
            tools.BackColor = options.BackColor = footer.BackColor = Color.White;
            view.BackColor = Color.FromArgb(240, 244, 247);
            for (int i=0; i<Labels.Length; ++i)
            {
                int id = i;
                Command item = Make(tools, Labels[i], i, Labels[i]+"  ("+Shortcuts[i]+")   "+Hints[i], delegate { SelectTool((Tool)id); });
                choices.Add(item);
            }
            actions.Add(Make(tools, "另存为", 14, "另存为  Ctrl + S", delegate { Emit("save"); }));
            actions.Add(Make(tools, "贴图", 15, "置顶贴图  Ctrl + P", delegate { Emit("pin"); }));
            actions.Add(Make(tools, "复制", 16, "复制并关闭  Ctrl + C", delegate { Emit("copy"); }));
            if(editingPin) actions.Add(Make(tools, "应用", 17, "应用到当前贴图  Enter", delegate { Emit("apply"); }));
            actions[actions.Count-1].Primary = true;
            for(int i=0;i<colors.Length;i++)
            {
                Color color = colors[i];
                Command chip = Make(options, "", 20, "#"+color.R.ToString("X2")+color.G.ToString("X2")+color.B.ToString("X2"), delegate { SelectColor(color); });
                chip.Swatch = color;
                palette.Add(chip);
            }
            custom = Make(options, "", 21, "自定义颜色", delegate {
                using(ColorDialog cd = new ColorDialog { Color=Tone, FullOpen=true })
                if(cd.ShowDialog(this)==DialogResult.OK) SelectColor(cd.Color);
            });
            less = Make(options, "−", -1, "减小尺寸  [", delegate { Adjust(-1); });
            more = Make(options, "+", -1, "增大尺寸  ]", delegate { Adjust(1); });
            undo = Make(options, "撤销", 12, "撤销  Ctrl + Z", delegate { Travel(past,future); });
            redo = Make(options, "重做", 13, "重做  Ctrl + Y", delegate { Travel(future,past); });
            SetupLabel(options,parameter,ContentAlignment.MiddleCenter);
            SetupLabel(footer,info,ContentAlignment.MiddleLeft);
            SetupLabel(footer,hint,ContentAlignment.MiddleLeft);
            SetupLabel(footer,scale,ContentAlignment.MiddleCenter);
            zoomOut = Make(footer,"−",-1,"缩小  -",delegate { SetZoom(zoom/1.25f,Center); });
            zoomIn = Make(footer,"+",-1,"放大  +",delegate { SetZoom(zoom*1.25f,Center); });
            fit = Make(footer,"适应窗口",-1,"适应窗口  Ctrl + 0",delegate { FitView(); });
            tips.SetToolTip(scale,"单击以原始尺寸显示  Ctrl + 1");
            scale.Cursor=Cursors.Hand;
            scale.Click += delegate { SetZoom(1,Center); };
            tools.Paint += delegate(object s,PaintEventArgs e) { using(Pen p=new Pen(Rule)) e.Graphics.DrawLine(p,0,tools.Height-1,tools.Width,tools.Height-1); };
            view.Paint += PaintView;
            view.MouseDown += StartStroke;
            view.MouseMove += MoveStroke;
            view.MouseUp += EndStroke;
            view.MouseWheel += delegate(object s,MouseEventArgs e) {
                if((ModifierKeys & Keys.Control)!=0) Adjust(Math.Sign(e.Delta));
                else SetZoom(zoom*(float)Math.Pow(1.2,e.Delta/120f),e.Location);
            };
            view.MouseCaptureChanged += delegate { if(!view.Capture && (drawing || panning)) CancelGesture(); };
            view.Cursor = Cursors.Cross;
            view.Controls.Add(inputBox);
            inputBox.Visible = false;
            inputBox.Multiline = true;
            inputBox.AcceptsReturn = true;
            inputBox.WordWrap = false;
            inputBox.ScrollBars = ScrollBars.Both;
            inputBox.BorderStyle = BorderStyle.FixedSingle;
            inputBox.MaxLength = 10000;
            MinimumSize = new Size(Math.Min(work.Width,D(840)+20),Math.Min(work.Height,D(355)));
            ClientSize = new Size(Math.Max(D(948),input.Width+D(60)),Math.Max(D(540),input.Height+D(200)));
            Size = new Size(Math.Min(Width,work.Width-D(16)),Math.Min(Height,work.Height-D(16)));
            Location = new Point(work.Left+(work.Width-Width)/2,work.Top+(work.Height-Height)/2);
            ready = true;
            Arrange();
            SelectTool(Tool.Box);
            Shown += delegate { view.Focus(); };
            Deactivate += delegate { spaceDown=false; CancelGesture(); };
        }
        int D(float px) { return Math.Max(1,(int)Math.Round(px*dpi)); }
        int Weight { get { return sizes[(int)selected]; } }
        Color Tone { get { return selected==Tool.Highlighter?highlight:current; } }
        Point Center { get { return new Point(view.Width/2,view.Height/2); } }
        Rectangle BoundsPx { get { return new Rectangle(Point.Empty,picture.Size); } }
        void SetupLabel(Panel parent,Label text,ContentAlignment align)
        {
            text.TextAlign = align;
            text.Font=small; text.ForeColor=Muted;
            text.AutoEllipsis=true;
            parent.Controls.Add(text);
        }
        Command Make(Panel panel,string name,int icon,string help,Action perform)
        {
            Command command = new Command();
            command.Text=name; command.AccessibleName=name.Length>0?name:help;
            command.Glyph=icon;
            command.Font=icon>=0 && icon<=11?small:labelFont;
            command.Click += delegate { perform(); if(!IsDisposed && !inputBox.Visible)view.Focus(); };
            tips.SetToolTip(command,help);
            panel.Controls.Add(command);
            return command;
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if(ready && WindowState!=FormWindowState.Minimized) Arrange();
        }
        void Arrange()
        {
            int w=ClientSize.Width, h=ClientSize.Height, top=D(66), bar=D(46), bottom=D(36);
            tools.SetBounds(0,0,w,top);
            options.SetBounds(0,top,w,bar);
            footer.SetBounds(0,h-bottom,w,bottom);
            int right=w-D(12);
            for(int i=actions.Count-1; i>=0; i--)
            {
                int width = D(i==0?85:73);
                right -= width;
                actions[i].SetBounds(right,D(15),width,D(36));
                right-=D(4);
            }
            int col=Math.Min(D(50),(right-D(20))/choices.Count);
            for(int i=0;i<choices.Count;i++) choices[i].SetBounds(D(9)+i*col,D(5),col-D(2),D(55));
            for(int i=0;i<palette.Count;i++)palette[i].SetBounds(D(12+i*29),D(7),D(28),D(32));
            custom.SetBounds(D(246),D(7),D(32),D(32));
            int px=palette[0].Visible || selected<Tool.Mosaic?D(302):D(12);
            less.SetBounds(px,D(8),D(30),D(30));
            parameter.SetBounds(px+D(30),D(8),D(108),D(30));
            more.SetBounds(px+D(138),D(8),D(30),D(30));
            undo.SetBounds(w-D(163),D(7),D(74),D(32));
            redo.SetBounds(w-D(87),D(7),D(74),D(32));
            info.SetBounds(D(16),0,D(145),bottom);
            hint.SetBounds(D(166),0,w-D(404),bottom);
            zoomOut.SetBounds(w-D(221),D(4),D(27),D(28));
            scale.SetBounds(w-D(194),0,D(64),bottom);
            zoomIn.SetBounds(w-D(130),D(4),D(27),D(28));
            fit.SetBounds(w-D(96),D(4),D(86),D(28));
            view.SetBounds(0,top+bar,w,Math.Max(1,h-top-bar-bottom));
            if(autoFit)FitView(); else UpdateView();
            if(inputBox.Visible)PositionText();
        }
        void SelectColor(Color c)
        {
            if(selected==Tool.Highlighter) highlight=c; else current=c;
            SyncOptions();
        }
        void SelectTool(Tool tool)
        {
            CommitText();
            CancelGesture();
            selected=tool;
            for(int i=0;i<choices.Count;i++)choices[i].Chosen=(int)tool==i;
            SyncOptions(); Arrange();
        }
        void SyncOptions()
        {
            bool canColor=selected<Tool.Mosaic, match=false;
            foreach(Command c in palette)
            {
                c.Visible=canColor; c.Chosen=c.Swatch.ToArgb()==Tone.ToArgb(); match |= c.Chosen;
            }
            custom.Visible=canColor; custom.Chosen=!match; custom.Swatch=Tone;
            parameter.Visible=less.Visible=more.Visible=selected!=Tool.Crop;
            string caption=selected==Tool.Text?"字号":selected==Tool.Number?"直径":selected==Tool.Mosaic?"方块":selected==Tool.Blur?"半径":selected==Tool.Erase?"直径":"线宽";
            parameter.Text=caption+"  "+Weight+" px";
            more.Enabled=Weight<limits[(int)selected]; less.Enabled=Weight>minimums[(int)selected];
            undo.Enabled=past.Count>0 || inputBox.Visible; redo.Enabled=future.Count>0;
            hint.Text=Hints[(int)selected];
            tips.SetToolTip(hint,hint.Text+"\n滚轮缩放，按住空格拖动平移，Ctrl + 滚轮调整尺寸");
            if(inputBox.Visible)PositionText();
            tools.Invalidate(true); options.Invalidate(true);
        }
        void Adjust(int direction)
        {
            int id=(int)selected;
            sizes[id]=Math.Min(limits[id],Math.Max(minimums[id],sizes[id]+direction*(Weight>=20?2:1)));
            SyncOptions();
        }
        void Emit(string action)
        {
            CommitText();
            if(Output==null)return;
            using(Bitmap result=CopyPixels(picture,BoundsPx)) Output(action,result);
            if(action!="save")Close();
        }

        // Drawing coordinates and history always use source pixels. Zoom and
        // scrolling only affect display, never the dimensions of exported data.
        PointF Offset { get { return new PointF((float)Math.Round((view.Width-picture.Width*zoom)/2+pan.X),(float)Math.Round((view.Height-picture.Height*zoom)/2+pan.Y)); } }
        PointF Pixel(Point p)
        {
            PointF o=Offset;
            return new PointF((p.X-o.X)/zoom,(p.Y-o.Y)/zoom);
        }
        PointF Clamped(Point p)
        {
            PointF a=Pixel(p);
            return new PointF(Math.Max(0,Math.Min(a.X,picture.Width)),Math.Max(0,Math.Min(a.Y,picture.Height)));
        }
        void FitView()
        {
            if(drawing || panning)return;
            autoFit=true;
            zoom=Math.Max(.001f,Math.Min(1f,Math.Min((view.Width-D(38))/(float)picture.Width,(view.Height-D(38))/(float)picture.Height)));
            pan=PointF.Empty;
            UpdateView();
        }
        void SetZoom(float value,Point anchor)
        {
            if(drawing || panning)return;
            PointF p=Pixel(anchor);
            zoom=Math.Min(32f,Math.Max(.005f,value));
            autoFit=false;
            pan=new PointF(anchor.X-view.Width*.5f+(picture.Width*.5f-p.X)*zoom,anchor.Y-view.Height*.5f+(picture.Height*.5f-p.Y)*zoom);
            UpdateView();
        }
        void UpdateView()
        {
            float mx=Math.Max(0,(view.Width+picture.Width*zoom)/2-D(48)),my=Math.Max(0,(view.Height+picture.Height*zoom)/2-D(48));
            pan.X=Math.Max(-mx,Math.Min(mx,pan.X));
            pan.Y=Math.Max(-my,Math.Min(my,pan.Y));
            info.Text=picture.Width+" × "+picture.Height+" px";
            scale.Text=(zoom*100).ToString(zoom<.1f?"0.0":"0")+"%";
            if(inputBox.Visible)PositionText();
            view.Invalidate();
        }
        void PaintView(object sender,PaintEventArgs e)
        {
            Graphics g=e.Graphics; PointF o=Offset;
            RectangleF area=new RectangleF(o.X,o.Y,picture.Width*zoom,picture.Height*zoom);
            using(Pen p=new Pen(Color.FromArgb(190,205,212)))g.DrawRectangle(p,o.X-1,o.Y-1,area.Width+1,area.Height+1);
            using(HatchBrush grid=new HatchBrush(HatchStyle.LargeCheckerBoard,Color.White,Color.FromArgb(227,232,235)))
                g.FillRectangle(grid,area);
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.InterpolationMode=zoom>=1?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBilinear;
            using(ImageAttributes ia=new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(picture,Rectangle.Round(area),0,0,picture.Width,picture.Height,GraphicsUnit.Pixel,ia);
            }
            if(!drawing)return;
            g.SetClip(area);
            g.TranslateTransform(o.X,o.Y);
            g.ScaleTransform(zoom,zoom);
            g.PixelOffsetMode=PixelOffsetMode.Default;
            if(selected==Tool.Crop || selected==Tool.Mosaic || selected==Tool.Blur)
            {
                Rectangle r=RegionPx();
                if(selected==Tool.Crop)
                {
                    GraphicsState state=g.Save();
                    g.ExcludeClip(r);
                    using(Brush b=new SolidBrush(Color.FromArgb(125,15,31,40)))g.FillRectangle(b,BoundsPx);
                    g.Restore(state);
                }
                else using(Brush b=new SolidBrush(Color.FromArgb(52,Accent)))g.FillRectangle(b,r);
                using(Pen p=new Pen(Accent,1.5f/zoom)){ p.DashStyle=DashStyle.Dash; g.DrawRectangle(p,r); }
            }
            else if(selected==Tool.Erase)
            {
                using(Pen p=Stroke(Color.FromArgb(135,Color.White),Weight))DrawTrail(g,p);
            }
            else DrawMark(g);
        }
        Rectangle RegionPx()
        {
            int x=(int)Math.Floor(Math.Min(start.X,end.X)), y=(int)Math.Floor(Math.Min(start.Y,end.Y));
            Rectangle r=Rectangle.FromLTRB(x,y,(int)Math.Ceiling(Math.Max(start.X,end.X)),(int)Math.Ceiling(Math.Max(start.Y,end.Y)));
            return Rectangle.Intersect(r,BoundsPx);
        }
        void CancelGesture()
        {
            drawing=panning=false; view.Capture=false;
            path.Clear(); view.Cursor=spaceDown?Cursors.Hand:Cursors.Cross;
            hint.Text=Hints[(int)selected]; view.Invalidate();
        }
        void StartStroke(object s,MouseEventArgs e)
        {
            if(inputBox.Visible){CommitText();view.Focus();return;}
            view.Focus();
            if(e.Button==MouseButtons.Right){CancelGesture();return;}
            if(e.Button==MouseButtons.Middle || (e.Button==MouseButtons.Left && spaceDown))
            {
                CancelGesture(); panning=true; view.Capture=true;
                panAnchor=e.Location; panStart=pan; autoFit=false; view.Cursor=Cursors.Hand;
                return;
            }
            PointF hit=Pixel(e.Location);
            if(e.Button!=MouseButtons.Left || !((RectangleF)BoundsPx).Contains(hit))return;
            start=end=hit;
            if(selected==Tool.Text)
            {
                textOrigin=Point.Truncate(start); inputBox.Text="";
                inputBox.Visible=true; PositionText(); inputBox.Focus(); SyncOptions();
                return;
            }
            drawing=true; path.Clear(); path.Add(start); view.Capture=true;
            if(selected==Tool.Number)FinishDrawing();
        }
        void MoveStroke(object s,MouseEventArgs e)
        {
            if(panning){pan=new PointF(panStart.X+e.X-panAnchor.X,panStart.Y+e.Y-panAnchor.Y); UpdateView(); return;}
            if(!drawing)return;
            end=Clamped(e.Location);
            if((ModifierKeys & Keys.Shift)!=0)
            {
                float x=end.X-start.X,y=end.Y-start.Y;
                if(selected==Tool.Box || selected==Tool.Oval)
                {
                    float l=Math.Max(Math.Abs(x),Math.Abs(y));
                    l=Math.Min(l,Math.Min(x>=0?picture.Width-start.X:start.X,y>=0?picture.Height-start.Y:start.Y));
                    end=new PointF(start.X+(x>=0?l:-l),start.Y+(y>=0?l:-l));
                }
                if(selected==Tool.Line || selected==Tool.Arrow)
                {
                    double a=Math.Round(Math.Atan2(y,x)*4/Math.PI)*Math.PI/4, len=Math.Sqrt(x*x+y*y);
                    end=new PointF((float)(start.X+len*Math.Cos(a)),(float)(start.Y+len*Math.Sin(a)));
                }
            }
            if(selected==Tool.Pen || selected==Tool.Highlighter || selected==Tool.Erase)
            {
                if(end!=path[path.Count-1])path.Add(end);
            }
            else { Rectangle r=RegionPx(); hint.Text=r.Width+" × "+r.Height+" px"; }
            view.Invalidate();
        }
        void EndStroke(object s,MouseEventArgs e)
        {
            if(panning){CancelGesture(); return;}
            if(!drawing || e.Button!=MouseButtons.Left)return;
            MoveStroke(s,e); FinishDrawing();
        }
        void FinishDrawing()
        {
            drawing=false; view.Capture=false;
            Rectangle r=RegionPx();
            bool trail=selected==Tool.Erase || selected==Tool.Pen || selected==Tool.Highlighter;
            if(selected==Tool.Crop || selected==Tool.Blur || selected==Tool.Mosaic)
            {
                if(r.Width>0 && r.Height>0 && start!=end)
                {
                    if(selected==Tool.Crop && r!=BoundsPx)
                    {
                        Bitmap cut=CopyPixels(picture,r);
                        Record(new Change{Image=picture,Offset=origin,Crop=true,Counter=nextNumber});
                        picture=cut;
                        origin.Offset(r.Location); FitView();
                    }
                    else if(selected!=Tool.Crop)
                    {
                        Push(r);
                        try { UseWaitCursor=true; Filter(picture,r,Weight,selected==Tool.Blur); }
                        finally { UseWaitCursor=false; }
                    }
                }
            }
            else if(trail || selected==Tool.Number || start!=end)
            {
                if(trail)
                {
                    float x=start.X,y=start.Y,x2=x,y2=y;
                    foreach(PointF p in path)
                    {x=Math.Min(x,p.X); y=Math.Min(y,p.Y); x2=Math.Max(x2,p.X); y2=Math.Max(y2,p.Y);}
                    r=Rectangle.FromLTRB((int)x,(int)y,(int)Math.Ceiling(x2),(int)Math.Ceiling(y2));
                }
                int margin=Weight*(selected==Tool.Arrow?6:1)+6;
                r.Inflate(margin,margin); r.Intersect(BoundsPx);
                if(r.Width>0 && r.Height>0)
                {
                    Push(r);
                    using(Graphics g=Graphics.FromImage(picture))
                    {
                        g.SetClip(r);
                        if(selected==Tool.Erase)Erase(g); else DrawMark(g);
                    }
                    if(selected==Tool.Number)nextNumber++;
                }
            }
            CancelGesture(); SyncOptions();
        }
        void PositionText()
        {
            PointF o=Offset;
            int x=(int)(o.X+textOrigin.X*zoom), y=(int)(o.Y+textOrigin.Y*zoom);
            int w=Math.Min(view.Width,Math.Max(D(204),Math.Min(D(510),view.Width-x-D(8))));
            int h=Math.Min(view.Height,Math.Max(D(94),Math.Min(D(285),(int)(Weight*zoom*3.2f+D(40)))));
            inputBox.SetBounds(Math.Max(0,Math.Min(view.Width-w,x)),Math.Max(0,Math.Min(view.Height-h,y)),w,h);
            Font prev=textFont;
            textFont=new Font("Microsoft YaHei UI",Math.Min(D(96),Math.Max(D(13),Weight*zoom)),FontStyle.Regular,GraphicsUnit.Pixel);
            inputBox.Font=textFont;
            inputBox.ForeColor=Tone; inputBox.BackColor=Tone.GetBrightness()>.68?Ink:Color.White;
            if(prev!=null)prev.Dispose();
        }
        void CommitText()
        {
            if(!inputBox.Visible)return;
            string str=inputBox.Text; inputBox.Visible=false;
            if(string.IsNullOrWhiteSpace(str))return;
            using(Font font=new Font("Microsoft YaHei UI",Weight,FontStyle.Regular,GraphicsUnit.Pixel))
            using(Brush b=new SolidBrush(Tone))
            using(Graphics g=Graphics.FromImage(picture))
            {
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                Size size=Size.Ceiling(g.MeasureString(str,font));
                Rectangle region=new Rectangle(textOrigin,size);
                region.Inflate(Weight,Weight); region.Intersect(BoundsPx);
                Push(region);
                g.SetClip(region);
                g.DrawString(str,font,b,textOrigin);
            }
            view.Invalidate(); SyncOptions();
        }
        static Pen Stroke(Color c,float width)
        {
            return new Pen(c,width){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        }
        void DrawTrail(Graphics g,Pen p)
        {
            if(path.Count>1)g.DrawLines(p,path.ToArray());
            else using(Brush b=new SolidBrush(p.Color))g.FillEllipse(b,start.X-p.Width/2,start.Y-p.Width/2,p.Width,p.Width);
        }
        void Erase(Graphics g)
        {
            using(GraphicsPath mask=new GraphicsPath())
            using(Pen p=Stroke(Color.Black,Weight))
            {
                if(path.Count>1){mask.AddLines(path.ToArray());mask.Widen(p);}
                else mask.AddEllipse(start.X-Weight/2f,start.Y-Weight/2f,Weight,Weight);
                g.SetClip(mask,CombineMode.Intersect);
                g.CompositingMode=CompositingMode.SourceCopy;
                g.DrawImageUnscaled(original,-origin.X,-origin.Y);
            }
        }
        void DrawMark(Graphics g)
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Rectangle r=RegionPx();
            using(Pen p=Stroke(selected==Tool.Highlighter?Color.FromArgb(98,Tone):Tone,Weight))
            using(Brush b=new SolidBrush(Tone))
            {
                switch(selected)
                {
                    case Tool.Box: if(r.Width>0 && r.Height>0)g.DrawRectangle(p,r); break;
                    case Tool.Oval: if(r.Width>0 && r.Height>0)g.DrawEllipse(p,r); break;
                    case Tool.Arrow:
                        double a=Math.Atan2(end.Y-start.Y,end.X-start.X);
                        float dx=(float)Math.Cos(a),dy=(float)Math.Sin(a);
                        float len=Math.Min(Math.Max(8,4*Weight),(float)Math.Sqrt(Math.Pow(end.Y-start.Y,2)+Math.Pow(end.X-start.X,2))*.65f);
                        PointF root=new PointF(end.X-len*dx,end.Y-len*dy);
                        g.DrawLine(p,start,root);
                        g.FillPolygon(b,new PointF[]{end,new PointF(root.X-dy*len*.48f,root.Y+dx*len*.48f),new PointF(root.X+dy*len*.48f,root.Y-dx*len*.48f)});
                        break;
                    case Tool.Line: g.DrawLine(p,start,end);break;
                    case Tool.Pen: case Tool.Highlighter: DrawTrail(g,p);break;
                    case Tool.Number:
                        RectangleF mark=new RectangleF(start.X-Weight/2f,start.Y-Weight/2f,Weight,Weight);
                        g.FillEllipse(b,mark);
                        string n=nextNumber.ToString();
                        using(StringFormat format=new StringFormat { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap })
                        using(Font font=new Font("Segoe UI",Weight*Math.Min(.62f,1.28f/n.Length),FontStyle.Bold,GraphicsUnit.Pixel))
                        {
                            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                            g.DrawString(n,font,(Tone.R*299+Tone.G*587+Tone.B*114)>155000?Brushes.Black:Brushes.White,mark,format);
                        }
                        break;
                }
            }
        }

        // Store only the pixels under an edit. For crops swap the entire old
        // and new layers and their origins, preserving accurate eraser offsets.
        sealed class Change
        {
            public Bitmap Image;
            public Point Offset;
            public int Counter;
            public bool Crop;
        }
        void Push(Rectangle rect)
        {
            Record(new Change{Image=CopyPixels(picture,rect),Offset=rect.Location,Counter=nextNumber});
        }
        static void ClearChanges(List<Change> stack)
        {
            foreach(Change c in stack)c.Image.Dispose();
            stack.Clear();
        }
        void Record(Change c)
        {
            ClearChanges(future);
            past.Add(c);
            long bytes=0;
            for(int i=past.Count-1;i>=0;i--)
            {
                bytes+=4L*past[i].Image.Width*past[i].Image.Height;
                if(i<past.Count-1 && (past.Count-i>96 || bytes>160L*1024*1024))
                {
                    for(int j=0;j<=i;j++)past[j].Image.Dispose();
                    past.RemoveRange(0,i+1);
                    break;
                }
            }
        }
        void Travel(List<Change> from,List<Change> to)
        {
            CancelGesture(); CommitText();
            if(from.Count==0)return;
            Change c=from[from.Count-1];
            from.RemoveAt(from.Count-1);
            int old=nextNumber; nextNumber=c.Counter; c.Counter=old;
            if(c.Crop)
            {
                Bitmap tmp=picture; picture=c.Image; c.Image=tmp;
                Point p=origin; origin=c.Offset; c.Offset=p;
                FitView();
            }
            else
            {
                Bitmap prev=CopyPixels(picture,new Rectangle(c.Offset,c.Image.Size));
                using(Graphics g=Graphics.FromImage(picture))
                {
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.DrawImageUnscaled(c.Image,c.Offset);
                }
                c.Image.Dispose(); c.Image=prev;
            }
            to.Add(c);
            SyncOptions(); view.Invalidate();
        }

        // Pixelate with a block mean or apply a normalized separable Gaussian
        // kernel, extending edge pixels inside the selected rectangle.
        internal static void Filter(Bitmap image,Rectangle rect,int radius,bool gaussian)
        {
            int w=rect.Width,h=rect.Height;
            int pitch=w*4;
            byte[] pixels=new byte[checked(h*pitch)];
            BitmapData data=image.LockBits(rect,ImageLockMode.ReadWrite,PixelFormat.Format32bppPArgb);
            try
            {
                for(int y=0;y<h;y++)Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),pixels,y*pitch,pitch);
                if(gaussian)
                {
                    int[] kernel=new int[2*radius+1];
                    double sigma=Math.Max(1.0,radius/2.5);
                    int sum=0;
                    for(int x=-radius;x<=radius;x++)
                    {
                        int value=(int)Math.Round(4096*Math.Exp(-.5*x*x/(sigma*sigma)));
                        kernel[x+radius]=value; sum+=value;
                    }
                    byte[] mid=new byte[pixels.Length];
                    BlurPass(pixels,mid,w,h,kernel,sum,true);
                    BlurPass(mid,pixels,w,h,kernel,sum,false);
                }
                else
                {
                    for(int y=0;y<h;y+=radius)for(int x=0;x<w;x+=radius)
                    {
                        int right=Math.Min(x+radius,w),bottom=Math.Min(y+radius,h);
                        int n=(right-x)*(bottom-y);
                        for(int k=0;k<4;k++)
                        {
                            int sum=0;
                            for(int j=y;j<bottom;j++)for(int i=x;i<right;i++)sum+=pixels[j*pitch+i*4+k];
                            byte mean=(byte)((sum+n/2)/n);
                            for(int j=y;j<bottom;j++)for(int i=x;i<right;i++)pixels[j*pitch+i*4+k]=mean;
                        }
                    }
                }
                for(int y=0;y<h;y++)Marshal.Copy(pixels,y*pitch,IntPtr.Add(data.Scan0,y*data.Stride),pitch);
            }
            finally { image.UnlockBits(data); }
        }
        static void BlurPass(byte[] src,byte[] dst,int w,int h,int[] kernel,int sum,bool horizontal)
        {
            int radius=kernel.Length/2,stride=horizontal?4:4*w,bound=horizontal?w-1:h-1;
            Parallel.For(0,h,delegate(int y)
            {
                for(int x=0;x<w;x++)
                {
                    int pos=(y*w+x)*4,axis=horizontal?x:y;
                    int a=sum/2,b=a,g=a,r=a;
                    for(int k=-radius;k<=radius;k++)
                    {
                        int idx=pos+Math.Max(-axis,Math.Min(bound-axis,k))*stride;
                        int weight=kernel[k+radius];
                        b+=src[idx]*weight; g+=src[idx+1]*weight;
                        r+=src[idx+2]*weight; a+=src[idx+3]*weight;
                    }
                    dst[pos]=(byte)(b/sum); dst[pos+1]=(byte)(g/sum);
                    dst[pos+2]=(byte)(r/sum); dst[pos+3]=(byte)(a/sum);
                }
            });
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(inputBox.Visible)
            {
                if(keyData==Keys.Escape){inputBox.Visible=false;view.Focus();SyncOptions();return true;}
                if(keyData==(Keys.Control|Keys.Enter)){CommitText();view.Focus();return true;}
                return base.ProcessCmdKey(ref msg,keyData);
            }
            if(keyData==Keys.Escape)
            {
                if(drawing || panning)CancelGesture(); else Close();
                return true;
            }
            if(keyData==Keys.Space){spaceDown=true; view.Cursor=Cursors.Hand; return true;}
            if(drawing || panning)return base.ProcessCmdKey(ref msg,keyData);
            if(keyData==(Keys.Control|Keys.Z))Travel(past,future);
            else if(keyData==(Keys.Control|Keys.Y) || keyData==(Keys.Control|Keys.Shift|Keys.Z))Travel(future,past);
            else if(keyData==(Keys.Control|Keys.C))Emit("copy");
            else if(keyData==(Keys.Control|Keys.S))Emit("save");
            else if(keyData==(Keys.Control|Keys.P))Emit("pin");
            else if(keyData==Keys.Enter)Emit(actions.Count==4?"apply":"copy");
            else if(keyData==(Keys.Control|Keys.D0))FitView();
            else if(keyData==(Keys.Control|Keys.D1))SetZoom(1,Center);
            else if(keyData==Keys.Add || keyData==Keys.Oemplus)SetZoom(zoom*1.25f,Center);
            else if(keyData==Keys.Subtract || keyData==Keys.OemMinus)SetZoom(zoom/1.25f,Center);
            else if(keyData==Keys.OemOpenBrackets)Adjust(-1);
            else if(keyData==Keys.OemCloseBrackets)Adjust(1);
            else
            {
                int i=Array.IndexOf(Shortcuts,keyData);
                if(i<0)return base.ProcessCmdKey(ref msg,keyData);
                SelectTool((Tool)i);
            }
            return true;
        }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if(e.KeyCode==Keys.Space){spaceDown=false;if(!panning)view.Cursor=Cursors.Cross;}
            base.OnKeyUp(e);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                ready=false;
                tips.Dispose();
                ClearChanges(past); ClearChanges(future);
                if(original!=null)original.Dispose(); if(picture!=null)picture.Dispose();
                if(textFont!=null)textFont.Dispose();
                if(appIcon!=null)appIcon.Dispose();
                if(small!=null)small.Dispose();

                if(labelFont!=null)labelFont.Dispose();
            }
            base.Dispose(disposing);
        }
        sealed class View : Control
        {
            public View(){DoubleBuffered=true;SetStyle(ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);}
        }
        sealed class Command : Control
        {
            public int Glyph;
            public Color Swatch { get; set; }
            public bool Chosen,Primary;
            bool hover;
            public Command()
            {
                DoubleBuffered=true; TabStop=false; Cursor=Cursors.Hand;
                SetStyle(ControlStyles.Selectable,false);
                SetStyle(ControlStyles.ResizeRedraw,true);
                AccessibleRole=AccessibleRole.PushButton;
            }
            protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
            protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                bool chip=Glyph==20 || Glyph==21, vertical=Glyph>=0 && Glyph<12;
                Color fg=!Enabled?Color.FromArgb(166,179,186):Primary?Color.White:Chosen?Accent:Ink;
                if(Primary || (!chip && Chosen) || (hover && Enabled))
                {
                    Color fill=Primary?(hover?Color.FromArgb(5,110,96):Accent):Chosen?ActiveBg:Color.FromArgb(239,245,246);
                    using(Brush b=new SolidBrush(fill))
                    using(GraphicsPath r=new GraphicsPath())
                    {
                        int d=Math.Max(4,Math.Min(Width,Height)/3);
                        r.AddArc(0,0,d,d,180,90); r.AddArc(Width-d-1,0,d,d,270,90);
                        r.AddArc(Width-d-1,Height-d-1,d,d,0,90); r.AddArc(0,Height-d-1,d,d,90,90);r.CloseFigure();
                        g.FillPath(b,r);
                    }
                }
                if(chip)
                {
                    float side=Math.Min(Width,Height),x=Width*.5f,y=Height*.5f;
                    float radius=side*.31f;
                    using(Brush b=new SolidBrush(Swatch))g.FillEllipse(b,x-radius,y-radius,2*radius,2*radius);
                    if(Swatch.GetBrightness()>.82f)g.DrawEllipse(Pens.LightGray,x-radius,y-radius,2*radius,2*radius);
                    if(Chosen)
                    {
                        radius=side*.425f;
                        using(Pen p=new Pen(Accent,side*.064f))g.DrawEllipse(p,x-radius,y-radius,2*radius,2*radius);
                    }
                    if(Glyph==21)TextRenderer.DrawText(g,"+",Font,ClientRectangle,Swatch.GetBrightness()>.64f?Ink:Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                    return;
                }
                Rectangle textRect=ClientRectangle;
                if(Glyph>=0)
                {
                    float size=vertical?Height*.41f:Height*.54f;
                    GraphicsState state=g.Save();
                    if(vertical)
                    {
                        g.TranslateTransform((Width-size)/2,Height*.105f);
                        textRect.Y=(int)(Height*.51f);textRect.Height=(int)(Height*.44f);
                    }
                    else
                    {
                        float left=Math.Max(2,(Width-size-Font.Size*Text.Length-4)/2);
                        g.TranslateTransform(left,(Height-size)/2);
                        textRect.X=(int)(left+size+3);
                        textRect.Width=Width-textRect.X;
                    }
                    g.ScaleTransform(size/24f,size/24f);
                    DrawIcon(g,Glyph,fg);
                    g.Restore(state);
                }
                TextRenderer.DrawText(g,Text,Font,textRect,fg,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|(vertical||Glyph<0?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
            }
            static void DrawIcon(Graphics g,int kind,Color c)
            {
                using(Pen p=Stroke(c,1.85f))
                using(SolidBrush b=new SolidBrush(c))
                {
                    switch(kind)
                    {
                        case 0: g.DrawRectangle(p,3,5,18,14); break;
                        case 1: g.DrawEllipse(p,2,5,20,14); break;
                        case 2: g.DrawLine(p,4,20,20,4); g.DrawLine(p,20,4,20,13); g.DrawLine(p,20,4,11,4); break;
                        case 3: g.DrawLine(p,4,20,20,4); break;
                        case 4:
                            g.DrawPolygon(p,new Point[]{new Point(3,21),new Point(5,15),new Point(17,3),new Point(21,7),new Point(9,19)});
                            g.DrawLine(p,14,6,18,10); break;
                        case 5:
                            g.DrawLines(p,new Point[]{new Point(14,3),new Point(5,12),new Point(12,19),new Point(21,10)});
                            g.DrawPolygon(p,new Point[]{new Point(6,13),new Point(3,18),new Point(6,21),new Point(11,18)});
                            g.DrawLine(p,12,21,21,21);break;
                        case 6: g.DrawLine(p,4,5,20,5); g.DrawLine(p,12,5,12,20); g.DrawLine(p,8,20,16,20); break;
                        case 7: g.DrawEllipse(p,3,3,18,18);g.DrawLine(p,10,10,13,8);g.DrawLine(p,13,8,13,16);break;
                        case 8: for(int i=0;i<3;i++)for(int j=0;j<3;j++)if((i+j)%2==0)g.FillRectangle(b,3+i*6,3+j*6,6,6);break;
                        case 9: g.DrawBezier(p,12,2,10,6,4,11,5,16);g.DrawBezier(p,5,16,7,23,17,23,19,16);g.DrawBezier(p,19,16,20,11,14,6,12,2);g.DrawArc(p,8,10,8,8,90,70);break;
                        case 10: g.DrawPolygon(p,new Point[]{new Point(8,20),new Point(2,14),new Point(14,2),new Point(21,9),new Point(10,20)});g.DrawLine(p,7,9,14,16);g.DrawLine(p,9,20,21,20);break;
                        case 11:g.DrawLine(p,6,2,6,18);g.DrawLine(p,6,18,22,18);g.DrawLine(p,2,6,18,6);g.DrawLine(p,18,6,18,22);break;
                        case 12: case 13:
                            if(kind==13){g.TranslateTransform(24,0);g.ScaleTransform(-1,1);}
                            g.DrawLine(p,3,9,8,4);g.DrawLine(p,3,9,8,14);g.DrawLine(p,3,9,14,9);g.DrawBezier(p,14,9,23,9,23,20,14,20);break;
                        case 14:g.DrawLine(p,12,3,12,15);g.DrawLine(p,6,10,12,16);g.DrawLine(p,18,10,12,16);g.DrawLine(p,4,20,20,20);break;
                        case 15:g.DrawLine(p,7,3,17,3);g.DrawPolygon(p,new Point[]{new Point(8,3),new Point(8,10),new Point(4,14),new Point(20,14),new Point(16,10),new Point(16,3)});g.DrawLine(p,12,14,12,21);break;
                        case 16:g.DrawRectangle(p,8,8,12,13);g.DrawLines(p,new Point[]{new Point(4,16),new Point(3,16),new Point(3,3),new Point(15,3),new Point(15,4)});break;
                        case 17:g.DrawLine(p,3,12,10,18);g.DrawLine(p,10,18,21,5);break;
                    }
                }
            }
        }
    }
}
