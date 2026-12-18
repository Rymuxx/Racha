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

    [StructLayout(LayoutKind.Explicit, Size = 80)]
    struct Counters
    {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(72)] public long PrivateUsage;
    }
    [DllImport("kernel32.dll")] static extern bool K32GetProcessMemoryInfo(nint process, ref Counters counters, uint size);
    internal static long PrivateBytes()
    {
        // PROCESS_MEMORY_COUNTERS_EX x64. No enumerar los procesos de todo el
        // equipo una vez por segundo para consultar un contador propio.
        var counters = new Counters { Size = 80 };
        if (K32GetProcessMemoryInfo(-1, ref counters, 80)) return counters.PrivateUsage;
        using var self = Process.GetCurrentProcess();
        return self.PrivateMemorySize64;
    }

    // libobs busca sus auxiliares junto al apphost. En la edición portátil
    // vienen incluidos y no se modifica ningún archivo de la aplicación.
    internal static void Setup(string bin, bool portable)
    {
        string lib = Path.Combine(bin, "obs.dll");
        if (!File.Exists(lib)) throw new Exception("Faltan componentes de captura. Vuelve a extraer la carpeta completa de Racha.");
        var version = FileVersionInfo.GetVersionInfo(lib);
        if (version.FileMajorPart != 32)
            throw new Exception("Esta versión de Racha requiere los componentes de OBS Studio 32 de 64 bits.");
        if (portable)
        {
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "obs-ffmpeg-mux.exe")))
                throw new Exception("Falta el multiplexor de vídeo. Vuelve a extraer la carpeta completa de Racha.");
        }
        else CopyHelpers(bin);
        SetProcessDpiAwarenessContext(-4);
        Directory.SetCurrentDirectory(bin);
        if (!SetDllDirectory(bin)) throw new Exception("No se pudieron cargar las bibliotecas de OBS.");
        Environment.SetEnvironmentVariable("PATH", bin + ";" + Environment.GetEnvironmentVariable("PATH"));
        NativeLibrary.Load(lib);
    }

    static void CopyHelpers(string bin)
    {
        foreach (var file in new[] { "obs-nvenc-test.exe", "obs-amf-test.exe", "obs-qsv-test.exe", "obs-ffmpeg-mux.exe" })
        {
            string src = Path.Combine(bin, file), dest = Path.Combine(AppContext.BaseDirectory, file);
            if (!File.Exists(src) && file != "obs-ffmpeg-mux.exe") continue;
            byte[] binary = File.ReadAllBytes(src);
            if (File.Exists(dest) && File.ReadAllBytes(dest).AsSpan().SequenceEqual(binary)) continue;
            var tmp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllBytes(tmp, binary); File.Move(tmp, dest, true); }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }

    internal const uint Nvidia = 0x10DE, Amd = 0x1002, Intel = 0x8086;
    internal readonly record struct Adapter(int Index, uint Vendor);
    // OBS selecciona el adaptador mediante IDXGIFactory1::EnumAdapters1.
    // El índice de la GPU integrada puede ser 0 en equipos con dos salidas.
    internal static unsafe List<Adapter> Adapters()
    {
        var adapters = new List<Adapter>();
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
                    if (describe(adapter, description) == 0)
                    {
                        uint vendor = *(uint*)(description + 256);
                        if (vendor != 0x1414) adapters.Add(new(i, vendor)); // omitir Microsoft Basic Render
                    }
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        if (adapters.Count == 0) adapters.Add(new(0, 0));
        return adapters.OrderBy(gpu => gpu.Vendor switch { Nvidia => 0, Amd => 1, Intel => 2, _ => 3 }).ToList();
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
