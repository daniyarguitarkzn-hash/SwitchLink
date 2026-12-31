using System;
using System.IO;
using System.Linq;
using System.Text;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace SwitchLink {
    internal interface IWire : IDisposable {
        void Write(byte[] packet);
        byte[] Read(int size);
    }

    // Only inspect present USB devices. Do not rely on the registry's disconnected history.
    internal static class Devices {
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_ID_List_SizeW(out int length, string filter, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, int length, int flags);

        internal static string[] Present() {
            const int flags = 0x101; // ENUMERATOR | PRESENT
            for (int attempt = 0; attempt < 3; attempt++) {
                int n;
                if (CM_Get_Device_ID_List_SizeW(out n, "USB", flags) != 0) break;
                var buf = new char[n];
                if (CM_Get_Device_ID_ListW("USB", buf, n, flags) == 0)
                    return new string(buf).ToUpperInvariant().Split('\0');
            }
            throw new IOException("Windows не вернула список USB-устройств.");
        }

        internal static string Diagnose(string[] ids) {
            int n = ids.Count(id => id.StartsWith(@"USB\VID_057E&PID_3000\"));
            if (n > 1) return "Обнаружено несколько Switch. Оставь подключённой одну консоль.";
            if (n == 1) return null;
            if (ids.Any(id => id.StartsWith(@"USB\VID_057E&PID_2000")))
                return "Switch подключена (057E:2000). Для управления нужен usb-botbase (057E:3000). Не меняй драйвер 057E:2000.";
            if (ids.Any(id => id.StartsWith(@"USB\VID_057E&PID_201D")))
                return "Switch подключена в режиме передачи файлов (057E:201D). Закрой MTP и проверь запуск usb-botbase.";
            if (ids.Any(id => id.StartsWith(@"USB\VID_0955&PID_7321")))
                return "Обнаружен режим RCM. Загрузи 4IFIR до главного меню.";
            return "Нет устройства 057E:3000. Проверь модуль, кабель и подключение напрямую к ПК.";
        }
    }

    internal sealed class Usb : IWire {
        const string Dll = "libusbK.dll";
        [DllImport(Dll, SetLastError=true)] static extern bool LstK_Init(out IntPtr list, int flags);
        [DllImport(Dll, SetLastError=true)] static extern bool LstK_FindByVidPid(IntPtr list, int vid, int pid, out IntPtr info);
        [DllImport(Dll)] static extern bool LstK_Free(IntPtr list);
        [DllImport(Dll, SetLastError=true)] static extern bool UsbK_Init(out IntPtr handle, IntPtr info);
        [DllImport(Dll)] static extern bool UsbK_Free(IntPtr handle);
        [DllImport(Dll, SetLastError=true)] static extern bool UsbK_SetPipePolicy(IntPtr handle, byte pipe, int policy, int size, ref int value);
        [DllImport(Dll, SetLastError=true)] static extern bool UsbK_WritePipe(IntPtr handle, byte pipe, byte[] data, int length, out int sent, IntPtr overlapped);
        [DllImport(Dll, SetLastError=true)] static extern bool UsbK_ReadPipe(IntPtr handle, byte pipe, [Out] byte[] data, int length, out int got, IntPtr overlapped);

        [StructLayout(LayoutKind.Sequential)]
        struct Pipe { public int Type; public byte Id; public ushort Packet; public byte Interval; }
        [DllImport(Dll, SetLastError=true)] static extern bool UsbK_QueryPipe(IntPtr handle, byte setting, byte index, out Pipe pipe);

        IntPtr handle;
        byte input, output;
        static void Check(bool success, string action) {
            if (!success) throw new IOException(action + " • " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
        }
        internal static bool Listed() {
            IntPtr list, info;
            Check(LstK_Init(out list, 0), "Ошибка libusbK");
            try { return LstK_FindByVidPid(list, 0x057e, 0x3000, out info); }
            finally { LstK_Free(list); }
        }
        internal Usb() {
            string issue = Devices.Diagnose(Devices.Present());
            if (issue != null) throw new IOException(issue);
            if (!File.Exists(Path.Combine(Environment.SystemDirectory, Dll)))
                throw new IOException("Не найдена системная библиотека libusbK x64. Проверь драйвер.");
            IntPtr list, info;
            Check(LstK_Init(out list, 0), "Ошибка перечисления libusbK");
            try {
                if (!LstK_FindByVidPid(list, 0x057e, 0x3000, out info))
                    throw new IOException("057E:3000 найден, но недоступен через libusbK. Проверь драйвер.");
                IntPtr device;
                Check(UsbK_Init(out device, info), "Закрой другие USB-клиенты и проверь драйвер libusbK");
                handle = device;
                for (byte i = 0; i < 2; i++) {
                    Pipe pipe;
                    Check(UsbK_QueryPipe(handle, 0, i, out pipe), "Не удалось определить USB-каналы");
                    if (pipe.Type != 2) throw new IOException("Ожидался канал USB Bulk.");
                    if ((pipe.Id & 128) != 0) input = pipe.Id;
                    else output = pipe.Id;
                    int timeout = 2500;
                    Check(UsbK_SetPipePolicy(handle, pipe.Id, 3, 4, ref timeout), "Ошибка установки тайм-аута");
                }
                if (input == 0 || output == 0) throw new IOException("Проверь, что запущен именно usb-botbase.");
            } catch { Dispose(); throw; }
            finally { LstK_Free(list); }
        }

        public void Write(byte[] packet) {
            int sent;
            Check(UsbK_WritePipe(handle, output, packet, packet.Length, out sent, IntPtr.Zero), "Ошибка передачи USB");
            if (sent != packet.Length) throw new IOException("Неполная запись USB. Переподключи консоль.");
        }
        public byte[] Read(int size) {
            byte[] data = new byte[size];
            int pos = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (pos < size) {
                if (watch.ElapsedMilliseconds > 5000) throw new IOException("Ответ USB занял слишком много времени.");
                int got;
                int count = Math.Min(65536, size - pos);
                var part = new byte[count];
                Check(UsbK_ReadPipe(handle, input, part, count, out got, IntPtr.Zero), "Нет ответа usb-botbase");
                if (got < 1 || got > count) throw new IOException("Некорректная длина данных USB.");
                Buffer.BlockCopy(part, 0, data, pos, got);
                pos += got;
            }
            return data;
        }
        public void Dispose() {
            if (handle != IntPtr.Zero) { UsbK_Free(handle); handle = IntPtr.Zero; }
        }
    }
}
