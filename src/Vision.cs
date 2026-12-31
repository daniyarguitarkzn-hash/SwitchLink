using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace SwitchLink {
    internal static class Vision {
        const int Limit=8*1024*1024;
        static readonly JavaScriptSerializer json=new JavaScriptSerializer();
        internal static string ReadText(byte[] image) {
            string response=RunWorker(new[]{"--area","full"},()=>image);
            return (string)json.Deserialize<Dictionary<string,object>>(response)["text"];
        }
        internal static byte[] Load(string path) {
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var reader=new BinaryReader(file)) {
                if(file.Length==0 || file.Length>Limit) throw new ArgumentException("Ожидается изображение до 8 МБ.");
                return reader.ReadBytes((int)file.Length);
            }
        }
        // No temporary JPEG, filesystem paths in the USB service, or shell command interpolation.
        internal static string RunWorker(string[] options,Func<byte[]> source) {
            Parse(options);
            string exe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"FramePrep.exe");
            if(!File.Exists(exe)) throw new FileNotFoundException("Рядом с switchctl.exe нужен FramePrep.exe.");
            byte[] data=source();
            var info=new ProcessStartInfo(exe,"--pipe") {
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            using(var child=Process.Start(info)) {
                var response=child.StandardOutput.ReadToEndAsync();
                var error=child.StandardError.ReadToEndAsync();
                using(var writer=new BinaryWriter(child.StandardInput.BaseStream)) {
                    writer.Write(json.Serialize(options));
                    writer.Write(data.Length);
                    writer.Write(data);
                }
                if(!child.WaitForExit(30000)) {
                    child.Kill();
                    throw new TimeoutException("Таймаут обработки кадра.");
                }
                if(child.ExitCode==2) throw new ArgumentException(error.Result.Trim());
                if(child.ExitCode!=0) throw new IOException(error.Result.Trim());
                return response.Result.Trim();
            }
        }
        sealed class Config {
            public string Area="auto",Language="auto",Filter="",Preview,Mask;
            public int Width=640,Quality=72;
        }
        static string Output(string path,params string[] extensions) {
            if(!extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
                throw new ArgumentException("Нужно расширение "+extensions.First());
            string full=Path.GetFullPath(path);
            if(File.Exists(full)) throw new IOException("Файл уже существует. Выбери другое имя.");
            if(!Directory.Exists(Path.GetDirectoryName(full))) throw new DirectoryNotFoundException("Нет папки назначения.");
            return full;
        }
        static Config Parse(string[] args) {
            var c=new Config();
            var seen=new HashSet<string>();
            for(int i=0;i<args.Length;i+=2) {
                if(i+1==args.Length || !seen.Add(args[i])) throw new ArgumentException("Проверь параметры vision.");
                string s=args[i+1];
                switch(args[i]) {
                    case "--area":
                        if(s!="auto" && s!="focus") Frame.Region(s);
                        c.Area=s; break;
                    case "--lang":
                        if(s!="ru" && s!="en" && s!="auto") throw new ArgumentException("Язык auto, ru или en.");
                        c.Language=s; break;
                    case "--filter": c.Filter=s; break;
                    case "--preview": c.Preview=Output(s,".jpg",".jpeg"); break;
                    case "--ocr-image": c.Mask=Output(s,".png"); break;
                    case "--width":
                        if(!int.TryParse(s,out c.Width) || c.Width<64 || c.Width>4096)
                            throw new ArgumentException("Ширина 64–4096.");
                        break;
                    case "--quality":
                        if(!int.TryParse(s,out c.Quality) || c.Quality<20 || c.Quality>95)
                            throw new ArgumentException("Качество 20–95.");
                        break;
                    default: throw new ArgumentException("Неизвестный параметр vision.");
                }
            }
            return c;
        }
        static void Save(string path,byte[] data) {
            using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write)) stream.Write(data,0,data.Length);
        }
        internal static string Analyze(byte[] data,string[] args) {
            var c=Parse(args);
            var f=new Frame(data);
            Rectangle area=c.Area=="auto" ? f.AutoArea : c.Area=="focus" ? f.FocusArea : Frame.Region(c.Area);
            byte[] mask=f.PrepareText(area);
            string text=f.Text(area,c.Filter,c.Language,mask);
            var result=new Dictionary<string,object> {{"screen",f.Screen}};
            if(f.Focus!=null) result["focus"]=f.Focus;
            if(f.Selected>0) result["selected"]=f.Selected;
            result["text"]=text;
            if(c.Preview!=null) {
                byte[] preview=f.Export(c.Area=="auto" ? Rectangle.Empty : area,c.Width,c.Quality);
                Save(c.Preview,preview);
                result["previewBytes"]=preview.Length;
            }
            if(c.Mask!=null) {
                Save(c.Mask,mask);
                result["pngBytes"]=mask.Length;
            }
            return json.Serialize(result);
        }
    }
}
