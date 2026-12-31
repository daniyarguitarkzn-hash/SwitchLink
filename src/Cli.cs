using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Drawing;

namespace SwitchLink {
    internal static class Cli {
        static readonly string Help=@"Switch Link 2.1  /  USB
  switchctl start | status | stop
  switchctl state | cached
  switchctl vision [--input file.jpg] [--area auto|focus|full|x,y,w,h]
    [--preview small.jpg] [--width 640] [--quality 72] [--ocr-image letters.png]
    [--lang auto|ru|en] [--filter текст]
  switchctl ocr [full|focus|x,y,w,h] [фильтр]
  switchctl wait stable|changed|ЭКРАН [250–30000 мс]
  switchctl check tap DRIGHT
  switchctl macro ""expect DBI; tap DDOWN; tap DUP""
  switchctl macro ""expect HOME; tap A -> ALBUM""
  switchctl shot [frame.jpg]
  switchctl thumb [frame.jpg] [full|x,y,w,h] [ширина]
  switchctl recent 0-5 [frame.jpg]
  switchctl inspect frame.jpg [ocr [full|x,y,w,h] [фильтр]]
  switchctl tap A | hold L+R 400 | stick left 32000 0 300 | detach

Экраны HOME DBI PIPENSX HBMENU ALBUM SETTINGS KEYBOARD
Кнопки "+ActionPlan.Keys+@"
hold 50–10000 мс, stick 50–2000 мс, координаты от -32768 до 32767.
Без check одиночные нажатия только отправляются. Новые JPEG только по запросу.";

        internal static Reply Execute(string[] args) {
            if(args.Length==0) return new Reply(Help);
            string op=args[0]=args[0].ToLowerInvariant();
            if(args.Length==1 && (op=="help" || op=="--help")) return new Reply(Help);
            if(args.Length==1 && op=="start") return Bridge.Start();
            if(op=="vision") {
                bool offline=args.Length>=2 && args[1]=="--input";
                if(offline && args.Length<3) throw new ArgumentException("Укажи путь после --input.");
                return new Reply(Vision.RunWorker(args.Skip(offline ? 3 : 1).ToArray(),()=>{
                    if(offline) return Vision.Load(args[2]);
                    var shot=Bridge.Call("shot");
                    if(shot.Code!=0) throw new IOException(shot.Message);
                    return shot.Image;
                }));
            }
            if(op=="inspect" && args.Length>=2) {
                if(new FileInfo(args[1]).Length>8*1024*1024) throw new ArgumentException("Файл больше 8 МБ.");
                return Session.Inspect(new Frame(File.ReadAllBytes(args[1])),
                    args.Length==2 ? new[]{"state"} : args.Skip(2).ToArray());
            }
            if(op=="shot" || op=="thumb" || op=="recent") {
                int pos=op=="recent"?2:1;
                if(args.Length<pos || args.Length>(op=="thumb" ? 4 : pos+1))
                    throw new ArgumentException("См. switchctl help.");
                string file=args.Length>pos ? args[pos] : "Switch-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".jpg";
                var area=op=="thumb" && args.Length>=3 ? Frame.Region(args[2]) : Rectangle.Empty;
                int width=640;
                if(args.Length==4 && (!int.TryParse(args[3],out width) || width<64 || width>4096))
                    throw new ArgumentException("Ширина 64–4096.");
                var result=op=="recent" ? Bridge.Call(op,args[1]) : Bridge.Call("shot");
                if(result.Code!=0) return result;
                byte[] jpg=op=="thumb" ? new Frame(result.Image).Export(area,width) : result.Image;
                return new Reply(Controller.Save(jpg,file));
            }
            return Bridge.Call(args);
        }
        static int Main(string[] args) {
            try {
                Console.OutputEncoding=new UTF8Encoding(false);
                if(args.Length==1 && args[0]=="serve") return Bridge.Serve(()=>new Usb());
                var reply=Execute(args);
                (reply.Code==0 ? Console.Out : Console.Error).WriteLine(reply.Message);
                return reply.Code;
            } catch(Exception ex) {
                Console.Error.WriteLine(ex.GetBaseException().Message);
                return ex is ArgumentException ? 2 : 1;
            }
        }
    }
}
