using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;

namespace SwitchLink {
    partial class Checks {
        static byte[] Menu(int row,bool blue) {
            using(var bitmap=new Bitmap(1280,720))
            using(var g=Graphics.FromImage(bitmap))
            using(var pen=new Pen(Color.White,2))
            using(var stream=new MemoryStream()) {
                g.Clear(blue ? Color.Navy : Color.Black);
                g.DrawRectangle(pen,8,8,1264,704);
                g.DrawLine(pen,8,72,1272,72);
                g.FillRectangle(blue ? Brushes.Black : Brushes.Navy,32,96+16*row,1200,16);
                for(int i=0;i<10;i++) g.FillRectangle(i==row ? Brushes.Red : Brushes.White,38,98+i*16,116,11);
                bitmap.Save(stream,ImageFormat.Jpeg);
                return stream.ToArray();
            }
        }
        static Fake Device(params byte[][] frames) {
            var f=new Fake();
            f.Reply(Encoding.ASCII.GetBytes("2.5"));
            foreach(var frame in frames) f.Reply(frame);
            return f;
        }
        static Frame Home(Color outline) {
            using(var bitmap=new Bitmap(1280,720))
            using(var g=Graphics.FromImage(bitmap))
            using(var pen=new Pen(outline,5))
            using(var stream=new MemoryStream()) {
                g.Clear(Color.FromArgb(45,45,45));
                g.FillEllipse(Brushes.Red,245,508,70,70);
                g.DrawRectangle(pen,100,187,269,269);
                bitmap.Save(stream,ImageFormat.Jpeg);
                return new Frame(stream.ToArray());
            }
        }
        static Reply Run(Session s,params string[] args) { return s.Handle(args); }
        static void CheckSession() {
            Assert(ActionPlan.Parse("hold","R+A","10000").Wait==10100,"extended hold");
            var light=Home(Color.FromArgb(125,238,242));
            var dim=Home(Color.FromArgb(39,139,199));
            Assert(light.Screen=="HOME" && dim.Screen=="HOME" && light.Focus==dim.Focus,"pulsing HOME border");
            Reject<ArgumentException>(()=>Step.Script("tap A; tap B"));
            Reject<ArgumentException>(()=>Step.Script("expect HOME; tap A -> UNKNOWN"));
            Reject<ArgumentException>(()=>Step.Script("expect HOME; tap B;"));
            Reject<ArgumentException>(()=>Step.Script("wait stable 5"));
            Reject<ArgumentException>(()=>Step.Script("expect HOME; detach"));
            Reject<ArgumentException>(()=>Step.Script(string.Join(";",Enumerable.Repeat("wait stable",25))));
            Reject<ArgumentException>(()=>Frame.Region("1,1,-1,50"));
            var a=Menu(0,true);
            var b=Menu(1,true);
            var m=new Frame(a);
            var n=new Frame(b);
            var black=new Frame(Menu(4,false));
            Assert(m.Screen=="DBI" && m.Selected==1 && m.Focus=="row@96","blue DBI");
            Assert(black.Screen=="DBI" && black.Selected==5 && black.Focus=="row@160","black DBI");
            var source=(byte[])a.Clone();
            byte[] line=m.PrepareText(m.FocusArea);
            Assert(a.SequenceEqual(source),"keep input intact");
            Assert(line.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}),"lossless OCR output");
            using(var ms=new MemoryStream(line))
            using(var prepared=new Bitmap(ms)) {
                Assert(prepared.Height==52 && prepared.Width==m.FocusArea.Width+20,"DBI margins and font scaling");
                Assert(prepared.GetPixel(0,0).R==255 && prepared.GetPixel(80,21).R<40,"red glyph on white");
            }
            Assert(m.PrepareText(Rectangle.Empty).Length>0,"full text render");
            Reject<ArgumentException>(()=>m.PrepareText(new Rectangle(0,715,1280,16)));
            Reject<ArgumentException>(()=>Vision.Analyze(a,new[]{"--width","63"}));
            Reject<ArgumentException>(()=>Vision.Analyze(a,new[]{"--quality","99"}));
            Reject<ArgumentException>(()=>Vision.Analyze(a,new[]{"--area","0,0,5000,8"}));
            Reject<ArgumentException>(()=>Vision.Analyze(a,new[]{"--preview","wrong.png"}));
            Reject<ArgumentException>(()=>Vision.Analyze(a,new[]{"--ocr-image","wrong.jpg"}));
            Reject<ArgumentException>(()=>Vision.Analyze(a,new[]{"--lang","en","--lang","ru"}));
            Reject<ArgumentException>(()=>Vision.RunWorker(new[]{"--bad","x"},()=>{throw new Exception("unexpected capture");}));
            Assert(m.Delta(n)>0.007 && m.Delta(m)==0,"visible change");
            Assert(m.Delta(n)==PixelOps.Change(m.Pixels,n.Pixels,true),"OpenCV vs CPU delta");
            var lo=new PixelOps.Color3(0,0,80); var hi=new PixelOps.Color3(255,255,255);
            Assert(PixelOps.Mask(m.Pixels,lo,hi).SequenceEqual(PixelOps.Mask(m.Pixels,lo,hi,true)),"OpenCV vs CPU mask");
            var crop=new Frame(m.Export(Frame.Region("10,50,400,200"),160));
            Assert(crop.Width==160 && crop.Height==80,"scaled region");
            Reject<ArgumentException>(()=>m.Export(Frame.Region("1200,0,120,100"),0));

