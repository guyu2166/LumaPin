using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
class Logo {
 static GraphicsPath Square(float x,float y,float w,float h,float r){
  GraphicsPath p=new GraphicsPath();float a=r*2;
  p.AddArc(x,y,a,a,180,90);p.AddArc(x+w-a,y,a,a,270,90);
  p.AddArc(x+w-a,y+h-a,a,a,0,90);p.AddArc(x,y+h-a,a,a,90,90);p.CloseFigure();return p;
 }
 static void Main(){
  int[] sizes={16,20,24,32,40,48,64,128,256};
  using(BinaryWriter w=new BinaryWriter(File.Create("src/LumaPin.ico"))){
   w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
   int pos=6+16*sizes.Length;
   foreach(int n in sizes){
    using(Bitmap b=new Bitmap(n,n))using(Graphics g=Graphics.FromImage(b))using(MemoryStream m=new MemoryStream()){
     g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(n/128f,n/128f);
     using(LinearGradientBrush a=new LinearGradientBrush(new Point(0,0),new Point(112,125),Color.FromArgb(24,184,154),Color.FromArgb(2,99,94)))using(GraphicsPath p=Square(2,2,124,124,31))g.FillPath(a,p);
     using(Pen line=new Pen(Color.FromArgb(159,242,215),7))using(GraphicsPath p=Square(22,46,64,56,9))g.DrawPath(line,p);
     using(GraphicsPath p=Square(41,24,67,62,10))g.FillPath(Brushes.White,p);
     g.TranslateTransform(74,54);g.RotateTransform(36);
     using(Brush brush=new SolidBrush(Color.FromArgb(7,124,110))){
      g.FillPolygon(brush,new Point[]{new Point(-13,-18),new Point(13,-18),new Point(13,-13),new Point(10,-12),new Point(10,0),new Point(16,6),new Point(16,9),new Point(3,9),new Point(0,24),new Point(-3,9),new Point(-16,9),new Point(-16,6),new Point(-10,0),new Point(-10,-12),new Point(-13,-13)});
     }
     b.Save(m,ImageFormat.Png);byte[] bytes=m.ToArray();w.Write((byte)n);w.Write((byte)n);w.Write((short)0);w.Write((short)1);w.Write((short)32);w.Write(bytes.Length);w.Write(pos);
     long at=w.BaseStream.Position;w.BaseStream.Position=pos;w.Write(bytes);pos+=bytes.Length;w.BaseStream.Position=at;
    }
   }
  }
 }
}
