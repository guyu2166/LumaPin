using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
[assembly:AssemblyTitle("浮贴 · LumaPin")]
[assembly:AssemblyDescription("桌面截图、标注与悬浮贴图")]
[assembly:AssemblyProduct("LumaPin")]
[assembly:AssemblyVersion("1.0.2.0")]
[assembly:AssemblyFileVersion("1.0.2.0")]
[assembly:AssemblyCopyright("Copyright © 2026 guyu2166. Noncommercial use only.")]

namespace LumaPin {
    static class Program {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        [STAThread]
        static void Main(string[] args){
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException+=delegate(object sender,ThreadExceptionEventArgs e){Desk.Error(e.Exception);};
            try{
                bool isNew;
                using(EventWaitHandle open=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\LumaPin.73A92C.Home",out isNew)){
                    if(!isNew){
                        foreach(var p in System.Diagnostics.Process.GetProcessesByName(System.Diagnostics.Process.GetCurrentProcess().ProcessName)){
                            using(p) if(p.Id!=System.Diagnostics.Process.GetCurrentProcess().Id) AllowSetForegroundWindow(p.Id);
                        }
                        open.Set();return;
                    }
                    using(Desk app=new Desk(args.Contains("/tray"),false)){
                        RegisteredWaitHandle wait=ThreadPool.RegisterWaitForSingleObject(open,delegate(object s,bool timeout){
                            app.Post(app.ShowHome);
                        },null,-1,false);
                        try { Application.Run(app); } finally { wait.Unregister(null); }
                    }
                }
            }catch(Exception error){Desk.Error(error);}
        }
    }
    internal sealed class MemoryItem:IDisposable {
        internal readonly Bitmap Image;
        internal readonly DateTime When=DateTime.Now;
        internal readonly string Label;
        internal long Bytes {get{return (long)Image.Width*Image.Height*4;}}
        internal MemoryItem(Bitmap src,string label){Image=(Bitmap)src.Clone();Label=label;}
        public void Dispose(){Image.Dispose();}
    }

