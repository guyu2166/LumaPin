using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LumaPin {
    // Global keys are reserved only while this message window exists.
    internal sealed class Hotkeys : NativeWindow, IDisposable {
        [DllImport("user32.dll",SetLastError=true)]
        static extern bool RegisterHotKey(IntPtr w,int id,uint flags,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr w,int id);
        internal static readonly string[] Actions={"截取并悬浮","截图与标注","贴出剪贴板","隐藏 / 显示全部","解除全部穿透"};
        internal static readonly Keys[] Defaults={Keys.X,Keys.S,Keys.T,Keys.H,Keys.R};
        internal static Keys[] Standard() {return Defaults.Select(k=>k|Keys.Control|Keys.Alt).ToArray();}
        internal Keys[] Current=Standard();
        internal readonly bool[] Active=new bool[Actions.Length];
        internal bool Remember=true, FirstRun, Changed;
        internal event Action<int> Trigger;
        const int BaseID=0x330;
        const string LoginKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        static readonly string Settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaPin","settings.ini");
        internal static bool AtLogin {
            get { using(RegistryKey k=Registry.CurrentUser.OpenSubKey(LoginKey)) {
                return k!=null && string.Equals(k.GetValue("LumaPin") as string,LoginString,StringComparison.OrdinalIgnoreCase); } }
            set {
                if (AtLogin==value) return;
                using(RegistryKey k=Registry.CurrentUser.CreateSubKey(LoginKey)) {
                    if (value) k.SetValue("LumaPin",LoginString);
                    else k.DeleteValue("LumaPin",false);
                }
            }
        }
        static string LoginString { get{return "\""+Application.ExecutablePath+"\" /tray";} }
        internal static string Label(Keys k) {
            Keys key=k&Keys.KeyCode;
            string s=key>=Keys.D0 && key<=Keys.D9 ? ((int)key-(int)Keys.D0).ToString():key.ToString();
            return k==Keys.None?"未设置":((k&Keys.Control)!=0?"Ctrl + ":"")+((k&Keys.Alt)!=0?"Alt + ":"")+((k&Keys.Shift)!=0?"Shift + ":"")+s;
        }
        internal string Text(int i){return Active[i]?Label(Current[i]):Current[i]==Keys.None?"未设置":"快捷键冲突";}
        internal static bool Valid(Keys data){
            Keys key=data&Keys.KeyCode;
            return data==Keys.None || (key>=Keys.F1&&key<=Keys.F11) ||
              (((key>=Keys.A&&key<=Keys.Z)||(key>=Keys.D0&&key<=Keys.D9)) && ((data&(Keys.Control|Keys.Alt))!=0));
        }
        internal Hotkeys(bool useSettings){
            CreateHandle(new CreateParams{ Caption="LumaPin.Hotkeys", Parent=new IntPtr(-3) });
            FirstRun=!useSettings || !File.Exists(Settings);
            if(useSettings && !FirstRun) try {
                string[] a=File.ReadAllLines(Settings);
                for (int i=0;i<Current.Length && i<a.Length;i++){
                    int v;
                    if (int.TryParse(a[i],out v)&&Valid((Keys)v)) Current[i]=(Keys)v;
                }
                if(a.Length>Current.Length) Remember=a[Current.Length]!="0";
            } catch(IOException){ }
            Bind();
            for(int i=0; i<Current.Length; i++){
                if(Current[i]==Keys.None || Active[i]) continue;
                // Don't silently replace a shortcut the user set explicitly.
                if(!FirstRun) continue;
                Keys old=Current[i];
                foreach(Keys key in new Keys[]{Keys.F6,Keys.F7,Keys.F8,Keys.F9,Keys.F10,Keys.F11}){
                    Keys k=key|Keys.Control|Keys.Alt;
                    if(!Current.Contains(k)&&Register(i,k)){Current[i]=k;Active[i]=true;Changed=true;break;}
                }
                if(!Active[i])Current[i]=old;
            }
        }
        bool Register(int i,Keys k){
            uint flags=0x4000;
            if ((k&Keys.Alt)!=0) flags|=1;
            if ((k&Keys.Control)!=0) flags|=2;
            if ((k&Keys.Shift)!=0) flags|=4;
            return k!=Keys.None && RegisterHotKey(Handle,BaseID+i,flags,(uint)(k&Keys.KeyCode));
        }
        void Bind(){for(int i=0;i<Current.Length;i++) Active[i]=Register(i,Current[i]);}
        internal void Release(){for(int i=0;i<Current.Length;i++)if(Active[i]) {UnregisterHotKey(Handle,BaseID+i);Active[i]=false;}}
        internal void Resume(){Release();Bind();}
        internal int Conflict {get{for(int i=0;i<Current.Length;i++) if(Current[i]!=Keys.None&&!Active[i]) return i; return -1;}}
        internal void Save(){
            string folder=Path.GetDirectoryName(Settings);Directory.CreateDirectory(folder);
            string tmp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
            File.WriteAllLines(tmp,Current.Select(k=>((int)k).ToString()).Concat(new string[]{Remember?"1":"0"}),Encoding.UTF8);
            if(File.Exists(Settings)) File.Replace(tmp,Settings,null);else File.Move(tmp,Settings);
        }
        internal void Change(Keys[] next,bool remember,bool login){
            if(next.Where(k=>k!=Keys.None).Distinct().Count()!=next.Count(k=>k!=Keys.None))
                throw new InvalidOperationException("同一组快捷键只能用于一个操作。");
            Keys[] old=Current;
            bool prev=Remember,auto=AtLogin;
            Release();
            try{
                Current=(Keys[])next.Clone();Bind();
                int i=Conflict;
                if(i>=0) throw new InvalidOperationException(Actions[i]+"的 "+Label(Current[i])+" 已被占用，请更换快捷键。");
                Remember=remember;
                AtLogin=login;
                Save();
                Changed=false;
            } catch {
                Release();Current=old;Remember=prev;
                if(auto!=login)AtLogin=auto;
                throw;
            }
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x312){
                int i=m.WParam.ToInt32()-BaseID;
                if(i>=0&&i<Current.Length&&Active[i]&&Trigger!=null)Trigger(i);
                return;
            }
            base.WndProc(ref m);
        }
        public void Dispose(){Release();DestroyHandle();}
    }
}
