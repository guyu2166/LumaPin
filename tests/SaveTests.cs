// Run from project root. All test images are generated inside a temporary
// subdirectory of build/audit-editor. No clipboard, real images, or UI needed.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using LumaPin;

internal static class SaveTests
{
    static void Check(bool passed,string name)
    {
        if(!passed)throw new InvalidOperationException(name);
        Console.WriteLine("PASS "+name);
    }
    static bool Matches(string file,ImageFormat format,Color expected)
    {
        using(Bitmap b=new Bitmap(file))
        {
            Color pixel=b.GetPixel(24,20);
            return b.Width==96 && b.Height==64 && b.RawFormat.Guid==format.Guid &&
                Math.Abs(pixel.R-expected.R)<=2 && Math.Abs(pixel.G-expected.G)<=2 && Math.Abs(pixel.B-expected.B)<=2;
        }
    }
    static void Verify(string dir)
    {
        string sentinel=Path.Combine(dir,".lumapin-unrelated.tmp");
        string target=Path.Combine(dir,"示例.png");
        byte[] marker={1,2,3,4};
        using(FileStream stream=new FileStream(sentinel,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            stream.Write(marker,0,marker.Length);
        try
        {
            using(Bitmap image=new Bitmap(96,64))
            {
                using(Graphics g=Graphics.FromImage(image))g.Clear(Color.Azure);
                Imaging.SaveAtomic(image,target,ImageFormat.Png);
                Check(Matches(target,ImageFormat.Png,Color.Azure),"create PNG and check decoded content");
                using(Graphics g=Graphics.FromImage(image))g.Clear(Color.Teal);
                Imaging.SaveAtomic(image,target,ImageFormat.Png);
                Check(Matches(target,ImageFormat.Png,Color.Teal),"replace PNG and check decoded content");
                byte[] previous=File.ReadAllBytes(target);
                using(Graphics g=Graphics.FromImage(image))g.Clear(Color.Tomato);
                Exception failure=null;
                // Reading with sharing allowed except delete, plus a byte-range
                // lock, used to let WriteAllBytes truncate the file before failing.
                using(FileStream reader=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
                {
                    reader.Lock(0,32);
                    try {Imaging.SaveAtomic(image,target,ImageFormat.Png);}
                    catch(IOException ex){failure=ex;}
                    catch(UnauthorizedAccessException ex){failure=ex;}
                    finally {reader.Unlock(0,32);}
                }
                Check(failure!=null,"locked replacement reports filesystem failure");
                Check(File.ReadAllBytes(target).SequenceEqual(previous),"locked PNG retains every original byte");
                Check(Directory.GetFiles(dir).Length==2 && File.ReadAllBytes(sentinel).SequenceEqual(marker),
                    "no temporary residue and unrelated file left intact");
                foreach(ImageFormat fmt in new[]{ImageFormat.Jpeg,ImageFormat.Bmp})
                {
                    string output=Path.Combine(dir,fmt==ImageFormat.Jpeg?"test.jpg":"test.bmp");
                    try
                    {
                        Imaging.SaveAtomic(image,output,fmt);
                        Check(Matches(output,fmt,Color.Tomato),"create and decode "+fmt);
                    }
                    finally {File.Delete(output);}
                }
                Imaging.SaveAtomic(image,target,ImageFormat.Png);
                Check(Matches(target,ImageFormat.Png,Color.Tomato),"retry succeeds after releasing lock");
            }
        }
        finally {File.Delete(target);File.Delete(sentinel);}
    }
    // Encode four different gray levels to avoid color interpolation ambiguity.
    // Insert EXIF as a real JPEG APP1 segment, independent of the import code.
    static byte[] WithExif(byte[] jpeg,byte[] directory)
    {
        if(directory==null)return jpeg;
        int length=directory.Length+8;
        var header=new byte[]{255,225,(byte)(length>>8),(byte)length,69,120,105,102,0,0};
        return jpeg.Take(2).Concat(header).Concat(directory).Concat(jpeg.Skip(2)).ToArray();
    }
    static byte[] Orientation(int value,bool bigEndian)
    {
        return bigEndian?
            new byte[]{77,77,0,42,0,0,0,8,0,1,1,18,0,3,0,0,0,1,0,(byte)value,0,0,0,0,0,0}:
            new byte[]{73,73,42,0,8,0,0,0,1,0,18,1,3,0,1,0,0,0,(byte)value,0,0,0,0,0,0,0};
    }
    static void InspectJpeg(string dir,byte[] bytes,string order,bool swapped,string label)
    {
        string path=Path.Combine(dir,"orientation.jpg");
        try
        {
            File.WriteAllBytes(path,bytes);
            using(Bitmap b=Imaging.Open(path))
            {
                bool ok=b.Size==(swapped?new Size(64,96):new Size(96,64));
                for(int i=0;i<4;i++)
                {
                    int expected=32+64*(order[i]-'A');
                    Color actual=b.GetPixel((1+2*(i%2))*b.Width/4,(1+2*(i/2))*b.Height/4);
                    ok&=Math.Abs(actual.R-expected)<4;
                }
                Check(ok && !b.PropertyIdList.Contains(0x0112),label+" dimensions and four sample pixels");
            }
        }
        finally {File.Delete(path);}
    }
    static void VerifyJpeg(string dir)
    {
        byte[] jpeg;
        using(Bitmap b=new Bitmap(96,64))
        using(MemoryStream stream=new MemoryStream())
        {
            using(Graphics g=Graphics.FromImage(b))
            for(int i=0;i<4;i++)
            {
                int level=32+64*i;
                using(Brush brush=new SolidBrush(Color.FromArgb(level,level,level)))g.FillRectangle(brush,48*(i%2),32*(i/2),48,32);
            }
            b.Save(stream,ImageFormat.Jpeg);
            jpeg=stream.ToArray();
        }
        string[] order={"ABCD","BADC","DCBA","CDAB","ACBD","CADB","DBCA","BDAC"};
        for(int value=1;value<=8;value++)
            InspectJpeg(dir,WithExif(jpeg,Orientation(value,false)),order[value-1],value>=5,"EXIF "+value);
        InspectJpeg(dir,WithExif(jpeg,Orientation(6,true)),"CADB",true,"big-endian EXIF 6");
        InspectJpeg(dir,jpeg,"ABCD",false,"no EXIF");
        InspectJpeg(dir,WithExif(jpeg,Orientation(9,false)),"ABCD",false,"out-of-range EXIF");
        InspectJpeg(dir,WithExif(jpeg,Orientation(6,false).Take(16).ToArray()),"ABCD",false,"incomplete EXIF");
    }
    static int Main()
    {
        string dir=Path.Combine("build","audit-editor","save-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            try {Verify(dir);VerifyJpeg(dir);Check(Directory.GetFileSystemEntries(dir).Length==0,"no temporary files after successful saves");}
            finally {Directory.Delete(dir,false);}
            return 0;
        }
        catch(Exception ex){Console.WriteLine("FAILED "+ex);return 1;}
    }
}
