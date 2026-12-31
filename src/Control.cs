using System;
using System.IO;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

[assembly:DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
namespace SwitchLink {
    internal sealed class ActionPlan {
        public readonly string Command;
        public readonly int Wait;
        public const string Keys = "A B X Y L R ZL ZR LSTICK RSTICK PLUS MINUS DUP DDOWN DLEFT DRIGHT HOME CAPTURE";
        ActionPlan(string cmd, int wait) { Command = cmd; Wait = wait; }
        static int Num(string raw, int min, int max) {
            int value;
            if (!int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
                || value < min || value > max) throw new ArgumentException("Ожидается целое число от " + min + " до " + max);
            return value;
        }
        static string Key(string raw) {
            string key = raw.ToUpperInvariant();
            if (!Keys.Split(' ').Contains(key)) throw new ArgumentException("Неизвестная кнопка. Допустимы " + Keys);
            return key;
        }

        // Schedule the return to neutral on the console, even if the host goes away.
        internal static ActionPlan Parse(params string[] args) {
            string op = args.Length == 0 ? "" : args[0].ToLowerInvariant();
            if (op == "tap" && args.Length == 2) return new ActionPlan("click " + Key(args[1]), 70);
            if (op == "detach" && args.Length == 1) return new ActionPlan("detachController", 0);
            if (op == "hold" && args.Length == 3) {
                var keys = args[1].Split('+').Select(Key).ToArray();
                if (keys.Length > 4 || keys.Distinct().Count() != keys.Length)
                    throw new ArgumentException("Укажи от 1 до 4 разных кнопок через +.");
                int ms = Num(args[2], 50, 10000);
                return new ActionPlan("clickSeq +" + string.Join(",+", keys) + ",W" + ms + ",-" +
                    string.Join(",-", keys.Reverse()), ms + 100);
            }
            if (op == "stick" && args.Length == 5) {
                string side = args[1].ToLowerInvariant();
                if (side != "left" && side != "right") throw new ArgumentException("Укажи left или right.");
                string prefix = side == "left" ? "%" : "&";
                int x = Num(args[2], -32768, 32767), y = Num(args[3], -32768, 32767), ms = Num(args[4], 50, 2000);
                return new ActionPlan("clickSeq " + prefix + x + "," + y + ",W" + ms + "," + prefix + "0,0", ms + 100);
            }
            throw new ArgumentException("Проверь параметры. Справка — switchctl help");
        }
    }

    internal sealed class Controller {
        readonly IWire wire;
        internal Controller(IWire transport) { wire = transport; }
        void Send(string command) {
            // usb-botbase reads a separate LE32 size, then replaces the last 2 bytes with CRLF.
            byte[] data = Encoding.ASCII.GetBytes(command + "\r\n");
            wire.Write(BitConverter.GetBytes(data.Length));
            wire.Write(data);
        }
        byte[] Query(string command, int limit) {
            Send(command);
            int length = BitConverter.ToInt32(wire.Read(4), 0);
            if (length < 0 || length > limit) throw new IOException("Некорректный размер ответа. Проверь режим USB.");
            if (length == 0) throw new IOException(command == "pixelPeek" ?
                "Консоль не выдала кадр. Проверь поддержку pixelPeek на этой прошивке." : "Модуль не сообщил версию.");
            return wire.Read(length);
        }
        internal string Identify() {
            string version = Encoding.ASCII.GetString(Query("getVersion", 64)).TrimEnd('\0','\r','\n',' ');
            if (!Regex.IsMatch(version, @"\A[vV]?[0-9]{1,3}\.[0-9]{1,3}([.a-zA-Z0-9_-]{0,20})\z"))
                throw new IOException("Не удалось подтвердить версию usb-botbase.");
            return version;
        }
        internal void Run(ActionPlan plan) {
            Send(plan.Command);
            Thread.Sleep(plan.Wait);
        }
        internal byte[] Shot() {
            byte[] jpg = Query("pixelPeek", 1024 * 1024);
            if (jpg.Length < 4 || jpg[0] != 255 || jpg[1] != 216 ||
                jpg[jpg.Length-2] != 255 || jpg[jpg.Length-1] != 217)
                throw new IOException("Ответ pixelPeek не содержит полного JPEG.");
            using (var stream = new MemoryStream(jpg))
            using (var image = Image.FromStream(stream, false, true)) {
                if (image.Width > 4096 || image.Height > 4096) throw new IOException("Слишком большой кадр.");
            }
            return jpg;
        }

        // A one-shot command and the background session use the same exclusive USB lease.
        internal static T Exclusive<T>(Func<T> op) {
            using (var gate = new Mutex(false, @"Local\SwitchLink_USB_057E_3000")) {
                try { if (!gate.WaitOne(3500)) throw new IOException("Консоль занята. Повтори команду чуть позже."); }
                catch (AbandonedMutexException) { }
                try { return op(); } finally { gate.ReleaseMutex(); }
            }
        }
        internal static string Save(byte[] jpg, string name) {
            string path = Path.GetFullPath(name);
            if (!new[]{".jpg",".jpeg"}.Contains(Path.GetExtension(path).ToLowerInvariant()))
                throw new ArgumentException("Имя файла должно заканчиваться на .jpg или .jpeg.");
            using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) f.Write(jpg, 0, jpg.Length);
            return path;
        }
    }
}
