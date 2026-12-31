using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace SwitchLink {
    // Shared by FramePrep.exe and local Windows OCR. No hardware or file access.
    internal static class FramePrep {
        internal static Rectangle Crop(int width,int height,Rectangle area) {
            if(area.IsEmpty) return new Rectangle(0,0,width,height);
            if(area.X<0 || area.Y<0 || area.Width<=0 || area.Height<=0 ||
                area.X>width-area.Width || area.Y>height-area.Height)
                throw new ArgumentException("Область вне кадра.");
            return area;
        }

        // DBI draws white, grey and red glyphs on navy/black. Ignore the blue background.
        // On other screens preserve green/blue text as well. Choose polarity from the crop.
        internal static byte[] ForText(byte[] encoded,Rectangle area,bool dbi) {
            using(var input=new MemoryStream(encoded))
            using(var source=new Bitmap(input)) {
                area=Crop(source.Width,source.Height,area);
                int w=area.Width,h=area.Height;
                double sy=dbi ? 2.0 : h<=90 ? 2.0 : 1.0;
                double sx=dbi ? 1.0 : sy;
                double fit=Math.Min(1,Math.Min(4000/(w*sx),4000/(h*sy)));
                int tw=Math.Max(1,(int)Math.Round(w*sx*fit)),th=Math.Max(1,(int)Math.Round(h*sy*fit));
                const int pad=10;
                using(var bmp=new Bitmap(tw,th,PixelFormat.Format24bppRgb)) {
                    using(var g=Graphics.FromImage(bmp)) {
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode=PixelOffsetMode.Half;
                        g.DrawImage(source,new Rectangle(0,0,tw,th),area,GraphicsUnit.Pixel);
                    }
                    var hist=new int[256];
                    var rect=new Rectangle(0,0,tw,th);
                    var locked=bmp.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
                    byte[] pixels=new byte[tw*th];
                    try {
                        var scan=new byte[tw*3];
                        for(int y=0;y<th;y++) {
                            Marshal.Copy(IntPtr.Add(locked.Scan0,y*locked.Stride),scan,0,scan.Length);
                            for(int x=0,offset=0;x<tw;x++,offset+=3) {
                                int b=scan[offset],g=scan[offset+1],r=scan[offset+2];
                                int value=dbi ? Math.Max(r,g) : (54*r+183*g+19*b+128)>>8;
                                pixels[y*tw+x]=(byte)value;
                                hist[value]++;
                            }
                        }
                    } finally { bmp.UnlockBits(locked); }
                    int total=pixels.Length;
                    int low=Quantile(hist,total/100);
                    int high=Quantile(hist,total-1-total/200);
                    int middle=Quantile(hist,total/2);
                    bool invert=middle<128;
                    if(high-low<48) { low=0; high=255; }
                    var map=new byte[256];
                    for(int i=0;i<256;i++) {
                        int v=Math.Max(0,Math.Min(255,(i-low)*255/(high-low)));
                        // Quantization compresses flat menus without JPEG ringing on thin strokes.
                        v=dbi ? (v<88 ? 0 : v>155 ? 255 : (v-88)*255/67) : ((v+4)/8)*8;
                        v=Math.Min(255,v);
                        map[i]=(byte)(invert ? 255-v : v);
                    }
                    using(var result=new Bitmap(tw+pad*2,th+pad*2,PixelFormat.Format8bppIndexed))
                    using(var output=new MemoryStream()) {
                        var palette=result.Palette;
                        for(int i=0;i<256;i++) palette.Entries[i]=Color.FromArgb(i,i,i);
                        result.Palette=palette;
                        var bits=result.LockBits(new Rectangle(0,0,result.Width,result.Height),
                            ImageLockMode.WriteOnly,PixelFormat.Format8bppIndexed);
                        try {
                            var row=new byte[result.Width];
                            for(int x=0;x<row.Length;x++) row[x]=255;
                            for(int y=0;y<result.Height;y++) {
                                if(y>=pad && y<th+pad) {
                                    int k=(y-pad)*tw;
                                    for(int x=0;x<tw;x++) row[x+pad]=map[pixels[k+x]];
                                } else if(y==th+pad) for(int x=0;x<tw;x++) row[x+pad]=255;
                                Marshal.Copy(row,0,IntPtr.Add(bits.Scan0,y*bits.Stride),row.Length);
                            }
                        } finally { result.UnlockBits(bits); }
                        result.Save(output,ImageFormat.Png);
                        return output.ToArray();
                    }
                }
            }
        }
        static int Quantile(int[] hist,int index) {
            for(int i=0;i<hist.Length;i++) {
                index-=hist[i];
                if(index<0) return i;
            }
            return 255;
        }
    }
}
