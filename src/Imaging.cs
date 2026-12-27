using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LumaPin {
    internal static class Imaging {
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("gdi32.dll",SetLastError=true)]
        static extern bool BitBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int x0,int y0,uint rop);
        internal static Bitmap Desktop(Rectangle area) {
            // Store as RGB: BitBlt does not initialize the alpha byte on all display drivers.
            Bitmap image=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
            try {
                DwmFlush();
                IntPtr dc=GetDC(IntPtr.Zero);
                if(dc==IntPtr.Zero)throw new InvalidOperationException("无法读取当前桌面。");
                try{
                    using(Graphics g=Graphics.FromImage(image)){
                        IntPtr dest=g.GetHdc();
                        try{
                            if(!BitBlt(dest,0,0,area.Width,area.Height,dc,area.Left,area.Top,0x40CC0020))
                               throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                        } finally{ g.ReleaseHdc(dest); }
                    }
                }finally{ReleaseDC(IntPtr.Zero,dc);}
                return image;
            }catch{image.Dispose();throw;}
        }
        internal static Bitmap Section(Bitmap frame,Rectangle desktop,Rectangle selected) {
            if(!desktop.Contains(selected) || selected.Width<1 || selected.Height<1)
                throw new InvalidOperationException("屏幕布局已更改，请重新截图。");
            selected.Offset(-desktop.Left,-desktop.Top);
            return frame.Clone(selected,PixelFormat.Format32bppRgb);
        }
        // EXIF tag 0x0112 is one unsigned SHORT. Decode only JPEGs and leave
        // the original pixels in place when orientation metadata is missing.
        static RotateFlipType JpegTransform(Image img){
            const RotateFlipType none=RotateFlipType.RotateNoneFlipNone;
            if(img.RawFormat.Guid!=ImageFormat.Jpeg.Guid)return none;
            try {
                PropertyItem field=img.GetPropertyItem(0x0112);
                if(field==null || field.Type!=3 || field.Len!=2 || field.Value==null || field.Value.Length!=2)return none;
                switch(BitConverter.ToUInt16(field.Value,0)){
                    case 2:return RotateFlipType.RotateNoneFlipX;
                    case 3:return RotateFlipType.Rotate180FlipNone;
                    case 4:return RotateFlipType.RotateNoneFlipY;
                    case 5:return RotateFlipType.Rotate90FlipX;
                    case 6:return RotateFlipType.Rotate90FlipNone;
                    case 7:return RotateFlipType.Rotate270FlipX;
                    case 8:return RotateFlipType.Rotate270FlipNone;
                    default:return none;
                }
            } catch(ArgumentException){return none;}
              catch(ExternalException){return none;}
        }
        internal static Bitmap FromImage(Image img) {
            if(img.Width>24000||img.Height>24000||(long)img.Width*img.Height>48000000)
                throw new InvalidOperationException("图片过大，请选用不超过 4800 万像素且单边不超过 24000 像素的图片。");
            RotateFlipType transform=JpegTransform(img);
            Bitmap b=new Bitmap(img.Width,img.Height,PixelFormat.Format32bppArgb);
            try {
                using(Graphics g=Graphics.FromImage(b)){
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.DrawImage(img,new Rectangle(0,0,b.Width,b.Height),0,0,b.Width,b.Height,GraphicsUnit.Pixel);
                }
                // Rotate the independent raster, leaving the caller's image
                // unchanged. The new bitmap has no EXIF tag to apply twice.
                if(transform!=RotateFlipType.RotateNoneFlipNone)b.RotateFlip(transform);
                return b;
            } catch {b.Dispose();throw;}
        }
        internal static Bitmap Open(string path) {
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(!new System.Collections.Generic.HashSet<string>{".png",".jpg",".jpeg",".bmp",".gif",".ico",".tiff",".tif"}.Contains(ext))
                throw new InvalidOperationException("请选择 PNG、JPEG、BMP、GIF、ICO 或 TIFF 图片。");
            using(FileStream fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
                if(fs.Length>128*1024*1024) throw new InvalidOperationException("文件大于 128 MB，请选择较小的文件。");
                using(Image im=Image.FromStream(fs,false,true)) return FromImage(im);
            }
        }
        internal static void Copy(Bitmap source) {
            using(Bitmap copy=FromImage(source))
            using(MemoryStream png=new MemoryStream()){
                copy.Save(png,ImageFormat.Png);png.Position=0;
                DataObject data=new DataObject();
                data.SetData("PNG",false,png);data.SetImage(copy);
                Clipboard.SetDataObject(data,true,6,50);
            }
        }
        internal static string Hex(Color c){return "#"+(c.ToArgb()&0xFFFFFF).ToString("X6");}
        internal static void CopyColor(Color c){Clipboard.SetDataObject(Hex(c),true,6,50);}
        internal static bool Save(Bitmap b,Form owner){
            using(SaveFileDialog d=new SaveFileDialog()){
                d.Title="保存图片";
                d.Filter="PNG 图片|*.png|JPEG 图片|*.jpg;*.jpeg|BMP 位图|*.bmp";
                d.AddExtension=true;d.OverwritePrompt=true;d.RestoreDirectory=true;
                d.FileName="浮贴_"+DateTime.Now.ToString("yyyyMMdd_HHmmss");
                if(d.ShowDialog(owner)!=DialogResult.OK)return false;
                string ext=Path.GetExtension(d.FileName).ToLowerInvariant();
                ImageFormat format=ext==".bmp"?ImageFormat.Bmp:(ext==".jpg"||ext==".jpeg")?ImageFormat.Jpeg:ext==".png"?ImageFormat.Png:null;
                if(format==null) throw new InvalidOperationException("保存格式请选择 PNG、JPG 或 BMP。");
                SaveAtomic(b,d.FileName,format);
                return true;
            }
        }

        // Encode and flush on the destination volume before touching any existing
        // image. A failed replacement must never fall back to truncating it.
        internal static void SaveAtomic(Bitmap image,string destination,ImageFormat format){
            string path=Path.GetFullPath(destination);
            bool replace=File.Exists(path);
            string tmp=Path.Combine(Path.GetDirectoryName(path),".lumapin-"+Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try {
                using(FileStream stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    created=true;
                    image.Save(stream,format);
                    stream.Flush(true);
                }
                if(replace) File.Replace(tmp,path,null);
                else File.Move(tmp,path);
                created=false;
            } finally {
                if(created) {
                    // Cleanup is best effort. Do not mask the original error.
                    try {File.Delete(tmp);} catch(IOException){} catch(UnauthorizedAccessException){}
                }
            }
        }
        internal static bool ParseColor(string text,out Color color){
            color=Color.Empty;
            string s=text.Trim();
            if(Regex.IsMatch(s,@"^#([A-Fa-f0-9]{3}|[A-Fa-f0-9]{6})$")){
                color=ColorTranslator.FromHtml(s);return true;
            }
            Match m=Regex.Match(s,@"^rgb\(\s*([0-9]{1,3})\s*,\s*([0-9]{1,3})\s*,\s*([0-9]{1,3})\s*\)$",RegexOptions.IgnoreCase);
            if(!m.Success)return false;
            int r=int.Parse(m.Groups[1].Value),g=int.Parse(m.Groups[2].Value),b=int.Parse(m.Groups[3].Value);
            if(r>255||g>255||b>255)return false;
            color=Color.FromArgb(r,g,b);return true;
        }
        internal static Bitmap TextImage(string text) {
            if(string.IsNullOrWhiteSpace(text))throw new InvalidOperationException("剪贴板中没有可贴出的内容。");
            if(text.Length>12000)throw new InvalidOperationException("文字过长，请分段复制，每次最多 12000 个字符。");
            Color color;
            if(ParseColor(text,out color)){
                Bitmap badge=new Bitmap(308,130);
                using(Graphics g=Graphics.FromImage(badge))
                using(Font big=new Font("Segoe UI",27,FontStyle.Bold,GraphicsUnit.Pixel))
                using(Font small=new Font("Segoe UI",16,FontStyle.Regular,GraphicsUnit.Pixel))
                using(Brush fill=new SolidBrush(color))
                using(Brush ink=new SolidBrush(Color.FromArgb(23,43,52))){
                    g.Clear(Color.White);g.FillRectangle(fill,14,14,100,102);
                    g.DrawString(Hex(color),big,ink,127,28);
                    g.DrawString(string.Format("RGB   {0}, {1}, {2}",color.R,color.G,color.B),small,ink,130,74);
                }
                return badge;
            }
            using(Font f=new Font("Microsoft YaHei UI",19,GraphicsUnit.Pixel))
            using(StringFormat fmt=new StringFormat()){
                fmt.Trimming=StringTrimming.None;
                SizeF size;
                using(Bitmap tmp=new Bitmap(1,1))using(Graphics g=Graphics.FromImage(tmp))size=g.MeasureString(text,f,720,fmt);
                if(size.Height>6000)throw new InvalidOperationException("文字行数较多，请分段贴出。");
                Bitmap b=new Bitmap(Math.Max(96,(int)Math.Ceiling(size.Width)+46),Math.Max(65,(int)Math.Ceiling(size.Height)+40));
                using(Graphics g=Graphics.FromImage(b))using(Brush ink=new SolidBrush(Color.FromArgb(23,43,52))){
                    g.Clear(Color.FromArgb(255,253,239));g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(text,f,ink,new RectangleF(21,18,720,b.Height-18),fmt);
                }
                return b;
            }
        }
        internal static Bitmap Thumbnail(Bitmap source,int w,int h){
            double ratio=Math.Min(1,Math.Min((double)w/source.Width,(double)h/source.Height));
            Bitmap b=new Bitmap(Math.Max(1,(int)Math.Round(source.Width*ratio)),Math.Max(1,(int)Math.Round(source.Height*ratio)));
            using(Graphics g=Graphics.FromImage(b)){
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawImage(source,0,0,b.Width,b.Height);
            }
            return b;
        }
    }
}
