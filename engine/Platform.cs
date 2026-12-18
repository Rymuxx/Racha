using System.Runtime.InteropServices;
using System.Diagnostics;

internal static class Platform
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool SetDllDirectory(string path);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(nint ctx);
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(in Guid iid, out nint factory);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory info);
    [StructLayout(LayoutKind.Sequential, Size = 64)] struct Memory
    {
        public int Length, Load;
        public long Physical, Available;
    }
    internal static long FreeRam()
    {
        var info = new Memory { Length = 64 };
        return GlobalMemoryStatusEx(ref info) ? info.Available : long.MaxValue;
    }

    // Los dos subprocesos de libobs se buscan siempre junto al apphost.
    // Se resuelven desde la instalación local del usuario al arrancar.
    internal static void Setup(string bin)
    {
        string lib = Path.Combine(bin, "obs.dll");
        if (!File.Exists(lib)) throw new Exception("Falta OBS Studio de 64 bits en Archivos de programa.");
        var version = FileVersionInfo.GetVersionInfo(lib);
        if (version.FileMajorPart != 32)
            throw new Exception("Esta versión de Racha requiere OBS Studio 32 de 64 bits.");
        foreach (var file in new[] { "obs-nvenc-test.exe", "obs-ffmpeg-mux.exe" })
        {
            string src = Path.Combine(bin, file), dest = Path.Combine(AppContext.BaseDirectory, file);
            byte[] binary = File.ReadAllBytes(src);
            if (File.Exists(dest) && File.ReadAllBytes(dest).AsSpan().SequenceEqual(binary)) continue;
            var tmp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllBytes(tmp, binary); File.Move(tmp, dest, true); }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        SetProcessDpiAwarenessContext(-4);
        Directory.SetCurrentDirectory(bin);
        if (!SetDllDirectory(bin)) throw new Exception("No se pudieron cargar las bibliotecas de OBS.");
        Environment.SetEnvironmentVariable("PATH", bin + ";" + Environment.GetEnvironmentVariable("PATH"));
        NativeLibrary.Load(lib);
    }

    // OBS selecciona el adaptador mediante IDXGIFactory1::EnumAdapters1.
    // El índice de la GPU integrada puede ser 0 en equipos con dos salidas.
    internal static unsafe int NvidiaAdapter()
    {
        Guid iid = new("770aae78-f26f-4dba-a829-253c83d1b387");
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(in iid, out var factory));
        try
        {
            var enumerate = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)(*(nint**)factory)[12];
            byte* description = stackalloc byte[320];
            for (int i = 0; ; ++i)
            {
                nint adapter;
                if (enumerate(factory, i, &adapter) != 0) break;
                try
                {
                    var describe = (delegate* unmanaged[Stdcall]<nint, byte*, int>)(*(nint**)adapter)[10];
                    if (describe(adapter, description) == 0 && *(uint*)(description + 256) == 0x10DE) return i;
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        throw new Exception("No hay ningún adaptador NVIDIA disponible.");
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Monitor
    {
        public int Size, X, Y, Right, Bottom, LeftWork, TopWork, RightWork, BottomWork, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
    }
    delegate bool MonitorCallback(nint handle, nint hdc, nint rect, nint param);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorCallback callback, nint param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(nint monitor, ref Monitor info);
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(nint hwnd, System.Text.StringBuilder text, int length);
    delegate bool WindowCallback(nint hwnd, nint param);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, nint param);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint hwnd, out System.Drawing.Rectangle rect);
    internal static int WindowProcess(nint hwnd) => GetWindowThreadProcessId(hwnd, out int pid) == 0 ? 0 : pid;
    internal static string WindowClass(nint hwnd)
    {
        var buffer = new System.Text.StringBuilder(512);
        return GetClassName(hwnd, buffer, buffer.Capacity) == 0 ? "" : buffer.ToString();
    }

    internal static bool Running(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return !process.HasExited; }
        catch (ArgumentException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; }
    }

    internal static nint RecreatedWindow(int pid, string originalClass)
    {
        nint selected = 0;
        long largest = 0;
        EnumWindows((hwnd, _) =>
        {
            if (WindowProcess(hwnd) != pid || !IsWindowVisible(hwnd) || WindowClass(hwnd) != originalClass
                || !GetClientRect(hwnd, out var r)) return true;
            long area = (long)r.Width * r.Height;
            if (r.Width >= 160 && r.Height >= 90 && area > largest)
            {
                largest = area;
                selected = hwnd;
            }
            return true;
        }, 0);
        return selected;
    }

    internal static nint FindMonitor(string target)
    {
        nint selected = 0;
        EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            var info = new Monitor { Size = Marshal.SizeOf<Monitor>() };
            if (GetMonitorInfo(m, ref info) && string.Equals(info.Name, target, StringComparison.OrdinalIgnoreCase)) selected = m;
            return selected == 0;
        }, 0);
        return selected;
    }
}
