using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace SwitchLink {
    // All buffers below are contiguous BGR, with one byte per channel.
    internal static class PixelOps {
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr LoadLibraryEx(string path, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll", CharSet=CharSet.Ansi, ExactSpelling=true)]
        static extern IntPtr GetProcAddress(IntPtr library, string name);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr library);
        [StructLayout(LayoutKind.Sequential)]
        internal struct Color3 {
            public double B,G,R,A;
            public Color3(int b,int g,int r) { B=b; G=g; R=r; A=0; }
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr CreateHeader(int rows,int cols,int type);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void SetData(IntPtr m,IntPtr data,int step);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void ReleaseHeader(ref IntPtr m);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void AbsDiff(IntPtr a,IntPtr b,IntPtr output);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void InRange(IntPtr a,Color3 low,Color3 high,IntPtr output);
        static CreateHeader create;
        static SetData set;
        static ReleaseHeader release;
        static AbsDiff diff;
        static InRange range;
        static T Bind<T>(IntPtr dll,string name) where T:class {
            return (T)(object)Marshal.GetDelegateForFunctionPointer(GetProcAddress(dll,name),typeof(T));
        }

        // Load installed x64 binaries only from Program Files. Never search the working directory.
        static PixelOps() {
            if(Environment.GetEnvironmentVariable("SWITCHLINK_CPU")=="1") return;
            try {
                string root=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string cv=Path.Combine(root,@"OpenCV\bin");
                var candidates=Directory.Exists(cv) ? Directory.GetFiles(cv,"opencv_world4*.dll")
                    .Where(p=>!p.EndsWith("d.dll",StringComparison.OrdinalIgnoreCase)) : Enumerable.Empty<string>();
                foreach(string file in candidates.Concat(new[]{ Path.Combine(root,
                    @"Adobe\Adobe After Effects 2022\Support Files\opencv_world452.dll") })) {
                    if(!File.Exists(file)) continue;
                    IntPtr lib=LoadLibraryEx(file,IntPtr.Zero,0x900); // DLL_LOAD_DIR | SYSTEM32
                    if(lib==IntPtr.Zero) continue;
                    try {
                        create=Bind<CreateHeader>(lib,"cvCreateMatHeader");
                        set=Bind<SetData>(lib,"cvSetData");
                        release=Bind<ReleaseHeader>(lib,"cvReleaseMat");
                        diff=Bind<AbsDiff>(lib,"cvAbsDiff");
                        range=Bind<InRange>(lib,"cvInRangeS");
                        return;
                    } catch(ArgumentException) { FreeLibrary(lib); }
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        internal static bool Native { get { return range!=null; } }
        sealed class Mat : IDisposable {
            GCHandle pin;
            public IntPtr Ptr;
            public Mat(byte[] data,int channels) {
                Ptr=create(1,data.Length/channels,channels==3 ? 16 : 0); // CV_8UC3 or CV_8UC1
                if(Ptr==IntPtr.Zero) throw new OutOfMemoryException();
                pin=GCHandle.Alloc(data,GCHandleType.Pinned);
                set(Ptr,pin.AddrOfPinnedObject(),data.Length);
            }
            public void Dispose() { release(ref Ptr); pin.Free(); }
        }

        // Inclusive limits, also used by cvInRangeS in OpenCV 4.x.
        internal static byte[] Mask(byte[] bgr,Color3 lo,Color3 hi,bool managed=false) {
            var mask=new byte[bgr.Length/3];
            if(Native && !managed) {
                using(var a=new Mat(bgr,3)) using(var b=new Mat(mask,1)) range(a.Ptr,lo,hi,b.Ptr);
            } else {
                for(int i=0,k=0;i<mask.Length;i++,k+=3)
                    if(bgr[k]>=lo.B && bgr[k]<=hi.B && bgr[k+1]>=lo.G && bgr[k+1]<=hi.G &&
                       bgr[k+2]>=lo.R && bgr[k+2]<=hi.R) mask[i]=255;
            }
            return mask;
        }
        internal static double Change(byte[] before,byte[] after,bool managed=false) {
            if(before.Length!=after.Length || before.Length==0 || before.Length%3!=0)
                throw new ArgumentException("Несовместимые кадры.");
            int changed=0;
            if(Native && !managed) {
                var delta=new byte[before.Length];
                using(var a=new Mat(before,3)) using(var b=new Mat(after,3)) using(var d=new Mat(delta,3))
                    diff(a.Ptr,b.Ptr,d.Ptr);
                for(int i=0;i<delta.Length;i+=3)
                    if(delta[i]>38 || delta[i+1]>38 || delta[i+2]>38) changed++;
            } else {
                for(int i=0;i<before.Length;i+=3)
                    if(Math.Abs(before[i]-after[i])>38 || Math.Abs(before[i+1]-after[i+1])>38 ||
                        Math.Abs(before[i+2]-after[i+2])>38) changed++;
            }
            return changed*3.0/before.Length;
        }
    }
}
