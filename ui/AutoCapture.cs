namespace Racha;

public partial class MainWindow
{
    // Avisos de cambios de ventana de Windows, fuera de los procesos de juego.
    delegate void WinEvent(IntPtr hook,uint evt,IntPtr window,int obj,int child,uint tid,uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint start,uint end,IntPtr dll,WinEvent callback,uint pid,uint tid,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    readonly DispatcherTimer scan=new(DispatcherPriority.Background);
    WinEvent? listener;
    IntPtr focusHook, restoreHook, shownHook;
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
    bool paused, settingsOpen, closedGame, allWindows;
    int attempts;
    long nextAttempt;
    Source? target;
    Prefs? session;
    string? assignedKey;
    bool Auto => prefs.Mode=="auto";
    bool Watching => Auto && !paused && !exiting && !settingsOpen;
    string KeyLabel => assignedKey??prefs.HotkeyText();
    readonly Forms.ToolStripMenuItem trayPause=new("Pausar detección");
    void ListenForGames()
    {
        scan.Tick+=(_,_)=>CheckGames();
        listener=(_,evt,h,obj,child,_,_)=>{
            if(h==0 || obj!=0 || child!=0 || !Watching || h==hwnd || target?.Handle==h && state==Phase.Ready)return;
            if(evt==0x8002){
                if(state!=Phase.Off && !closedGame || h!=GetAncestor(h,2))return;
                if(!Native.GetClientRect(h,out var size) || size.right<560 || size.bottom<350)return;
                if(!scan.IsEnabled)Schedule(true,1050);
                else allWindows=true;
                return;
            }
            Schedule(false,850);
        };
        focusHook=SetWinEventHook(3,3,0,listener,0,0,2);
        restoreHook=SetWinEventHook(0x17,0x17,0,listener,0,0,2);
        shownHook=SetWinEventHook(0x8002,0x8002,0,listener,0,0,2);
        Schedule(true,600);
    }
    void StopWatching()
    {
        scan.Stop();
        if(focusHook!=0)UnhookWinEvent(focusHook);
        if(restoreHook!=0)UnhookWinEvent(restoreHook);
        if(shownHook!=0)UnhookWinEvent(shownHook);
        focusHook=restoreHook=shownHook=0;
        listener=null;
    }
    void Schedule(bool full,int milliseconds)
    {
        if(!Watching)return;
        allWindows|=full;
        scan.Stop();
        scan.Interval=TimeSpan.FromMilliseconds(milliseconds);
        scan.Start();
    }
    async void CheckGames()
    {
        scan.Stop();
        if(!Watching)return;
        if(state is Phase.Stopping or Phase.Starting or Phase.Saving){Schedule(true,1500);return;}
        bool scanAll=allWindows || focusHook==0;
        allWindows=false;
        try {
            var candidate=Source.ReadWindow(GetForegroundWindow(),prefs);
            if(candidate==null && scanAll && (state==Phase.Off || closedGame))
                candidate=Source.Windows(prefs).FirstOrDefault();
            if(candidate==null) {
                if(focusHook==0) Schedule(true,6500);
                return;
            }
            if(state!=Phase.Off)
            {
                if(target?.Handle==candidate.Handle || (!closedGame && target?.Pid==candidate.Pid && !Native.IsIconic(target.Handle)))return;
                // Solo un nuevo juego en primer plano puede sustituir al anterior.
                if(!closedGame && candidate.Handle!=GetForegroundWindow())return;
                await StopAsync();
            }
            if(!Watching || state!=Phase.Off) return;
            if(Environment.TickCount64<nextAttempt){Schedule(true,(int)(nextAttempt-Environment.TickCount64+200));return;}
            var confirmed=Source.ReadWindow(candidate.Handle,prefs);
            if(confirmed==null || confirmed.Pid!=candidate.Pid)return;
            _=StartCapture(confirmed);
        } catch(Exception ex){Notify("Error de detección. "+ex.Message,true);}
    }
    async void PauseDetection(object? sender,EventArgs e)
    {
        if(!Auto || settingsOpen || exiting)return;
        paused=!paused;
        scan.Stop();
        attempts=0;
        nextAttempt=0;
        if(paused)await StopAsync();
        ShowState();
        if(!paused)Schedule(true,250);
    }
    void SessionEnded(bool expected)
    {
        if(!Watching)return;
        if(expected){attempts=0;nextAttempt=0;Schedule(true,650);return;}
        attempts=Math.Min(5,attempts+1);
        int backoff=attempts switch {1=>3200,2=>9500,3=>20000,_=>60000};
        nextAttempt=Environment.TickCount64+backoff;
        Schedule(true,backoff);
    }
    void RegisterShortcut()
    {
        shortcut=false;
        foreach(var option in new[]{prefs, prefs with{Modifiers=ModifierKeys.Control|ModifierKeys.Shift,Hotkey=Key.F8}, prefs with{Modifiers=ModifierKeys.Control|ModifierKeys.Shift,Hotkey=Key.F10}})
        {
            if(!Native.RegisterHotKey(hwnd,725,0x4000|(uint)option.Modifiers,(uint)KeyInterop.VirtualKeyFromKey(option.Hotkey)))continue;
            shortcut=true;
            assignedKey=option.HotkeyText();
            break;
        }
    }
}

internal static class StartAtLogin
{
    const string KeyName="Racha.Clips";
    const string KeyPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool Enabled
    {
        get {
            if(Paths.Probe!=null)return false;
            using var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(KeyPath);
            return key?.GetValue(KeyName) is string s && s.Equals(Command,StringComparison.OrdinalIgnoreCase);
        }
    }
    static string Command=>$"\"{Environment.ProcessPath}\" --bandeja";
    public static void Set(bool desired)
    {
        if(Paths.Probe!=null || Enabled==desired)return;
        using var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(KeyPath);
        if(desired) key.SetValue(KeyName,Command);
        else key.DeleteValue(KeyName,false);
    }
}
