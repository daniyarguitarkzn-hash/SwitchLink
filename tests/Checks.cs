using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Windows.Forms;
using System.Linq;

namespace SwitchLink {
    sealed class Fake : IWire {
        public List<byte[]> Sent = new List<byte[]>();
        public Queue<byte[]> Replies = new Queue<byte[]>();
        public bool FailInput;
        public bool Closed;
        public int Inputs { get { return Sent.Count(packet=>Encoding.ASCII.GetString(packet).StartsWith("click")); } }
        public void Write(byte[] data) {
            Sent.Add(data);
            if(FailInput && Encoding.ASCII.GetString(data).StartsWith("click")) throw new IOException("USB write failed");
        }
        public byte[] Read(int size) {
            if(Replies.Count==0) throw new IOException("USB read failed");
            var b=Replies.Dequeue();
            if (size!=b.Length) throw new Exception("Unexpected read");
            return b;
        }
        public void Reply(byte[] data) {
            Replies.Enqueue(BitConverter.GetBytes(data.Length)); Replies.Enqueue(data);
        }
        public void Dispose() { Closed=true; }
    }

    partial class Checks {
        static int passed;
        static void Assert(bool b,string scenario) {
            if(!b) throw new Exception("Failed: "+scenario);
            passed++;
        }
        static void Reject<T>(Action op) where T:Exception {
            try { op(); } catch(T) { passed++; return; }
            throw new Exception("Expected error "+typeof(T).Name);
        }
        [STAThread] static int Main(string[] args) {
            try { RunChecks(args); return 0; }
            catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        static void RunChecks(string[] args) {
            const string id=@"USB\VID_057E&PID_3000\1";
            Assert(Devices.Diagnose(new[]{id})==null,"single");
            Assert(Devices.Diagnose(new[]{id,id})!=null,"multiple");
            Assert(Devices.Diagnose(new[]{id.Replace("3000","2000")}).Contains("057E:2000"),"HID");
            Assert(Devices.Diagnose(new[]{id.Replace("3000","201D")}).Contains("MTP"),"file transfer");
            Assert(Devices.Diagnose(new string[0])!=null,"absent");
            var f=new Fake(); var c=new Controller(f);
            f.Reply(Encoding.ASCII.GetBytes("2.5\0"));
            Assert(c.Identify()=="2.5","version");
            Assert(f.Sent[0].SequenceEqual(new byte[]{12,0,0,0}),"LE32");
            Assert(Encoding.ASCII.GetString(f.Sent[1])=="getVersion\r\n","payload");
            c.Run(ActionPlan.Parse("tap","a"));
            Assert(f.Sent.Count==4 && f.Sent[2][0]==9 && Encoding.ASCII.GetString(f.Sent[3])=="click A\r\n","tap");
            foreach(string k in ActionPlan.Keys.Split(' ')) Assert(ActionPlan.Parse("tap",k).Command=="click "+k,k);
            Assert(ActionPlan.Parse("hold","l+r","200").Command=="clickSeq +L,+R,W200,-R,-L","release");
            Assert(ActionPlan.Parse("stick","left","-32768","0","50").Command=="clickSeq %-32768,0,W50,%0,0","center left");
            Assert(ActionPlan.Parse("stick","right","0","32767","2000").Command=="clickSeq &0,32767,W2000,&0,0","center right");
            Assert(ActionPlan.Parse("detach").Command=="detachController","detach");
            foreach(string row in new[]{"tap Z","tap A\nB","hold B+B 70","hold + 100","hold X 10001","stick left 32768 0 70","stick bad 0 1 50","press A","raw abc","tap A B","hold A 0"})
                Reject<ArgumentException>(()=>ActionPlan.Parse(row.Split(' ')));
            f.Reply(Encoding.ASCII.GetBytes("unknown")); Reject<IOException>(()=>c.Identify());
            f.Replies.Enqueue(BitConverter.GetBytes(int.MaxValue)); Reject<IOException>(()=>c.Shot());
            f.Replies.Enqueue(new byte[4]); Reject<IOException>(()=>c.Shot());
            f.Reply(new byte[]{1,2,3,4}); Reject<IOException>(()=>c.Shot());
            using (var b=new Bitmap(128,72))
            using (var m=new MemoryStream()) {
                b.Save(m,ImageFormat.Jpeg);
                f.Reply(m.ToArray()); Assert(c.Shot().SequenceEqual(m.ToArray()),"jpeg");
                string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".jpg");
                try {
                    Controller.Save(m.ToArray(),path);
                    Reject<IOException>(()=>Controller.Save(new byte[1],path));
                    Assert(File.ReadAllBytes(path).SequenceEqual(m.ToArray()),"preserve file");
                } finally { if(File.Exists(path)) File.Delete(path); }
            }
            Assert(Window.CardReport("src").Contains("не найдена"),"card without atmosphere");
            if(Directory.Exists("SD-ready")) {
                string report=Window.CardReport("SD-ready");
                Assert(report.Contains("совпадает с релизом") && !report.Contains("не совпадает"),"release hash");
                Assert(report.Contains("режим USB"),"config");
                Assert(report.Contains("Найден флаг"),"boot flag");
            }
            CheckSession();
            Console.WriteLine("Passed: "+passed);
            Console.WriteLine("USB IDs present: "+Devices.Present().Count(s=>s.Length>0));
            if(File.Exists(Path.Combine(Environment.SystemDirectory,"libusbK.dll")))
                Console.WriteLine("libusbK probe (no transfer): "+Usb.Listed());
            Application.EnableVisualStyles();
            using(var w=new Window())
            using(var b=new Bitmap(w.Width,w.Height)) {
                w.ShowInTaskbar=false;
                w.StartPosition=FormStartPosition.Manual;
                w.Location=new Point(-16000,-16000);
                w.Show();
                Application.DoEvents();
                w.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));
                if(args.Length==1) b.Save(args[0],ImageFormat.Png);
                Console.WriteLine("Window rendered "+b.Width+"x"+b.Height);
            }
        }
    }
}
