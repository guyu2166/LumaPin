using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

namespace LumaPin {
    internal sealed class OptionsForm:Form {
        readonly Hotkeys map;
        readonly ShortcutBox[] inputs=new ShortcutBox[Hotkeys.Actions.Length];
        readonly CheckBox history=new CheckBox(), startup=new CheckBox();
        readonly float scale;
        int U(int value){return (int)Math.Round(value*scale);}
        void Place(Control c,int x,int y,int w,int h){
            c.SetBounds(U(x),U(y),U(w),U(h));
            Controls.Add(c);
        }
        Label CaptionAt(string s,int x,int y,int w,int h,bool title){
            Label label=new Label{Text=s,TextAlign=ContentAlignment.MiddleLeft,ForeColor=title?Color.FromArgb(26,45,54):Color.FromArgb(70,90,103)};
            if(title) label.Font=new Font("Microsoft YaHei UI",U(18),FontStyle.Bold,GraphicsUnit.Pixel);
            Place(label,x,y,w,h);return label;
        }
        Button ButtonAt(string name,int x,int y,int width,bool primary,Action click){
            var b=new Button{Text=name,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
            b.FlatAppearance.BorderSize=0;
            b.BackColor=primary?Color.FromArgb(8,127,112):Color.FromArgb(239,244,246);
            b.ForeColor=primary?Color.White:Color.FromArgb(33,55,67);
            b.Click+=delegate{click();};
            Place(b,x,y,width,36);
            return b;
        }
        internal OptionsForm(Hotkeys keys,Icon logo){
            map=keys;
            BackColor=Color.White;Text="浮贴设置";Icon=logo;
            StartPosition=FormStartPosition.Manual;FormBorderStyle=FormBorderStyle.FixedDialog;
            MinimizeBox=MaximizeBox=false;ShowInTaskbar=false;TopMost=true;
            AutoScaleMode=AutoScaleMode.None;
            Rectangle work=Screen.FromPoint(Cursor.Position).WorkingArea;
            using(Graphics g=CreateGraphics())scale=Math.Min(Math.Min((work.Height-65)/500f,(work.Width-25)/458f),g.DpiX/96f);
            Font=new Font("Microsoft YaHei UI",U(14),GraphicsUnit.Pixel);
            ClientSize=new Size(U(458),U(500));
            Location=new Point(work.X+(work.Width-Width)/2,work.Y+(work.Height-Height)/2);
            CaptionAt("全局快捷键",26,15,400,32,true);
            CaptionAt("选中右侧输入框后按下新组合，按退格键可停用。",26,49,425,25,false);
            for(int i=0;i<inputs.Length;i++){
                CaptionAt(Hotkeys.Actions[i],28,86+40*i,178,30,false);
                inputs[i]=new ShortcutBox();
                inputs[i].Shortcut=keys.Current[i];
                Place(inputs[i],212,90+i*40,218,27);
            }
            CaptionAt("常规",26,292,400,32,true);
            startup.Text="登录 Windows 后自动启动并收至托盘";
            startup.Checked=Hotkeys.AtLogin;
            history.Text="仅在内存中保留最近截图，退出时清空";
            history.Checked=map.Remember;
            Place(startup,28,330,400,30);Place(history,28,362,400,30);
            var tip=CaptionAt("最多 12 张，共 96 MB。关闭此项会清空现有截图记录。",46,391,390,22,false);
            tip.Font=new Font("Microsoft YaHei UI",U(12),GraphicsUnit.Pixel);
            ButtonAt("恢复默认键位",26,439,133,false,delegate{
                var defaults=Hotkeys.Standard();
                for(int i=0;i<inputs.Length;i++) inputs[i].Shortcut=defaults[i];
            });
            CancelButton=ButtonAt("取消",239,439,87,false,delegate{DialogResult=DialogResult.Cancel;});
            AcceptButton=ButtonAt("保存设置",335,439,96,true,SaveSettings);
        }
        void SaveSettings(){
            try{
                map.Change(inputs.Select(b=>b.Shortcut).ToArray(),history.Checked,startup.Checked);
                DialogResult=DialogResult.OK;
            }catch(Exception e){MessageBox.Show(this,e.Message,"设置未保存",MessageBoxButtons.OK,MessageBoxIcon.Information);}
        }
        sealed class ShortcutBox:TextBox{
            Keys data;
            public Keys Shortcut { get{return data;} set{data=value;Text=Hotkeys.Label(value);SelectAll();} }
            public ShortcutBox(){ReadOnly=true;BackColor=Color.FromArgb(246,249,250);BorderStyle=BorderStyle.FixedSingle;TextAlign=HorizontalAlignment.Center;ShortcutsEnabled=false;}
            protected override bool ProcessCmdKey(ref Message m,Keys value){
                if(value==Keys.Escape||value==Keys.Tab||value==(Keys.Tab|Keys.Shift)||value==Keys.Enter||value==(Keys.Alt|Keys.F4))return base.ProcessCmdKey(ref m,value);
                if(value==Keys.Back||value==Keys.Delete)Shortcut=Keys.None;
                else if(Hotkeys.Valid(value))Shortcut=value;
                else if((value&Keys.KeyCode)!=Keys.ControlKey&&(value&Keys.KeyCode)!=Keys.Menu&&(value&Keys.KeyCode)!=Keys.ShiftKey){
                    Text="请用 Ctrl / Alt 组合或 F1–F11";
                    ForeColor=Color.FromArgb(163,62,41);
                    return true;
                }
                ForeColor=Color.FromArgb(23,43,52);
                return true;
            }
            protected override void OnLeave(EventArgs e){Text=Hotkeys.Label(data);ForeColor=Color.FromArgb(23,43,52);base.OnLeave(e);}
        }
    }
}