    internal sealed class Desk:ApplicationContext {
        internal readonly List<PinForm> Pins=new List<PinForm>();
        internal readonly List<MemoryItem> Recent=new List<MemoryItem>();
        internal readonly Hotkeys KeysMap;
        internal readonly Icon Logo;
        // Tray, hotkey and screenshot callbacks outlive any individual dashboard.
        readonly Control dispatcher=new Control();
        HomeForm home;
        internal bool IsExiting {get{return exiting||disposed;}}
        internal HomeForm Home {
            get {
                if(!IsExiting && (home==null||home.IsDisposed))home=new HomeForm(this);
                return home;
            }
        }
        bool HomeVisible {get{return home!=null&&!home.IsDisposed&&!home.Disposing&&home.Visible;}}
        internal bool Post(Action action){
            if(IsExiting)return false;
            try {dispatcher.BeginInvoke(action);return true;}
            catch(InvalidOperationException){if(IsExiting)return false;throw;}
        }
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu;
        readonly List<EditorForm> editors=new List<EditorForm>();
        readonly bool testing;
        readonly System.Windows.Forms.Timer delay=new System.Windows.Forms.Timer();
        bool busy,dialog,fast;
        volatile bool exiting,disposed;
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        IntPtr prior;
        int serial;
        long historySize;
        Rectangle previous;
        CaptureForm capture;
        internal Desk(bool background,bool test) {
            testing=test;
            KeysMap=new Hotkeys(!testing);
            Logo=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            // Force creation on the STA before any worker can enqueue a command.
            IntPtr handle=dispatcher.Handle;
            KeysMap.Trigger+=delegate(int key){ExecuteCore(key,true);};
            delay.Tick+=delegate{delay.Stop();Take();};
            if(!testing){
                menu=new ContextMenuStrip();
                menu.Font=new Font("Microsoft YaHei UI",9.5f);
                menu.ShowImageMargin=false;
                BuildMenu();
                tray=new NotifyIcon { Icon=Logo, ContextMenuStrip=menu };
                tray.MouseClick+=delegate(object o,MouseEventArgs e){
                    if(e.Button==MouseButtons.Left)Execute(0);
                    if(e.Button==MouseButtons.Middle)ShowHome();
                };
                UpdateTray();tray.Visible=true;
                if(KeysMap.FirstRun) try {KeysMap.Save();}catch(Exception){Notice("快捷键设置仅对本次运行生效。");}
                if(!background || KeysMap.Conflict>=0) ShowHome();
                if(KeysMap.Changed)Notice("部分默认快捷键被占用，已分配可用组合。请在设置中查看。");
            }
        }
        static Form DialogOwner {
            get {return Form.ActiveForm??Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.TopMost&&f.Visible&&!f.IsDisposed);}
        }
        internal static void Error(Exception e) {
            string message=e.HResult==unchecked((int)0x800401D0)?
                "暂时无法打开剪贴板，请稍后重试。\n"+e.Message:e.Message;
            MessageBox.Show(DialogOwner,message,"浮贴",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        void Item(string title,string key,Action callback){
            ToolStripMenuItem item=new ToolStripMenuItem(title){ShortcutKeyDisplayString=key,Padding=new Padding(7,5,7,5)};
            item.Click+=delegate{Post(delegate{if(!IsExiting)callback();});};menu.Items.Add(item);
        }
        void BuildMenu(){
            while(menu.Items.Count>0){var old=menu.Items[0];menu.Items.RemoveAt(0);old.Dispose();}
            for(int i=0;i<5;i++){
                int n=i;
                if(i==3)menu.Items.Add(new ToolStripSeparator());
                Item(Hotkeys.Actions[i],KeysMap.Text(i),delegate{Execute(n);});
            }
            menu.Items.Add(new ToolStripSeparator());
            Item("贴图管理","",ShowHome);
            Item("从图片文件贴出…","",Choose);
            Item("设置与快捷键…","",Settings);
            Item("操作指南","",Help);
            menu.Items.Add(new ToolStripSeparator());
            Item("退出浮贴","",Quit);
        }
        void UpdateTray(){
            if(tray!=null)tray.Text="浮贴  ·  左键截图，右键管理\n"+KeysMap.Text(0)+"   截取并悬浮";
        }
        internal void Notice(string s){if(tray!=null)tray.ShowBalloonTip(2800,"浮贴",s,ToolTipIcon.Info);}
        internal void ShowHome(){
            if(exiting||busy||dialog)return;
            Home.RefreshList();
            if(!Home.Visible)Home.Show();
            Home.WindowState=FormWindowState.Normal;
            if(!Screen.AllScreens.Any(d=>Rectangle.Intersect(d.WorkingArea,Home.Bounds).Width>90&&Rectangle.Intersect(d.WorkingArea,Home.Bounds).Height>90))Home.CenterHere();
            Home.TopMost=true;Home.BringToFront();Home.Activate();
        }
        internal void Changed(){if(!IsExiting&&HomeVisible)home.RefreshList();}
        internal void Execute(int i){ExecuteCore(i,false);}
        void ExecuteCore(int i,bool byKey){
            if(exiting||dialog)return;
            if(busy){
                if(i<2){
                    if(capture!=null&&!capture.IsDisposed)capture.Close();
                    else if(delay.Enabled){
                        delay.Stop();busy=false;prior=IntPtr.Zero;
                    }
                }
                return;
            }
            try {
                switch(i){
                case 0:case 1:
                    busy=true;fast=i==0;
                    bool visible=HomeVisible;
                    if(visible)home.Hide();
                    prior=GetForegroundWindow();
                    delay.Interval=visible?145:byKey?10:65;
                    delay.Start();break;
                case 2:Paste();break;
                case 3:Toggle();break;
                case 4:
                    foreach(PinForm p in Pins) p.SetPass(false);
                    Changed();break;
                }
            }catch(Exception ex){Error(ex);}
        }
        void Take(){
            Bitmap image=null;
            try {
                Rectangle desktop=SystemInformation.VirtualScreen;
                image=Imaging.Desktop(desktop);
                BeginCapture(image,desktop,fast);
            }catch(Exception ex){
                if(capture!=null&&!capture.IsDisposed)capture.Dispose();
                capture=null;prior=IntPtr.Zero;
                if(image!=null)image.Dispose();
                busy=false;Error(ex);
            }
        }
        internal void BeginCapture(Bitmap image,Rectangle desktop,bool immediate) {
            string verb=null;Rectangle box=Rectangle.Empty;Color color=Color.Empty;
            busy=true;
            capture=new CaptureForm(image,desktop,previous,immediate);
            capture.Output+=delegate(string v,Rectangle a,Color c){verb=v;box=a;color=c;};
            var overlay=capture;
            overlay.FormClosed+=delegate{
                busy=false;capture=null;
                if(!exiting&&prior!=IntPtr.Zero&&IsWindowVisible(prior)&&GetForegroundWindow()==overlay.Handle)
                    SetForegroundWindow(prior);
                prior=IntPtr.Zero;
                try {
                    if(exiting||verb==null)return;
                    if(verb=="color"){Imaging.CopyColor(color);Notice("已复制 "+Imaging.Hex(color));return;}
                    previous=box;
                    Bitmap part=Imaging.Section(image,desktop,box);
                    try {
                        if(!Post(delegate{
                            using(part)if(!exiting){
                                try{SendImage(verb,part,box.Location,null,null);}
                                catch(Exception failure){
                                    if(verb!="copy"&&verb!="save")throw;
                                    // Keep the selection available for a retry after an I/O failure.
                                    Pin(part,box.Location,false);
                                    Error(new InvalidOperationException(
                                        (verb=="save"?"保存":"复制")+"失败。已保留为贴图，可右键重试。\n"+failure.Message,failure));
                                }
                            }
                        }))part.Dispose();
                    }catch{part.Dispose();throw;}
                }catch(Exception ex){Error(ex);}
                finally {image.Dispose();}
            };
            bool activeOnce=false;
            overlay.Activated+=delegate{activeOnce=GetForegroundWindow()==overlay.Handle;};
            overlay.Deactivate+=delegate{
                if(activeOnce && !exiting && overlay.Visible && !overlay.IsDisposed)
                    Post(delegate{if(!IsExiting&&!overlay.IsDisposed&&!overlay.ContainsFocus&&overlay.Visible)overlay.Close();});
            };
            overlay.Show();
        }
        void SendImage(string action,Bitmap picture,Point origin,PinForm target,Form owner){
            if(action=="pin"){Pin(picture,origin,true);return;}
            if(action=="edit"){Edit(picture,origin,target);return;}
            if(action=="apply"){
                if(target!=null&&!target.IsDisposed){
                    target.ReplaceImage(picture);target.Reveal();
                    Remember(picture,"标注");Changed();
                } else Pin(picture,origin,true);
            } else if(action=="save"){
                dialog=true;
                try{if(Imaging.Save(picture,owner??DialogOwner)&&target==null)Remember(picture,"保存");}
                finally {dialog=false;}
            } else if(action=="copy"){
                Imaging.Copy(picture);if(target==null)Remember(picture,"复制");
            }
        }
        void Edit(Bitmap picture,Point at,PinForm target){
            EditorForm e=new EditorForm(picture,target!=null);
            editors.Add(e);
            e.TopMost=true;
            e.Output+=delegate(string verb,Bitmap b){SendImage(verb,b,at,target,e);};
            e.FormClosed+=delegate{editors.Remove(e);};
            e.Show();e.Activate();
        }
        internal void Remember(Bitmap b,string label){
            const long max=96L*1024*1024;
            if(!KeysMap.Remember||(long)b.Width*b.Height*4>max)return;
            MemoryItem item=new MemoryItem(b,label);Recent.Insert(0,item);historySize+=item.Bytes;
            while(historySize>max||Recent.Count>12){
                int k=Recent.Count-1;historySize-=Recent[k].Bytes;Recent[k].Dispose();Recent.RemoveAt(k);
            }
            Changed();
        }
        internal void ClearHistory(){
            foreach(var it in Recent)it.Dispose();
            Recent.Clear();historySize=0;Changed();
        }
        internal PinForm Pin(Bitmap input,Point at,bool record){
            PinForm pin=new PinForm(input,at);
            pin.Text="贴图 "+(++serial);
            pin.Command+=delegate(string verb){
                if(verb=="pass"){
                    pin.SetPass(!pin.IsPass);
                    if(pin.IsPass)Notice(KeysMap.Active[4]?"按 "+KeysMap.Text(4)+" 可解除鼠标穿透。":"右键托盘图标，选择「解除全部穿透」。");
                    Changed();return;
                }
                if(verb=="color"){Imaging.CopyColor(pin.SampleColor);return;}
                if(verb=="help"){Help();return;}
                using(Bitmap b=pin.Snapshot()){
                    Point origin=new Point(pin.Left+1,pin.Top+1);
                    if(verb=="duplicate")Pin(b,new Point(origin.X+24,origin.Y+24),false);
                    else SendImage(verb,b,origin,pin,pin);
                }
            };
            pin.FilesDropped+=OpenFiles;
            pin.VisibleChanged+=delegate{Changed();};
            pin.FormClosed+=delegate{Pins.Remove(pin);Changed();};
            Pins.Insert(0,pin);
            if(HomeVisible)home.Hide();
            pin.Show();
            if(record)Remember(input,"贴图");
            return pin;
        }
        internal void PasteBitmap(Bitmap b,int offset){
            Rectangle r=Screen.FromPoint(Cursor.Position).WorkingArea;
            int x=Math.Max(r.Left+3,Math.Min(r.Right-b.Width-3,Cursor.Position.X-b.Width/2+offset));
            int y=Math.Max(r.Top+3,Math.Min(r.Bottom-b.Height-3,Cursor.Position.Y-b.Height/2+offset));
            Pin(b,new Point(x,y),false);
        }
        void Paste(){
            if(Clipboard.ContainsFileDropList()){
                OpenFiles(Clipboard.GetFileDropList().Cast<string>().ToArray());return;
            }
            if(Clipboard.ContainsData("PNG")){
                try {
                    using(Stream png=Clipboard.GetData("PNG") as Stream){
                        if(png!=null && png.CanSeek && png.Length<=128L*1024*1024){
                            png.Position=0;
                            using(Image image=Image.FromStream(png,false,true))
                            using(Bitmap b=Imaging.FromImage(image))PasteBitmap(b,0);
                            return;
                        }
                    }
                }catch(ArgumentException){ /* Fall through to DIB if the PNG is malformed. */ }
            }
            if(Clipboard.ContainsImage()){
                using(Image image=Clipboard.GetImage()){
                    if(image!=null)using(Bitmap b=Imaging.FromImage(image)){PasteBitmap(b,0);return;}
                }
            }
            if(Clipboard.ContainsText()){
                using(Bitmap b=Imaging.TextImage(Clipboard.GetText()))PasteBitmap(b,0);
                return;
            }
            Notice("请先复制图片、图片文件、文字或颜色值。");
        }
        internal void OpenFiles(string[] files){
            int n=0,errors=0;
            foreach(string file in files.Take(12)){
                try{using(Bitmap b=Imaging.Open(file))PasteBitmap(b,24*n);n++;}
                catch(Exception){errors++;}
            }
            if(errors!=0||files.Length>12)Notice("已贴出 "+n+" 张。每次最多打开 12 张，请检查图片格式和大小。");
        }
        internal void Choose(){
            if(dialog||busy)return;
            dialog=true;
            try{
                using(OpenFileDialog d=new OpenFileDialog()){
                    d.Title="从文件贴图";d.Filter="图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.tif;*.tiff";d.Multiselect=true;
                    d.RestoreDirectory=true;
                    if(d.ShowDialog(HomeVisible?home:DialogOwner)==DialogResult.OK)OpenFiles(d.FileNames);
                }
            }finally{dialog=false;}
        }
        internal void Toggle(){
            if(Pins.Count==0){Notice("还没有贴图。左键单击托盘图标即可截图。");return;}
            bool hide=Pins.Any(p=>p.Visible);
            foreach(var p in Pins.AsEnumerable().Reverse().ToArray()){
                if(hide)p.Hide();else p.RestoreVisibility();
            }
            Changed();
        }
        internal void Settings(){
            if(dialog||busy)return;
            dialog=true;
            try{
                KeysMap.Release();
                using(OptionsForm opt=new OptionsForm(KeysMap,Logo)){
                    if(opt.ShowDialog(HomeVisible?home:DialogOwner)==DialogResult.OK){
                        if(!KeysMap.Remember)ClearHistory();
                        if(menu!=null){BuildMenu();UpdateTray();}
                        Changed();
                    }
                }
            } finally{KeysMap.Resume();dialog=false;Changed();}
        }
        internal void Help(){
            string text=KeysMap.Text(0)+"    框选松手，立即贴出\n"+KeysMap.Text(1)+"    截图后选择标注、复制或保存\n"+KeysMap.Text(2)+"    贴出剪贴板图片、文字或色值\n"+KeysMap.Text(3)+"    隐藏或显示全部贴图\n"+KeysMap.Text(4)+"    解除鼠标穿透\n\n"+
            "截图时按住 Shift 松开鼠标，可微调选区。\n按 C 取色，R 选上次区域，Esc 取消。\n\n拖动贴图可以移动，滚轮缩放，Ctrl + 滚轮调透明度。\n空格标注，右键打开菜单，双击隐藏，Ctrl + W 关闭。\n托盘图标左键截图，右键打开贴图管理或退出程序。";
            MessageBox.Show(DialogOwner,text,"浮贴  ·  操作指南",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        internal void Quit(){
            if(dialog||exiting)return;
            if(!testing&&(Pins.Count>0||editors.Count>0)&&MessageBox.Show(DialogOwner,"退出将关闭全部贴图和标注窗口，未保存的内容会丢失。确定退出？","退出浮贴",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            exiting=true;ExitThread();
        }
        protected override void Dispose(bool disposing){
            if(disposing&&!disposed){
                disposed=true;
                exiting=true;delay.Dispose();
                if(HomeVisible)home.Hide();
                if(tray!=null){tray.Visible=false;tray.Dispose();menu.Dispose();}
                if(capture!=null)capture.Close();
                foreach(EditorForm e in editors.ToArray())e.Dispose();
                PinForm[] closing=Pins.ToArray();Pins.Clear();
                foreach(PinForm pin in closing)pin.Dispose();
                ClearHistory();
                if(home!=null&&!home.IsDisposed)home.Dispose();
                KeysMap.Dispose();dispatcher.Dispose();Logo.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