            var link=Device(a,b,b,a,a);
            int opens=0;
            using(var s=new Session(()=>{opens++;return link;})) {
                Assert(Run(s,"macro","expect DBI; tap DDOWN; tap INVALID").Code==2 && opens==0,"validate before input");
                var reply=Run(s,"macro","expect DBI; tap DDOWN; tap DUP");
                Assert(reply.Code==0 && reply.Message.Contains("\"steps\":3") && reply.Message.Contains("\"selected\":1"),"verified macro");
                Assert(link.Inputs==2 && opens==1 && link.Replies.Count==0,"one USB open");
                int calls=link.Sent.Count;
                Assert(Run(s,"cached").Message.Contains("ageMs") && Run(s,"recent","1").Image.SequenceEqual(b)
                    && link.Sent.Count==calls,"cached, historical frame and no USB");
                Assert(Run(s,"tap","A").Code==0 && Run(s,"cached").Code==1,"invalidate after send");
            }
            Assert(link.Closed,"release USB");

            link=Device(b);
            using(var s=new Session(()=>link)) {
                Assert(Run(s,"macro","expect HOME; tap A").Code==1 && link.Inputs==0,"abort on wrong screen");
                s.Connected=()=>false;
                Assert(Run(s,"tap","A").Code==1 && link.Inputs==0,"abort after client loss");
            }
            link=Device(a);
            link.FailInput=true;
            opens=0;
            using(var s=new Session(()=>{opens++;return link;})) {
                Assert(Run(s,"check","tap","B").Code==1 && link.Inputs==1 && opens==1 && link.Closed,"never replay write");
            }
            link=Device(a,b);
            opens=0;
            using(var s=new Session(()=>{opens++;return link;})) {
                var reply=Run(s,"macro","expect DBI; tap DDOWN; tap A");
                Assert(reply.Code==1 && link.Inputs==1 && opens==1 && link.Closed,"abort after missing verification frame");
                Assert(Run(s,"cached").Code==1,"discard cache on transport loss");
            }
            var lost=Device();
            var fresh=Device(a);
            opens=0;
            using(var s=new Session(()=>++opens==1 ? lost : fresh)) {
                Assert(Run(s,"state").Code==0 && lost.Closed && opens==2 && fresh.Inputs==0,"read-only reconnect");
            }
            link=Device(a,b,b,a,a);
            using(var s=new Session(()=>link)) {
                Assert(Run(s,"wait","changed","2500").Code==0,"wait for changed and stable");
                Assert(Run(s,"wait","DBI","2500").Code==0,"wait for screen");
            }
            link=Device(Enumerable.Repeat(a,12).ToArray());
            using(var s=new Session(()=>link)) {
                var result=Run(s,"wait","changed","350");
                Assert(result.Code==1 && result.Message.Contains("Таймаут") && link.Inputs==0,"timeout on unchanged screen");
            }
            var pictures=Enumerable.Range(0,7).Select(i=>Menu(i,true)).ToArray();
            link=Device(pictures);
            using(var s=new Session(()=>link)) {
                foreach(var frame in pictures) Assert(Run(s,"shot").Image.SequenceEqual(frame),"frame roundtrip");
                Assert(Run(s,"recent","5").Image.SequenceEqual(pictures[1]) && Run(s,"recent","6").Code==2,"six frames max");
            }
            Console.WriteLine("Vision: "+(PixelOps.Native ? "OpenCV" : "CPU"));
        }
    }
}
