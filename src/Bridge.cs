using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SwitchLink {
    // One resident USB owner per Windows session. IPC never handles file names or arbitrary USB strings.
    internal static class Bridge {
        static readonly SecurityIdentifier user=WindowsIdentity.GetCurrent().User;
        static readonly string name="SwitchLink2-"+Process.GetCurrentProcess().SessionId+"-"+user.Value;
        static readonly string ready=@"Local\"+name+"-Ready";
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool PeekNamedPipe(SafePipeHandle handle,IntPtr data,uint size,IntPtr read,IntPtr available,IntPtr left);

        internal static bool Active {
            get {
                EventWaitHandle e;
                if(!EventWaitHandle.TryOpenExisting(ready,out e)) return false;
                using(e) return e.WaitOne(0);
            }
        }
        internal static Reply Start() {
            if(Active) return new Reply("OK session");
            string exe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"switchctl.exe");
            using(var child=Process.Start(new ProcessStartInfo(exe,"serve"){
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true })) {
                for(int i=0;i<100;i++) {
                    if(Active) return new Reply("OK session");
                    if(child.WaitForExit(50)) break;
                }
            }
            return new Reply("Не удалось запустить сеанс. Проверь занятость USB.",1);
        }

        static void Send(Stream pipe,byte[] data) {
            var length=BitConverter.GetBytes(data.Length);
            pipe.Write(length,0,4);
            pipe.Write(data,0,data.Length);
            pipe.Flush();
        }
        static byte[] Receive(Stream pipe,int max,int ms) {
            byte[] data=new byte[4];
            var timer=Stopwatch.StartNew();
            for(int part=0;part<2;part++) {
                int pos=0;
                while(pos<data.Length) {
                    var read=pipe.ReadAsync(data,pos,data.Length-pos);
                    if(!read.Wait(Math.Max(0,ms-(int)timer.ElapsedMilliseconds)))
                        throw new TimeoutException("Таймаут сеанса.");
                    if(read.Result<1) throw new EndOfStreamException("Сеанс прерван.");
                    pos+=read.Result;
                }
                if(part==0) {
                    int length=BitConverter.ToInt32(data,0);
                    if(length<1 || length>max) throw new IOException("Недопустимый размер ответа.");
                    data=new byte[length];
                }
            }
            return data;
        }
        static byte[] Pack(Reply reply) {
            using(var m=new MemoryStream()) using(var b=new BinaryWriter(m)) {
                b.Write(reply.Code); b.Write(reply.Version ?? ""); b.Write(reply.Message);
                if(reply.Image!=null) b.Write(reply.Image);
                return m.ToArray();
            }
        }
        static Reply Unpack(byte[] data) {
            using(var m=new MemoryStream(data)) using(var b=new BinaryReader(m)) {
                int code=b.ReadInt32();
                string version=b.ReadString();
                var result=new Reply(b.ReadString(),code){Version=version};
                if(m.Position<m.Length) result.Image=b.ReadBytes((int)(m.Length-m.Position));
                return result;
            }
        }

        internal static Reply Call(params string[] args) {
            if(!Active) {
                if(args[0]=="stop") return new Reply("OK stopped");
                if(args[0]=="recent" || args[0]=="cached") return new Reply("Нужен сеанс switchctl start.",1);
                return Controller.Exclusive(()=> {
                    using(var s=new Session(()=>new Usb())) return s.Handle(args);
                });
            }
            if(args.Any(a=>a.Contains("\0"))) throw new ArgumentException("Недопустимые параметры.");
            var payload=Encoding.UTF8.GetBytes(string.Join("\0",args));
            if(payload.Length<1 || payload.Length>8192) throw new ArgumentException("Слишком длинная команда.");
            // Never fall back to another transport on a failed request: the input might have been sent.
            using(var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,
                TokenImpersonationLevel.Identification)) {
                try { client.Connect(500); }
                catch(TimeoutException) { return new Reply("Сеанс занят.",1); }
                Send(client,payload);
                return Unpack(Receive(client,1100000,150000));
            }
        }

        internal static int Serve(Func<IWire> factory) {
            var acl=new PipeSecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                PipeAccessRights.FullControl,AccessControlType.Deny));
            acl.AddAccessRule(new PipeAccessRule(user,PipeAccessRights.FullControl,AccessControlType.Allow));
            return Controller.Exclusive(()=> {
                using(var session=new Session(factory))
                using(var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,8192,65536,acl))
                using(var signal=new EventWaitHandle(false,EventResetMode.ManualReset,ready)) {
                    signal.Set();
                    try {
                        while(true) {
                            pipe.WaitForConnection();
                            bool stop=false;
                            try {
                                string[] args=Encoding.UTF8.GetString(Receive(pipe,8192,3000)).Split('\0');
                                stop=args.Length==1 && args[0]=="stop";
                                session.Connected=()=>PeekNamedPipe(pipe.SafePipeHandle,IntPtr.Zero,0,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                                Reply reply=stop ? new Reply("OK stopped") : session.Handle(args);
                                if(stop) signal.Reset();
                                Send(pipe,Pack(reply));
                                pipe.WaitForPipeDrain();
                            } catch(IOException) {} catch(TimeoutException) {} catch(AggregateException) {}
                            finally { if(pipe.IsConnected) pipe.Disconnect(); }
                            if(stop) return 0;
                        }
                    } finally { signal.Reset(); }
                }
            });
        }
    }
}
