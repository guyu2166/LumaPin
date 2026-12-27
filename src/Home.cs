using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LumaPin {
    internal sealed class HomeForm : Form {
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
        readonly Desk app;
        readonly Color ink=Color.FromArgb(26,48,58),muted=Color.FromArgb(84,106,117),teal=Color.FromArgb(8,127,112),
            rule=Color.FromArgb(222,231,234),mint=Color.FromArgb(233,247,243),pale=Color.FromArgb(246,249,250);
        readonly float scale;
        readonly Dictionary<string,Font> fonts=new Dictionary<string,Font>();
        readonly List<Pad> rows=new List<Pad>();
        readonly ToolTip tips=new ToolTip{InitialDelay=450,ReshowDelay=150};
        readonly Pad groupAction,older,newer;
        readonly Bitmap logo;
        int page;
        bool history;
        int Count {get{return history?app.Recent.Count:app.Pins.Count;}}
        int Pages {get{return Math.Max(1,(Count+2)/3);}}
        int U(int n){return (int)Math.Round(scale*n);}
        Rectangle R(int x,int y,int w,int h){return new Rectangle(U(x),U(y),U(w),U(h));}
        Font Face(int n,bool bold,string family){
            string k=n.ToString()+family+bold;
            if(!fonts.ContainsKey(k))fonts.Add(k,new Font(family,U(n),bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel));
            return fonts[k];
        }
        void Label(Graphics g,string text,int x,int y,int w,int h,int size,Color color,bool bold=false,int align=0,string family="Microsoft YaHei UI"){
            TextFormatFlags flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis;
            if(align==1)flags|=TextFormatFlags.HorizontalCenter;
            if(align==2)flags|=TextFormatFlags.Right;
            TextRenderer.DrawText(g,text,Face(size,bold,family),R(x,y,w,h),color,flags);
        }
        void Symbol(Graphics g,int id,int x,int y,int w,int h,int sz,Color color){
            Label(g,((char)id).ToString(),x,y,w,h,sz,color,false,1,"Segoe MDL2 Assets");
        }
        void Box(Graphics g,int x,int y,int w,int h,int r,Color color,Color outline){
            Rectangle a=R(x,y,w,h);a.Width--;a.Height--;int d=U(2*r);
            using(GraphicsPath p=new GraphicsPath()){
                p.AddArc(a.Left,a.Top,d,d,180,90);p.AddArc(a.Right-d,a.Top,d,d,270,90);
                p.AddArc(a.Right-d,a.Bottom-d,d,d,0,90);p.AddArc(a.Left,a.Bottom-d,d,d,90,90);p.CloseFigure();
                using(Brush fill=new SolidBrush(color))g.FillPath(fill,p);
                if(outline!=Color.Empty)using(Pen line=new Pen(outline,Math.Max(1,scale)))g.DrawPath(line,p);
            }
        }
        internal HomeForm(Desk controller){
            app=controller;Icon=app.Logo;Text="浮贴 · LumaPin";
            FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;KeyPreview=true;DoubleBuffered=true;
            AllowDrop=true;TopMost=true;BackColor=Color.White;
            Rectangle work=Screen.FromPoint(Cursor.Position).WorkingArea;
            using(Graphics g=CreateGraphics())scale=Math.Min(g.DpiX/96f,Math.Min((work.Width-15)/536f,(work.Height-15)/574f));
            ClientSize=R(0,0,536,574).Size;
            using(Icon ico=new Icon(app.Logo,Math.Max(32,U(36)),Math.Max(32,U(36))))logo=ico.ToBitmap();
            CenterHere();
            Add("设置与快捷键",384,16,72,34,delegate(Graphics g,bool over){
                if(over)Box(g,0,0,72,34,7,pale,Color.Empty);
                Symbol(g,0xE713,5,0,22,34,16,muted);Label(g,"设置",32,0,38,34,14,muted);
            },app.Settings);
            Add("关闭面板，保留托盘和快捷键",473,16,38,34,delegate(Graphics g,bool over){
                if(over)Box(g,0,0,38,34,7,pale,Color.Empty);
                Symbol(g,0xE711,0,0,38,34,15,muted);
            },Hide);
            Add("截取并悬浮",24,72,488,88,delegate(Graphics g,bool over){
                Box(g,0,0,488,88,13,over?Color.FromArgb(6,111,100):teal,Color.Empty);
                Box(g,19,19,50,50,11,Color.FromArgb(35,147,130),Color.Empty);
                using(Pen pen=new Pen(Color.White,2.1f*scale)){
                    pen.StartCap=pen.EndCap=LineCap.Round;
                    foreach(int i in new[]{-1,1})foreach(int j in new[]{-1,1}){
                        int x=44+i*12,y=44+j*12;
                        g.DrawLines(pen,new[]{new Point(U(x-i*6),U(y)),new Point(U(x),U(y)),new Point(U(x),U(y-j*6))});
                    }
                }
                Symbol(g,0xE718,32,32,24,24,14,Color.White);
                Label(g,"截取并悬浮",86,15,192,31,20,Color.White,true);
                Label(g,"框选后松开鼠标，截图即刻置顶",87,46,235,25,13,Color.FromArgb(222,249,243));
                Box(g,320,26,148,36,8,Color.FromArgb(6,110,98),Color.FromArgb(97,185,171));
                Label(g,app.KeysMap.Text(0),320,26,148,36,14,Color.White,true,1,"Segoe UI");
            },delegate{app.Execute(0);});
            Secondary(1,24,0xE70F);Secondary(2,274,0xE77F);
            Add("当前贴图",24,257,98,40,delegate(Graphics g,bool over){Tab(g,over,"当前贴图",app.Pins.Count,!history);},delegate{Switch(false);});
            Add("最近截图",134,257,98,40,delegate(Graphics g,bool over){Tab(g,over,"最近截图",app.Recent.Count,history);},delegate{Switch(true);});
            groupAction=Add("管理全部",339,257,87,38,delegate(Graphics g,bool over){
                Label(g,history?"清空记录":app.Pins.Any(p=>p.Visible)?"全部隐藏":"全部显示",0,0,87,38,13,over?ink:teal,false,1);
            },delegate{if(history)app.ClearHistory();else app.Toggle();});
            Add("从文件贴图",430,257,82,38,delegate(Graphics g,bool over){
                Symbol(g,0xE8E5,0,0,20,38,14,teal);Label(g,"打开图片",23,0,59,38,13,over?ink:teal);
            },app.Choose);
            newer=Add("上一页",181,491,34,27,delegate(Graphics g,bool over){Symbol(g,0xE76B,0,0,34,27,12,over?ink:teal);},delegate{page--;RefreshList();});
            older=Add("下一页",321,491,34,27,delegate(Graphics g,bool over){Symbol(g,0xE76C,0,0,34,27,12,over?ink:teal);},delegate{page++;RefreshList();});
            Add("操作指南",342,531,80,33,delegate(Graphics g,bool over){Label(g,"操作指南",0,0,80,33,13,over?teal:muted,false,1);},app.Help);
            Add("退出浮贴",429,531,83,33,delegate(Graphics g,bool over){Label(g,"退出程序",0,0,83,33,13,over?Color.Firebrick:muted,false,1);},app.Quit);
            RefreshList();
        }
        void Secondary(int i,int x,int icon){
            Add(Hotkeys.Actions[i],x,172,238,67,delegate(Graphics g,bool over){
                Box(g,0,0,238,67,10,over?mint:Color.White,over?teal:rule);
                Symbol(g,icon,10,0,46,67,22,teal);
                Label(g,Hotkeys.Actions[i],62,9,168,24,15,ink,true);
                Label(g,app.KeysMap.Text(i),62,33,168,22,13,muted,false,0,"Segoe UI");
            },delegate{app.Execute(i);});
        }
        void Tab(Graphics g,bool over,string s,int n,bool selected){
            Label(g,s,0,0,69,37,15,selected||over?ink:muted,selected);
            Box(g,68,9,26,20,8,selected?mint:pale,Color.Empty);
            Label(g,n.ToString(),68,9,26,20,12,selected?teal:muted,true,1,"Segoe UI");
            if(selected)using(Brush b=new SolidBrush(teal))g.FillRectangle(b,R(0,37,94,3));
        }
        void Switch(bool recent){history=recent;page=0;RefreshList();}
        internal void CenterHere(){
            Rectangle work=Screen.FromPoint(Cursor.Position).WorkingArea;
            Location=new Point(work.X+(work.Width-Width)/2,work.Y+(work.Height-Height)/2);
        }
        Pad Add(string name,int x,int y,int w,int h,Action<Graphics,bool> draw,Action click){
            Pad b=new Pad{AccessibleName=name,Bounds=R(x,y,w,h),Draw=draw,Cursor=Cursors.Hand};
            b.Click+=delegate{click();};
            Controls.Add(b);tips.SetToolTip(b,name);
            return b;
        }
        internal void RefreshList(){
            if(app.IsExiting||Disposing||IsDisposed||groupAction==null)return;
            SuspendLayout();
            foreach(var item in rows){tips.SetToolTip(item,null);item.Dispose();}
            rows.Clear();
            page=Math.Max(0,Math.Min(page,Pages-1));
            groupAction.Visible=Count>0;
            older.Visible=page+1<Pages;newer.Visible=page>0;
            for(int i=0;i<3&&i+3*page<Count;i++)CreateRow(i+3*page,i);
            Invalidate(true);ResumeLayout();
        }
        void CreateRow(int id,int line){
            PinForm pin=history?null:app.Pins[id];
            MemoryItem past=history?app.Recent[id]:null;
            bool previous=history;
            Bitmap thumb=previous?Imaging.Thumbnail(past.Image,U(74),U(43)):pin.Preview(U(74),U(43));
            int top=303+line*62;
            string name=previous?past.Label+"  ·  "+past.When.ToString("HH:mm:ss"):pin.Text;
            Size size=previous?past.Image.Size:pin.ImageSize;
            string info=size.Width+" × "+size.Height+" px";
            if(!previous)info+="    ·    "+(!pin.Visible?"已隐藏":pin.IsPass?"鼠标穿透":pin.TopMost?"已置顶":"未置顶");
            Pad open=Add(previous?"重新贴出":"定位贴图并解除穿透",24,top,previous?488:390,57,delegate(Graphics g,bool over){
                if(over)Box(g,0,0,previous?488:390,57,7,pale,Color.Empty);
                Box(g,3,4,85,49,6,pale,rule);
                g.DrawImageUnscaled(thumb,U(45)-thumb.Width/2,U(28)-thumb.Height/2);
                Label(g,name,102,4,193,24,14,ink,true);
                Label(g,info,102,27,229,23,12,muted);
                Label(g,previous?"重新贴出":pin.Visible?"定位":"显示",previous?390:327,0,previous?94:59,57,13,over?ink:teal,false,1);
            },delegate{
                if(previous)app.PasteBitmap(past.Image,0);
                else if(!pin.IsDisposed){Hide();pin.Reveal();}
            });
            open.Disposed+=delegate{thumb.Dispose();};
            rows.Add(open);
            if(!previous){
                rows.Add(Add(pin.Visible?"隐藏":"显示",418,top,48,57,delegate(Graphics g,bool over){
                    Symbol(g,pin.Visible?0xED1A:0xE7B3,0,0,48,57,16,over?teal:muted);
                },delegate{if(!pin.IsDisposed){if(pin.Visible)pin.Hide();else pin.Reveal();}}));
                rows.Add(Add("关闭贴图",468,top,44,57,delegate(Graphics g,bool over){
                    Symbol(g,0xE711,0,0,44,57,13,over?Color.Firebrick:muted);
                },delegate{if(!pin.IsDisposed)pin.Close();}));
            }
        }
        void Empty(Graphics g){
            Box(g,230,342,64,43,7,Color.FromArgb(216,236,233),Color.Empty);
            Box(g,244,329,63,43,7,Color.White,Color.FromArgb(107,181,168));
            Symbol(g,history?0xE81C:0xE718,244,329,63,43,22,teal);
            string title=history?(app.KeysMap.Remember?"本次还没有截图":"截图记录已停用"):"把想看的内容留在手边";
            string hint=history?(app.KeysMap.Remember?"最近截图只保留在内存中，退出程序后清空":"可在设置中开启本次运行的截图记录"):"拖动贴图换位置，滚轮缩放，双击隐藏。";
            Label(g,title,18,397,500,30,16,ink,true,1);
            Label(g,hint,18,430,500,26,13,muted,false,1);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            Graphics g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(Pen p=new Pen(rule)){
                g.DrawLine(p,U(24),U(297),U(512),U(297));g.DrawLine(p,1,U(521),Width-1,U(521));
            }
            using(Pen p=new Pen(Color.FromArgb(165,185,193)))g.DrawRectangle(p,0,0,Width-1,Height-1);
            g.DrawImage(logo,R(24,17,34,34));
            Label(g,"浮贴",68,14,54,38,21,ink,true);
            Label(g,"LumaPin",121,17,110,35,16,muted,false,0,"Segoe UI");
            if(Count==0)Empty(g);
            if(Pages>1)Label(g,(page+1)+"   /   "+Pages,216,491,104,27,12,muted,false,1);
            bool conflict=app.KeysMap.Conflict>=0;
            using(Brush b=new SolidBrush(conflict?Color.DarkOrange:teal))g.FillEllipse(b,R(26,544,8,8));
            Label(g,conflict?"有快捷键被占用，请在设置中更换":"关闭面板后，仍可用快捷键或托盘截图",44,531,297,33,12,muted);
        }
        protected override void OnMouseDown(MouseEventArgs e){
            if(e.Button==MouseButtons.Left&&e.Y<U(66)){ReleaseCapture();SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);}
            base.OnMouseDown(e);
        }
        protected override void OnFormClosing(FormClosingEventArgs e){
            // A direct WM_CLOSE (including Process.CloseMainWindow) is reported as
            // TaskManagerClosing. Only the dashboard should disappear in either case.
            if(!app.IsExiting && (e.CloseReason==CloseReason.UserClosing ||
                 e.CloseReason==CloseReason.TaskManagerClosing)){e.Cancel=true;Hide();}
            base.OnFormClosing(e);
        }
        protected override void OnActivated(EventArgs e){base.OnActivated(e);RefreshList();}
        protected override bool ProcessCmdKey(ref Message m,Keys key){
            if(key==Keys.Escape){Hide();return true;}
            if(key==(Keys.Control|Keys.V)){app.Execute(2);return true;}
            if(key==(Keys.Control|Keys.O)){app.Choose();return true;}
            return base.ProcessCmdKey(ref m,key);
        }
        protected override void OnDragEnter(DragEventArgs e){
            if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy&e.AllowedEffect;
            base.OnDragEnter(e);
        }
        protected override void OnDragDrop(DragEventArgs e){
            var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(paths!=null)app.OpenFiles(paths);
            base.OnDragDrop(e);
        }
        protected override void Dispose(bool disposing){
            if(disposing&&!IsDisposed){tips.Dispose();logo.Dispose();foreach(Font f in fonts.Values)f.Dispose();}
            base.Dispose(disposing);
        }
        sealed class Pad:Button {
            public Action<Graphics,bool> Draw;
            bool over;
            public Pad(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;DoubleBuffered=true;UseVisualStyleBackColor=false;BackColor=Color.White;}
            protected override void OnMouseEnter(EventArgs e){over=true;Invalidate();base.OnMouseEnter(e);}
            protected override void OnMouseLeave(EventArgs e){over=false;Invalidate();base.OnMouseLeave(e);}
            protected override void OnPaint(PaintEventArgs e){
                e.Graphics.Clear(Color.White);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                Draw(e.Graphics,over);
                if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-3,-3));
            }
        }
    }
}
