namespace Racha;

static class WindowBounds
{
    [StructLayout(LayoutKind.Sequential)] struct Pair {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct MinMax {public Pair Reserved,Size,Position,MinTrack,MaxTrack;}
    [StructLayout(LayoutKind.Sequential)] struct Info {public int Size;public Native.Rect Monitor,Work;public int Flags;}
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(nint monitor,ref Info info);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint window);
    internal static bool Constrain(nint window,nint ptr)
    {
        if(ptr==0)return false;
        var monitor=MonitorFromWindow(window,2);
        var info=new Info{Size=Marshal.SizeOf<Info>()};
        if(monitor==0 || !GetMonitorInfo(monitor,ref info))return false;
        var mm=Marshal.PtrToStructure<MinMax>(ptr);
        var a=info.Work;
        mm.Position=new Pair{X=a.left-info.Monitor.left,Y=a.top-info.Monitor.top};
        mm.Size=new Pair{X=a.right-a.left,Y=a.bottom-a.top};
        double dpi=Math.Max(96,GetDpiForWindow(window))/96d;
        mm.MinTrack=new Pair{X=Math.Min(mm.Size.X,(int)(790*dpi)),Y=Math.Min(mm.Size.Y,(int)(480*dpi))};
        Marshal.StructureToPtr(mm,ptr,false);
        return true;
    }
}

static class Chime
{
    public static void Play(int volume)
    {
        if(volume<1)return;
        _=Task.Run(()=>{
            try{
                using var buffer=new MemoryStream();
                using var w=new BinaryWriter(buffer);
                const int rate=24000,n=4800;
                w.Write("RIFF"u8);w.Write(36+n*2);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)1);
                w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(n*2);
                for(int i=0;i<n;++i){
                    double t=i/(double)rate;
                    double wave=Math.Sin(Math.Tau*660*t)*Math.Exp(-30*t);
                    if(t>.06)wave+=Math.Sin(Math.Tau*990*(t-.06))*Math.Exp(-30*(t-.06));
                    w.Write((short)(Math.Clamp(volume,0,150)*76*wave));
                }
                w.Flush();buffer.Position=0;
                using var player=new System.Media.SoundPlayer(buffer);player.PlaySync();
            }catch{}
        });
    }
}
