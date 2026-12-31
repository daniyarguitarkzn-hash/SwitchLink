using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text.RegularExpressions;
using Color3=SwitchLink.PixelOps.Color3;

namespace SwitchLink {
    internal sealed class Frame {
        public readonly byte[] Jpeg, Pixels;
        public readonly int Width,Height;
        const int W=640,H=360;
        public long Time=System.Diagnostics.Stopwatch.GetTimestamp();
        internal void RefreshTime() { Time=System.Diagnostics.Stopwatch.GetTimestamp(); }
        public readonly string Focus;
        public readonly int Selected;
        readonly Rectangle focusArea;
        readonly bool englishTitle;
        readonly bool dbi,home;
        string screen;
        string[] lines;

        internal Frame(byte[] data) {
            Jpeg=data;
            using(var stream=new MemoryStream(data))
            using(var src=new Bitmap(stream)) {
                Width=src.Width; Height=src.Height;
                if(Width>4096 || Height>4096) throw new ArgumentException("Слишком большой кадр.");
                using(var small=Resize(src,new Rectangle(0,0,Width,Height),W,H)) {
                    var bits=small.LockBits(new Rectangle(0,0,W,H),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
                    try {
                        Pixels=new byte[W*H*3];
                        Marshal.Copy(bits.Scan0,Pixels,0,Pixels.Length);
                    } finally { small.UnlockBits(bits); }
                }
            }
            if(Math.Abs(Width*9-Height*16)>16) return;
            var blue=PixelOps.Mask(Pixels,new Color3(90,0,0),new Color3(172,36,36));
            var white=PixelOps.Mask(Pixels,new Color3(80,80,80),new Color3(255,255,255));
            bool bluePage=Count(blue,10,12,620,19)>10500;
            dbi=Count(white,2,8,4,340)>310 && Count(white,634,8,4,340)>310 &&
                Count(white,6,34,628,4)>585 && Count(white,285,2,180,4)>155;
            if(dbi) {
                var bar=bluePage ? PixelOps.Mask(Pixels,new Color3(0,0,0),new Color3(32,32,32)) : blue;
                var ink=PixelOps.Mask(Pixels,new Color3(0,0,80),new Color3(255,255,255));
                int visible=0;
                for(int y=40;y<345;y+=8) {
                    if(Count(ink,15,y,440,8)>20) visible++;
                    if(Count(bar,20,y,450,7)>1900) {
                        Focus="row@"+(y*Height/H);
                        Selected=visible;
                        focusArea=new Rectangle(0,y*Height/H,Width,8*Height/H);
                        englishTitle=!bluePage;
                        break;
                    }
                }
                return;
            }
            // The HOME outline pulses between deep blue and bright turquoise.
            var cyan=PixelOps.Mask(Pixels,new Color3(130,105,0),new Color3(255,255,190));
            for(int i=0,k=0;i<cyan.Length;i++,k+=3) {
                if(cyan[i]!=0 && (Pixels[k]-Pixels[k+2]<38 || Pixels[k+1]-Pixels[k+2]<25)) cyan[i]=0;
            }
            // Look for both horizontal edges of the tile or a ring on the HOME toolbar.
            int tile=-1;
            for(int x=0;x<=W-132;x++) {
                if(cyan[94*W+x]==0 && cyan[93*W+x]==0) continue;
                if(Count(cyan,x,92,132,4)>222 && Count(cyan,x,226,132,4)>215) {
                    tile=x; break;
                }
            }
            int icon=-1;
            for(int i=0;i<9;i++) {
                int x=140+45*i;
                if(Count(cyan,x-23,249,46,6)>36 && Count(cyan,x-23,289,46,6)>36 &&
                   Count(cyan,x-23,265,5,13)>12 && Count(cyan,x+18,265,5,13)>12) { icon=i; break; }
            }
            // Require the HOME row of red/orange system icons as independent evidence.
            int red=0;
            for(int y=257;y<=286;y++) for(int x=122;x<=158;x++) {
                int j=3*(y*W+x);
                if(Pixels[j+2]>165 && Pixels[j+1]<100 && Pixels[j]<100) red++;
            }
            home=red>210 && (tile>=0 || icon>=0);
            if(home) {
                Focus=tile>=0 ? "tile@"+(tile*Width/W) : "icon#"+(icon+1);
                englishTitle=tile>=0;
                focusArea=new Rectangle(0,(tile>=0 ? 65 : 295)*Height/H,Width,26*Height/H);
            }
            else Focus=FindBorder(cyan);
        }
        static int Count(byte[] mask,int x,int y,int w,int h) {
            int n=0;
            for(int row=y;row<y+h;row++)
                for(int p=row*W+x;p<row*W+x+w;p++) if(mask[p]!=0) n++;
            return n;
        }
        string FindBorder(byte[] cyan) {
            // Paired lines, not merely cyan text or a progress bar.
            for(int y=2;y<H-15;y++) {
                int start=0;
                for(int x=0;x<W;x++) {
                    if(cyan[y*W+x]!=0) continue;
                    int width=x-start;
                    if(width>65) {
                        for(int end=y+13;end<Math.Min(H,y+105);end++)
                            if(Count(cyan,start,end,width,1)>width*.91 &&
                               Count(cyan,Math.Max(0,start-7),y,10,end-y)>end-y &&
                               Count(cyan,Math.Min(W-10,x-3),y,10,end-y)>end-y)
                                return "box@"+(start*Width/W)+","+(y*Height/H);
                    }
                    start=x+1;
                }
            }
            return null;
        }
        public string Screen {
            get {
                if(screen!=null) return screen;
                if(home) return screen="HOME";
                if(dbi) return screen="DBI";
                string s=string.Join(" ",Lines).ToLowerInvariant();
                if(s.Contains("hbmenu") || (s.Contains("sdmc") && s.Contains("items") && s.Contains("4ifir"))) return screen="HBMENU";
                if(s.Contains("системные настройки") || s.Contains("system settings")) return screen="SETTINGS";
                if(s.Contains("альбом") && s.Contains("скриншот")) return screen="ALBUM";
                if(s.Contains("пробел") && (s.Contains("заглав") || s.Contains("ввести"))) return screen="KEYBOARD";
                if(s.Contains("pipensx") || s.Contains("выбор файлов раздачи") ||
                   (s.Contains("есть пиры") && s.Contains("пиры:")) ||
                   (s.Contains("выбор файлов") && s.Contains("после выбора")) ||
                   (s.Contains("загрузки") && (s.Contains("очередь") || s.Contains("отдано")))) return screen="PIPENSX";
                return screen="UNKNOWN";
            }
        }
        string[] Lines { get { return lines ?? (lines=LocalOcr.Lines(Jpeg)); } }
        public Rectangle FocusArea {
            get {
                if(focusArea.IsEmpty) throw new InvalidOperationException("Не найдена строка выделения.");
                return focusArea;
            }
        }
        public string Text(Rectangle area,string filter) {
            string[] results=area.IsEmpty ? Lines : LocalOcr.Lines(
                dbi && area.Height<=32 ? EnlargeRow(area) : Export(area,0,95),englishTitle && area==focusArea);
            string text=string.Join(" | ",results.Where(s=>s.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0));
            text=Regex.Replace(text,@"\s+"," ").Trim();
            return text.Length<=240 ? text : text.Substring(0,239)+"…";
        }
        // DBI's 16-pixel font needs margins and more height for the Windows recognizer.
        byte[] EnlargeRow(Rectangle area) {
            if(area.Right>Width || area.Bottom>Height) throw new ArgumentException("Область вне кадра.");
            using(var source=new MemoryStream(Jpeg))
            using(var src=new Bitmap(source))
            using(var line=new Bitmap(area.Width,area.Height*2+20))
            using(var g=Graphics.FromImage(line))
            using(var output=new MemoryStream()) {
                g.Clear(Color.Black);
                g.DrawImage(src,new Rectangle(0,10,area.Width,area.Height*2),area,GraphicsUnit.Pixel);
                line.Save(output,ImageFormat.Png);
                return output.ToArray();
            }
        }
        internal static Rectangle Region(string raw) {
            if(raw=="full") return Rectangle.Empty;
            string[] parts=raw.Split(',');
            int x,y,w,h;
            if(parts.Length!=4 || !int.TryParse(parts[0],out x) || !int.TryParse(parts[1],out y) ||
               !int.TryParse(parts[2],out w) || !int.TryParse(parts[3],out h) ||
               x<0 || y<0 || w<1 || h<1 || x>4096 || y>4096 || w>4096 || h>4096)
                throw new ArgumentException("Область — x,y,ширина,высота или full.");
            return new Rectangle(x,y,w,h);
        }
        static Bitmap Resize(Bitmap source,Rectangle area,int w,int h) {
            var result=new Bitmap(w,h,PixelFormat.Format24bppRgb);
            using(var g=Graphics.FromImage(result)) {
                g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                g.DrawImage(source,new Rectangle(0,0,w,h),area,GraphicsUnit.Pixel);
            }
            return result;
        }
        internal byte[] Export(Rectangle area,int limit,long quality=74) {
            if(area.IsEmpty) area=new Rectangle(0,0,Width,Height);
            if(area.Right>Width || area.Bottom>Height) throw new ArgumentException("Область вне кадра.");
            int w=limit==0 ? area.Width : Math.Min(area.Width,limit);
            int h=Math.Max(1,(int)Math.Round(w*(double)area.Height/area.Width));
            using(var source=new MemoryStream(Jpeg))
            using(var src=new Bitmap(source))
            using(var scaled=Resize(src,area,w,h))
            using(var output=new MemoryStream())
            using(var options=new EncoderParameters(1)) {
                options.Param[0]=new EncoderParameter(Encoder.Quality,quality);
                scaled.Save(output,ImageCodecInfo.GetImageEncoders().First(c=>c.FormatID==ImageFormat.Jpeg.Guid),options);
                return output.ToArray();
            }
        }
        public double Delta(Frame other) { return PixelOps.Change(Pixels,other.Pixels); }
    }
}
