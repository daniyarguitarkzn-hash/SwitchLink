using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace SwitchLink {
    internal sealed class Reply {
        public int Code;
        public string Message,Version;
        public byte[] Image;
        public Reply(string message,int code=0) { Message=message; Code=code; }
        public static string Json(object data) {
            return new JavaScriptSerializer().Serialize(data);
        }
        public static Reply Error(Exception ex) {
            return new Reply(ex.Message,ex is ArgumentException ? 2 : 1);
        }
    }

    internal sealed class Step {
        public string Op,Target;
        public int Timeout=4000;
        public ActionPlan Action;
        static readonly string[] Screens={"HOME","DBI","PIPENSX","HBMENU","SETTINGS","ALBUM","KEYBOARD"};
        static string ScreenName(string s) {
            string target=s.ToUpperInvariant();
            if(!Screens.Contains(target)) throw new ArgumentException("Ожидается "+string.Join("/",Screens));
            return target;
        }
        internal static Step Parse(string[] args) {
            if(args.Length==0) throw new ArgumentException("Пустой шаг.");
            var step=new Step {Op=args[0].ToLowerInvariant()};
            if(step.Op=="expect" && args.Length==2) {
                step.Target=ScreenName(args[1]);
            } else if(step.Op=="wait" && (args.Length==2 || args.Length==3)) {
                string kind=args[1].ToLowerInvariant();
                step.Target=kind=="stable" || kind=="changed" ? kind : ScreenName(kind);
                if(args.Length==3 && (!int.TryParse(args[2],out step.Timeout) || step.Timeout<250 || step.Timeout>30000))
                    throw new ArgumentException("Таймаут 250–30000 мс.");
            } else {
                if(args.Length>=3 && args[args.Length-2]=="->") {
                    step.Target=ScreenName(args.Last());
                    args=args.Take(args.Length-2).ToArray();
                }
                step.Action=ActionPlan.Parse(args);
                if(step.Op=="detach") throw new ArgumentException("Отключение — отдельная команда.");
            }
            return step;
        }
        internal static Step[] Script(string text) {
            string[] parts=text.Split(';');
            if(parts.Length>24 || text.Length>2048) throw new ArgumentException("Максимум 24 шага и 2048 знаков.");
            var steps=parts.Select(p=>Parse(p.Split((char[])null,StringSplitOptions.RemoveEmptyEntries))).ToArray();
            if(steps.Count(s=>s.Action!=null)>1 && steps[0].Op!="expect")
                throw new ArgumentException("Перед серией нажатий укажи expect и начальный экран.");
            if(steps.Sum(s=>s.Timeout+(s.Action==null ? 0 : s.Action.Wait))>120000)
                throw new ArgumentException("Сократи сценарий до 120 с.");
            return steps;
        }
    }

    internal sealed class Session : IDisposable {
        readonly Func<IWire> open;
        IWire wire;
        Controller control;
        string version;
        const int Capacity=6;
        readonly List<Frame> history=new List<Frame>(Capacity);
        bool hasCurrent;
        bool sent;
        public Func<bool> Connected=()=>true;
        public Session(Func<IWire> factory) { open=factory; }
        public void Dispose() {
            if(wire!=null) wire.Dispose();
            wire=null; control=null; version=null; history.Clear(); hasCurrent=false;
        }

        // Only a read may be retried. Once an input begins, a failure aborts the whole request.
        T Read<T>(Func<Controller,T> get,bool probe=false) {
            for(int attempt=0;;attempt++) {
                try {
                    if(wire==null) {
                        wire=open();
                        control=new Controller(wire);
                        version=control.Identify();
                    } else if(probe) version=control.Identify();
                    return get(control);
                } catch(IOException) {
                    Dispose();
                    if(sent || attempt!=0) throw;
                    Thread.Sleep(180);
                }
            }
        }
        void Send(ActionPlan action) {
            if(wire==null) Read(c=>true);
            if(!Connected()) throw new IOException("Клиент отключён.");
            hasCurrent=false;
            sent=true;
            try { control.Run(action); }
            catch(IOException) { Dispose(); throw; }
        }
        internal Frame Capture() {
            byte[] data=Read(c=>c.Shot());
            if(history.Count>0 && history[0].Jpeg.SequenceEqual(data)) {
                // Keep the expensive OCR cache when the encoded frame is identical.
                history[0].RefreshTime();
            } else {
                if(history.Count==Capacity) history.RemoveAt(Capacity-1);
                history.Insert(0,new Frame(data));
            }
            hasCurrent=true;
            return history[0];
        }
        static Reply Describe(Frame frame,int steps=0,bool cached=false) {
            var fields=new Dictionary<string,object> {{"screen",frame.Screen}};
            if(frame.Focus!=null) fields["focus"]=frame.Focus;
            if(frame.Selected>0) fields["selected"]=frame.Selected;
            if(steps>0) fields["steps"]=steps;
            if(cached) fields["ageMs"]=(Stopwatch.GetTimestamp()-frame.Time)*1000/Stopwatch.Frequency;
            return new Reply(Reply.Json(fields));
        }
        static bool SameFocus(Frame a,Frame b) {
            if(a.Focus==b.Focus) return true;
            if(a.Focus==null || b.Focus==null || !a.Focus.StartsWith("box@") || !b.Focus.StartsWith("box@")) return false;
            // JPEG edges on a pulsing selection can jitter by a few pixels.
            string[] p=a.Focus.Substring(4).Split(','), q=b.Focus.Substring(4).Split(',');
            return Math.Abs(int.Parse(p[0])-int.Parse(q[0]))<=6 && Math.Abs(int.Parse(p[1])-int.Parse(q[1]))<=6;
        }
        static bool Changed(Frame before,Frame after) {
            return before.Delta(after)>=0.007 ||
                (before.Focus!=null && after.Focus!=null && !SameFocus(before,after));
        }
        static bool Stable(Frame a,Frame b) {
            return SameFocus(a,b) && a.Delta(b)<0.003;
        }
        Frame Until(Frame before,string target,int timeout,bool requireChange) {
            var timer=Stopwatch.StartNew();
            Frame previous=null;
            while(timer.ElapsedMilliseconds<timeout) {
                if(!Connected()) throw new IOException("Клиент отключён.");
                if(previous!=null || requireChange) Thread.Sleep(125);
                Frame current=Capture();
                if(previous!=null && Stable(previous,current) &&
                   (!requireChange || (Changed(before,previous) && Changed(before,current))) &&
                   (target==null || target=="stable" || target=="changed" || current.Screen==target)) {
                    if(timer.ElapsedMilliseconds<=timeout) return current;
                }
                previous=current;
            }
            throw new TimeoutException("Таймаут ожидания "+(target ?? "изменения")+". Проверь state.");
        }
        Frame Execute(Step[] steps) {
            Frame current=null;
            for(int i=0;i<steps.Length;i++) {
                var step=steps[i];
                try {
                    if(step.Op=="expect") {
                        current=current ?? Capture();
                        if(current.Screen!=step.Target) throw new InvalidOperationException("Ожидался "+step.Target+", получен "+current.Screen+".");
                    } else if(step.Op=="wait") {
                        bool change=step.Target=="changed";
                        current=Until(change ? (current ?? Capture()) : null,step.Target,step.Timeout,change);
                    } else {
                        current=current ?? Capture();
                        string dest=step.Target;
                        if(steps.Length>1 && dest==null) {
                            dest=current.Screen;
                            if(dest=="UNKNOWN") throw new InvalidOperationException("Экран не распознан.");
                        }
                        Send(step.Action);
                        current=Until(current,dest,step.Timeout,true);
                    }
                } catch(Exception ex) {
                    throw new InvalidOperationException("Шаг "+(i+1)+". "+ex.Message,ex);
                }
            }
            return current;
        }
        internal static Reply Inspect(Frame f,string[] args) {
            if(args.Length==1 && args[0]=="state") return Describe(f);
            if(args[0]=="ocr" && args.Length<=3) {
                var area=args.Length<2 ? Rectangle.Empty : args[1]=="focus" ? f.FocusArea : Frame.Region(args[1]);
                return new Reply(Reply.Json(new {text=f.Text(area,args.Length==3 ? args[2] : "")}));
            }
            throw new ArgumentException("Проверь параметры анализа.");
        }
        internal Reply Handle(string[] args) {
            sent=false;
            try {
                var result=Dispatch(args);
                result.Version=version;
                return result;
            } catch(Exception ex) {
                var result=Reply.Error(ex);
                if(sent) result.Message+=" Ввод мог сработать. Повтора не было.";
                return result;
            }
        }
        Reply Dispatch(string[] args) {
            if(args.Length==0) throw new ArgumentException("Нет команды.");
            string op=args[0].ToLowerInvariant();
            if(op=="status" && args.Length==1) {
                Read(c=>true,true);
                return new Reply("OK USB "+version+" "+(PixelOps.Native?"OpenCV":"CPU"));
            }
            if(op=="cached" && args.Length==1) {
                if(!hasCurrent) throw new InvalidOperationException("Кэш пуст. Запроси state.");
                return Describe(history[0],0,true);
            }
            if(op=="recent" && args.Length==2) {
                int index;
                if(!int.TryParse(args[1],out index) || index<0 || index>=Capacity) throw new ArgumentException("Индекс 0–5.");
                if(index>=history.Count) throw new InvalidOperationException("Нет такого кадра в памяти.");
                return new Reply("OK") {Image=history[index].Jpeg};
            }
            if(op=="shot" && args.Length==1) return new Reply("OK"){Image=Capture().Jpeg};
            if((op=="state" && args.Length==1) || (op=="ocr" && args.Length<=3)) return Inspect(Capture(),args);
            if(op=="check" || op=="wait" || op=="macro") {
                Step[] steps;
                if(op=="macro") {
                    if(args.Length!=2) throw new ArgumentException("Передай макрос одной строкой.");
                    steps=Step.Script(args[1]);
                } else {
                    var step=Step.Parse(op=="check" ? args.Skip(1).ToArray() : args);
                    if(op=="check" && step.Action==null) throw new ArgumentException("Укажи действие.");
                    steps=new[]{step};
                }
                return Describe(Execute(steps),steps.Length);
            }
            Send(ActionPlan.Parse(args));
            return new Reply("OK sent");
        }
    }
}
