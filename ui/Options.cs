using System.Text;
using System.Text.Json;

namespace Racha;

internal static class Paths
{
    internal static string? Probe {get;set;}
    internal static string Root => Directory.CreateDirectory(Probe ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Racha")).FullName;
    internal static string Preferences => Path.Combine(Root, "ajustes.json");
    internal static string DefaultFolder => Path.Combine(Probe ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Racha");
    internal static string Cache => Path.Combine(Root,"miniaturas");
    internal static string Components {
        get {
#if PORTABLE
            return Path.Combine(AppContext.BaseDirectory,"componentes");
#else
            return Path.Combine(Root,"componentes");
#endif
        }
    }
    internal static string Origin => Environment.GetEnvironmentVariable("RACHA_ORIGIN")??Environment.ProcessPath!;
    internal static string Engine => Path.Combine(Components,"Racha.Capture.exe");
    internal static void Prepare()
    {
#if PORTABLE
        if(!File.Exists(Engine)||!File.Exists(Path.Combine(Components,"Racha.Media.exe")))
            throw new IOException("Faltan componentes de Racha. Vuelve a abrir la versión portátil.");
#else
        Directory.CreateDirectory(Components);
        foreach (var name in new[]{"Racha.Capture.exe","Racha.Media.exe"})
        {
            string path=Path.Combine(Components,name);
            using var input=typeof(Paths).Assembly.GetManifestResourceStream(name) ?? throw new IOException("Falta el componente "+name);
            byte[] binary=new byte[input.Length];
            input.ReadExactly(binary);
            if(File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(binary)) continue;
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try { File.WriteAllBytes(temp,binary);File.Move(temp,path,true); }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
#endif
    }
}

internal record AudioApp(string Target,string Label,int Volume,bool Enabled);
internal record Source(string Mode, string Target, string Label, int Width, int Height)
{
    public IntPtr Handle {get;init;}
    public string ExePath {get;init;}="";
    public string WindowClass {get;init;}="";
    public int Pid {get;init;}
    public override string ToString() => $"{Label}   ·   {Width} × {Height}";
    public string ShortLabel => Mode == "window" ? Path.GetFileNameWithoutExtension(Target.Split(':').Last()) : Label;
    public static List<Source> Screens() => Forms.Screen.AllScreens.OrderByDescending(s => s.Primary)
        .Select((s,i) => new Source("monitor",s.DeviceName, s.Primary ? "Pantalla principal" : $"Pantalla {i+1}", s.Bounds.Width & ~3, s.Bounds.Height & ~1)).ToList();

    public static Source? ReadWindow(IntPtr h,Prefs? rules=null)
    {
        if(h==0 || !Native.IsWindowVisible(h) || Native.IsIconic(h)) return null;
        if(!Native.GetClientRect(h,out var size) || size.right < (rules==null?160:560) || size.bottom < (rules==null?90:350)) return null;
        if(Native.DwmGetWindowAttribute(h,14,out var cloaked,4)==0 && cloaked!=0) return null;
        Native.GetWindowThreadProcessId(h,out int pid);
        if(pid==Environment.ProcessId || pid==0)return null;
        var cls=new StringBuilder(512);
        if(Native.GetClassName(h,cls,cls.Capacity)==0 || cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd")return null;
        string path=Native.ImagePath(pid);
        if(string.IsNullOrEmpty(path))return null;
        if(rules?.OnlyListed==true && !rules.Included.Contains(path,StringComparer.OrdinalIgnoreCase) && !rules.Included.Contains(Path.GetFileName(path),StringComparer.OrdinalIgnoreCase))return null;
        if(rules!=null && !GameDetector.IsGame(path,cls.ToString(),rules.Included,rules.Excluded))return null;
        var name=new StringBuilder(1024);
        Native.GetWindowText(h,name,name.Capacity);
        if(name.Length==0 && rules==null)return null;
        string Esc(string val)=>val.Replace("#","#22").Replace(":","#3A");
        string target=$"{Esc(name.ToString())}:{Esc(cls.ToString())}:{Esc(Path.GetFileName(path))}";
        string label=rules==null?$"{Path.GetFileNameWithoutExtension(path)}   —   {name}":GameDetector.DisplayName(path);
        return new Source("window",target,label,size.right&~3,size.bottom&~1){Handle=h,ExePath=path,WindowClass=cls.ToString(),Pid=pid};
    }
    public static List<Source> Windows(Prefs? rules=null)
    {
        List<Source> result=new();
        Native.EnumWindows((h,_)=>{
            try {if(ReadWindow(h,rules) is Source s)result.Add(s);}
            catch(Exception) { /* La ventana puede haber desaparecido. */ }
            return true;
        },IntPtr.Zero);
        return rules==null?result.OrderBy(x=>x.Label).ToList():result;
    }

    public static Source? Match(IEnumerable<Source> list, string id)
    {
        var match = list.FirstOrDefault(x => x.Target == id);
        if (match != null) return match;
        if (id.Split(':').Length != 3) return null;
        var similar = list.Where(x => x.Target.Split(':').Skip(1).SequenceEqual(id.Split(':').Skip(1))).ToList();
        return similar.Count == 1 ? similar[0] : null;
    }
}

internal record Prefs
{
    public string Folder {get;set;} = Paths.DefaultFolder;
    public int Seconds {get;set;} = 30;
    public int Fps {get;set;} = 60;
    public int Cq {get;set;} = 18;
    public int Width {get;set;} = 2560;
    public int Height {get;set;} = 1440;
    public bool SystemAudio {get;set;}
    public bool GameAudio {get;set;} = true;
    public bool Mic {get;set;}
    public int GameVolume {get;set;}=100;
    public int MicVolume {get;set;}=100;
    public int SystemVolume {get;set;}=100;
    public int ChimeVolume {get;set;}
    public string MicrophoneId {get;set;}="default";
    public bool MonoMic {get;set;}
    public int TalkKey {get;set;}
    public bool Denoise {get;set;}
    public int SuppressionDb {get;set;}=-30;
    public bool SeparateAudio {get;set;}
    public AudioApp[] AudioApps {get;set;}=[];
    public int LimitGiB {get;set;}
    public bool AutoRecycle {get;set;}
    public bool OnlyLong {get;set;}=true;
    public string VideoDevice {get;set;}="auto";
    public bool Cursor {get;set;}
    public string Mode {get;set;} = "auto";
    public int Schema {get;set;}
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string,JsonElement>? Extra {get;set;}
    public bool OnlyListed {get;set;}
    public string[] Included {get;set;} = [];
    public string[] Excluded {get;set;} = [];
    public int BufferMode {get;set;}
    public bool PreferCache => BufferMode==3;
    [System.Text.Json.Serialization.JsonIgnore] public string BufferLabel=>PreferCache?"Caché":DiskBuffer?"Disco":"RAM";
    public bool DiskBuffer => BufferMode is 2 or 3 || (BufferMode==0 && Seconds>120);
    public int OutputHeight {get;set;}
    public int Aspect {get;set;}
    public bool Stretch => Aspect==2;
    public string Codec {get;set;}="h264";
    public bool HighQuality {get;set;}
    public int MaxMbps {get;set;}
    public string FormatName() => Codec switch { "av1"=>"AV1", "hevc"=>"HEVC", _=>"H.264" };
    public static readonly int[] Rates=[24,30,48,60,90,120,144], Qualities=[14,16,18,20,23],
        Heights=[0,360,480,720,900,1080,1440,2160], Bitrates=[0,8,10,12,15,20,25,30,35,40,45,50,60,70,80,90,100];
    public static readonly string[] Codecs=["h264","hevc","av1"];

    public Prefs Session(Source s)
    {
        int h=OutputHeight==0?s.Height:OutputHeight;
        if(Aspect!=0 && OutputHeight==0 && Math.Abs(s.Width/(double)s.Height-16d/9)>.015)
            h=Heights.FirstOrDefault(y=>y>=s.Height,2160);
        double ratio=Aspect==0?s.Width/(double)s.Height:16d/9;
        if(h*ratio>4096) h=((int)(4096/ratio))&~1;
        int w=Aspect==0 && h==s.Height?s.Width:(int)Math.Round(h*ratio/4)*4;
        return WithSource(s) with { Width=w,Height=h,Label=Mode=="auto"?s.Label:s.ShortLabel };
    }
    public string Target {get;set;} = "";
    public string Label {get;set;} = "Pantalla principal";
    public Key Hotkey {get;set;} = Key.F8;
    public ModifierKeys Modifiers {get;set;} = ModifierKeys.None;
    public string HotkeyText() => ((Modifiers & ModifierKeys.Control)!=0 ? "Ctrl + " : "") + ((Modifiers & ModifierKeys.Alt)!=0 ? "Alt + " : "") + ((Modifiers & ModifierKeys.Shift)!=0 ? "Mayús + " : "") + Hotkey;
    public string LengthText() => Length(Seconds);
    public static string Length(int seconds) => (seconds>=60 ? $"{seconds/60} min" : "") + (seconds%60==0 ? "" : (seconds>=60?" ":"")+$"{seconds%60} s");
    public int PeakKbps() => MaxMbps>0 ? MaxMbps*1000 : Math.Clamp((int)Math.Round(48000 * (Width*Height/3686400.0) * Math.Sqrt(Fps/60.0) * Math.Pow(2,(20-Cq)/8.0) / 1000)*1000,10000,64000);
    public double PeakMiB() => (PeakKbps()+192.0*(SeparateAudio?1+(GameAudio||SystemAudio?1:0)+(Mic?1:0)+(SystemAudio?0:Math.Min(3,AudioApps.Count(a=>a.Enabled))):1))*1000*Seconds/8/1048576;
    public Prefs WithSource(Source s) => this with {Target = s.Target, Mode=s.Mode, Label=s.ShortLabel, Width=s.Width, Height=s.Height};
    public static Prefs Load()
    {
        var screens = Source.Screens();
        try
        {
            var p = JsonSerializer.Deserialize<Prefs>(File.ReadAllText(Paths.Preferences))!;
            if(p.Schema<2)
            {
                p=p with {Mode="auto",Target="", Label="", Schema=2, Mic=false, SystemAudio=false, GameAudio=true};
            }
            if (p.Seconds>=30 && p.Seconds<=1200 && p.Seconds%30==0 && Rates.Contains(p.Fps) && Qualities.Contains(p.Cq) &&
                Heights.Contains(p.OutputHeight) && Bitrates.Contains(p.MaxMbps) && Codecs.Contains(p.Codec) && p.Aspect is >=0 and <=2 &&
                p.BufferMode is >=0 and <=3 && p.AudioApps!=null && p.Included!=null && p.Excluded!=null && Path.IsPathFullyQualified(p.Folder) &&
                !new Uri(p.Folder).IsUnc && p.Mode is "auto" or "monitor" or "window")
                return p.Mode == "monitor" && Source.Match(screens,p.Target) is Source s ? p.WithSource(s) : p;
        } catch { }
        return new Prefs{Schema=2,Width=screens[0].Width,Height=screens[0].Height,Label=""};
    }

    public void Save()
    {
        Profiles.Write("ajustes.json",this);
    }
    public static string Size(double bytes) => bytes>=1073741824 ? $"{bytes/1073741824:0.##} GB" : $"{bytes/1048576:0.#} MB";
}

internal static class Native
{
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process,uint flags,StringBuilder name,ref int length);
    public static string ImagePath(int pid)
    {
        var handle=OpenProcess(0x1000,false,pid);
        try {
            if(handle!=0) {
                int len=2048;
                var name=new StringBuilder(len);
                if(QueryFullProcessImageName(handle,0,name,ref len))return name.ToString();
            }
            using var p=Process.GetProcessById(pid);
            return p.ProcessName+".exe";
        } catch {return "";}
        finally { if(handle!=0) CloseHandle(handle); }
    }
    public const int Restore = 0x8005;
    public delegate bool EnumProc(IntPtr handle, IntPtr param);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int left,top,right,bottom; }
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f,IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h,out Rect r);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder b, int n);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder b, int n);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int len);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int len);
    public static void Rounded(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        int value=2;
        DwmSetWindowAttribute(h,33,ref value,4);
        value=1;
        DwmSetWindowAttribute(h,20,ref value,4);
    }
}
