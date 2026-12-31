using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace SwitchLink {
    internal static class FrameWorker {
        static int Main(string[] args) {
            Console.OutputEncoding=new UTF8Encoding(false);
            try {
                byte[] data;
                if(args.Length==1 && args[0]=="--pipe") {
                    using(var input=new BinaryReader(Console.OpenStandardInput())) {
                        args=new JavaScriptSerializer().Deserialize<string[]>(input.ReadString());
                        int count=input.ReadInt32();
                        if(count<1 || count>8*1024*1024) throw new InvalidDataException("Проверь размер кадра.");
                        data=input.ReadBytes(count);
                        if(data.Length!=count) throw new EndOfStreamException("Кадр передан не полностью.");
                    }
                } else {
                    if(args.Length<1) throw new ArgumentException("FramePrep.exe image.jpg [--area auto] [--preview small.jpg] [--ocr-image letters.png]");
                    data=Vision.Load(args[0]);
                    args=args.Skip(1).ToArray();
                }
                Console.WriteLine(Vision.Analyze(data,args));
                return 0;
            } catch(Exception ex) {
                Console.Error.WriteLine(ex.GetBaseException().Message);
                return ex is ArgumentException ? 2 : 1;
            }
        }
    }
}
