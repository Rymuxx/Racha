using System.ComponentModel;
using System.Text;
using System.Text.Json;

namespace Racha;

public partial class MainWindow : Window
{
    enum Phase { Off, Starting, Ready, Saving, Stopping }
    Phase state;
    Prefs prefs = Prefs.Load();
    readonly DispatcherTimer timer = new(){ Interval=TimeSpan.FromSeconds(4) };
    readonly Forms.NotifyIcon tray = new();
    readonly Forms.ToolStripMenuItem trayAction = new(), trayStop = new("Detener captura");
    IntPtr hwnd;
    bool shortcut, exiting, permitExit, engineError, needReload, gallerySuspended;
    readonly Stopwatch capturedTime=new();
    bool suspended;
    string method="", memoryText="";
    Process? engine;
    TaskCompletionSource? done;
    internal static Brush BrushOf(string value) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); b.Freeze(); return b; }

    string actualEncoder="";
    bool booted, viewReady;
    internal void StartInTray()
    {
        new WindowInteropHelper(this).EnsureHandle();
        booted=true;
        needReload=true;
        ShowState();
        ListenForGames();
    }
    public MainWindow(bool trayOnly=false)
    {
        SourceInitialized += HandleCreated;
        Closing += ClosingApp;
        if(!trayOnly)CreateView();
        InitUpdates();
    }
    // Al arrancar con Windows solo hacen falta el HWND de mensajes, la bandeja y los eventos de juego.
    void CreateView()
    {
        if(viewReady)return;
        InitializeComponent();
        InitGallery();
        viewReady=true;
        UpdateBadge();
        UpdatesButton.IsEnabled=!checkingRelease;
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-36);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-36);
        Loaded += async (_,_) => {
            if(booted)return;
            booted=true;
            if(Paths.Probe!=null) prefs=prefs with {OnlyListed=true, Included=[],Excluded=[]};
            ShowState();
            if(Paths.Probe==null) ListenForGames();
            await RefreshClips();
#if QA
            if(Paths.Probe!=null) await TestUi();
#endif
        };
        Activated+=(_,_)=>{
            if (WindowState==WindowState.Minimized || !Library.IsVisible) return;
            UpdateStats();
            if(needReload && !gallerySuspended) _=RefreshClips();
        };
        StateChanged+=(_,_)=>{
            Outside.CornerRadius=WindowState==WindowState.Maximized?new CornerRadius(0):new CornerRadius(9);
            MaxButton.Content=WindowState==WindowState.Maximized?"\uE923":"\uE922";
            if(WindowState==WindowState.Minimized)
            {
                StopPeek();
                SuspendEditor();
                searchDelay.Stop();
                gallerySuspended=true;
                needReload=true;
                loadImages?.Cancel();
                Gallery.Children.Clear();
                if (tray.Visible) Hide();
            }
            else if(gallerySuspended)
            {
                gallerySuspended=false;
                ResumeEditor();
                if (needReload && Library.IsVisible) _=RefreshClips();
            }
        };
        timer.Tick+=(_,_)=>HideToast();
        InitPlayer();
    }

    void HandleCreated(object? sender, EventArgs e)
    {
        Native.Rounded(this);
        hwnd=new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd).AddHook(OnMessage);
        if (Paths.Probe!=null && !File.Exists(Path.Combine(Paths.Root,"probar-bandeja"))) return;
        tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!;
        tray.Text="Racha";
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("Abrir Racha",null,(_,_)=>RestoreApp());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(trayAction);
        menu.Items.Add(trayStop);
        menu.Items.Add(trayPause);
        trayPause.Click+=PauseDetection;
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Salir",null,(_,_)=>Close());
        trayAction.Click+=(_,_)=>{ if(IsEnabled) PrimaryClick(this,new RoutedEventArgs()); };
        trayStop.Click+=(_,_)=>StopClick(this,new RoutedEventArgs());
        tray.ContextMenuStrip=menu;
        tray.MouseClick+=(_,a)=>{if (a.Button==Forms.MouseButtons.Left) RestoreApp();};
        tray.BalloonTipClicked+=(_,_)=>RestoreApp();
        tray.Visible=true;
    }
    IntPtr OnMessage(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled)
    {
        if(msg==0x24 && WindowBounds.Constrain(h,lp))handled=true;
        if(msg==0x312 && (int)wp==725 && shortcut) {handled=true; SaveNow();}
        if(msg==Native.Restore) {handled=true; RestoreApp();}
        return IntPtr.Zero;
    }
    void RestoreApp()
    {
        if(!viewReady){
            CreateView();
            var area=SystemParameters.WorkArea;
            Left=area.Left+(area.Width-Width)/2;
            Top=area.Top+(area.Height-Height)/2;
            ShowState();
        }
        ShowInTaskbar=true;
        Show();
        if (WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
        Activate();
        if (needReload && Library.IsVisible) _=RefreshClips();
    }
    void DragBar(object sender, MouseButtonEventArgs e)
    {
        if(e.ClickCount==2) Maximize(this,new RoutedEventArgs());
        else if(e.LeftButton==MouseButtonState.Pressed) DragMove();
    }
    void Minimize(object sender, RoutedEventArgs e) => WindowState=WindowState.Minimized;
    void Maximize(object sender, RoutedEventArgs e) => WindowState=WindowState==WindowState.Maximized ? WindowState.Normal:WindowState.Maximized;
    void Exit(object sender, RoutedEventArgs e) => Close();
    void Dismiss(object sender,MouseButtonEventArgs e) => HideToast();
    void HideToast() {timer.Stop(); if(viewReady)Toast.Visibility=Visibility.Collapsed;}
    void Notify(string msg, bool warning=false)
    {
        if (Paths.Probe!=null) File.AppendAllText(Path.Combine(Paths.Root,"notices.txt"),msg+Environment.NewLine);
        if(tray.Visible && (!IsActive || !IsVisible))
            tray.ShowBalloonTip(2200,"Racha",msg,warning?Forms.ToolTipIcon.Warning:Forms.ToolTipIcon.None);
        if(!viewReady || !IsVisible)return;
        ToastLabel.Text=msg;
        ToastLabel.Foreground=BrushOf(warning?"#FFB99E":"#E9E4FF");
        Toast.Visibility=Visibility.Visible;
        timer.Stop();
        timer.Interval=TimeSpan.FromSeconds(warning?9:4);
        timer.Start();
    }

    void ShowState()
    {
        bool on=state!=Phase.Off;
        bool ready=state is Phase.Ready or Phase.Saving;
        var active=session??prefs;
        bool watch=Auto&&!paused;
        string title=state switch
        { Phase.Starting=>"Iniciando captura…",Phase.Ready or Phase.Saving=>closedGame?"Última jugada disponible":suspended?"Juego en pausa":"Capturando",Phase.Stopping=>"Deteniendo…",_=>watch?"Esperando un juego":Auto?"Detección en pausa":"Captura manual" };
        string action=state switch { Phase.Saving=>"Guardando…", Phase.Starting=>"Preparando…",Phase.Ready=>"Guardar clip",Phase.Stopping=>"Deteniendo…",_=>watch?"Añadir juego":Auto?"Reanudar":"Grabar ahora" };
        if (tray.Visible)
        {
            string brief=ready && !suspended && !closedGame?$"Racha · {active.Label} · {prefs.LengthText()} · {KeyLabel}":"Racha · "+title;
            tray.Text=brief[..Math.Min(brief.Length,62)];
            trayAction.Text=action;
            trayAction.Enabled=state is Phase.Off or Phase.Ready;
            trayAction.Visible=on||!Auto;
            trayStop.Visible=ready&&!Auto;
            trayPause.Visible=Auto;
            trayPause.Text=paused?"Reanudar detección":"Pausar detección";
        }
        if(!viewReady)return;
        SyncMixer();
        StateLED.Fill=BrushOf(ready && !closedGame && !suspended?"#54D6B0":on?"#FADA91":watch?"#B89BFF":"#969DA9");
        StateTitle.Text=title;
        string sound=active.SystemAudio?"Sistema":active.GameAudio?"Juego":active.Mic?"Micrófono":"Sin audio";
        if ((active.GameAudio||active.SystemAudio)&&active.Mic) sound+=" + mic.";
        string media=active.BufferLabel;
        SourceInfo.Text=Auto && !on
            ? $"{(prefs.OnlyListed?"Solo mi lista":"Detección automática")}  ·  {prefs.Fps} FPS  ·  {sound}  ·  {media}"
            : $"{active.Label}  ·  {active.Width} × {active.Height}  ·  {active.Fps} FPS  ·  {sound}";
        if(suspended&&ready)SourceInfo.Text="Vuelve al juego para continuar. Puedes guardar lo que ya pasó.";
        if(closedGame&&ready)SourceInfo.Text="Tienes 15 segundos tras cerrar el juego para guardar el clip.";
        SourceInfo.ToolTip=SourceInfo.Text;
        KeyInfo.Text=KeyLabel;
        KeyInfo.ToolTip=KeyLabel;
        LengthInfo.Text=prefs.LengthText();
        ActionGlyph.Text=on?"\uE74E":watch?"\uE710":Auto?"\uE768":"\uE7C8";
        ActionLabel.Text=action;
        ActionButton.IsEnabled=state is Phase.Off or Phase.Ready;
        StopButton.Visibility=ready||(!on&&watch)?Visibility.Visible:Visibility.Collapsed;
        StopButton.Content=Auto?"\uE769":"\uE71A";
        StopButton.ToolTip=Auto?"Pausar detección y vaciar el búfer":"Detener la captura y vaciar el búfer";
        OptionsButton.IsEnabled=state is Phase.Off or Phase.Ready;
        UpdateEmpty();
        if(state==Phase.Ready && needReload && CanLoadImages && !settingsOpen && !gallerySuspended)_=RefreshClips();
        UpdateStats();
    }

    void UpdateStats()
    {
        bool ready=state is Phase.Ready or Phase.Saving;
        string elapsed=ready ? $"   ·   Búfer {Time(Math.Min(prefs.Seconds, capturedTime.Elapsed.TotalSeconds))}" : "";
        Hardware.Text=$"{(ready?actualEncoder:prefs.FormatName())}   ·   CQ {prefs.Cq}   ·   {prefs.BufferLabel}" + (ready? $"   ·   {method}{elapsed}{memoryText}" : "   ·   Solo local");
        Hardware.ToolTip=Hardware.Text;
    }

    async void OpenSettings(object sender,RoutedEventArgs e)=>await ShowSettings(0);

    async Task ShowSettings(int tab)
    {
        if(settingsOpen || exiting || state is Phase.Stopping or Phase.Starting)return;
        settingsOpen=true;
        scan.Stop();
        try {
            var settings=new Settings(prefs,tab,session!=null){Owner=this};
            if(settings.ShowDialog()==true)
            {
                await StopAsync();
                if(exiting)return;
                bool reset=prefs.Mode!=settings.Result.Mode;
                prefs=settings.Result;
                if(reset)paused=false;
                page=0;
                attempts=0;nextAttempt=0;
                HideToast();
                ShowState();
                await RefreshClips();
            }
        }
        finally {settingsOpen=false;Schedule(true,320);}
    }

    async void PrimaryClick(object sender,RoutedEventArgs e)
    {
        if (state==Phase.Ready) SaveNow();
        else if(state==Phase.Off && !exiting && !settingsOpen) {
            if(!Auto)_=StartCapture();
            else if(paused)PauseDetection(this,e);
            else await ShowSettings(2);
        }
    }

    async Task StartCapture(Source? automatic=null)
    {
        HideToast();
        if(exiting || state!=Phase.Off || (Auto && automatic==null))return;
        StopPeek();
        if(viewReady)CancelStrip();
        if(!imageTask.IsCompleted){loadImages?.Cancel();needReload=true;}
        if(!IsActive)SuspendEditor();
        target=automatic;
        closedGame=false;
        state=Phase.Starting;
        engineError=false;
        memoryText="";
        ShowState();
        done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string errorDetail="";
        try
        {
            Source? current=automatic??Source.Match(prefs.Mode=="monitor"?Source.Screens():Source.Windows(),prefs.Target);
            if(current==null) throw new Exception("No encuentro la fuente elegida. Ábrela, comprueba que no esté minimizada y vuelve a seleccionarla en Ajustes.");
            session=prefs.Session(current);
            ShowState();
            if(!File.Exists(Paths.Engine))throw new FileNotFoundException("Falta el motor. Mantén juntos los archivos de la carpeta Racha.");
            Directory.CreateDirectory(prefs.Folder);
            if(current.Handle!=0) {
                Native.GetWindowThreadProcessId(current.Handle,out var livePid);
                if(livePid!=current.Pid) throw new Exception("El juego cambió de ventana al iniciar la captura.");
            }
            RegisterShortcut();
            var enc=new UTF8Encoding(false);
            var psi=new ProcessStartInfo(Paths.Engine){
                UseShellExecute=false, CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(Paths.Engine)!,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=enc,StandardInputEncoding=enc,StandardErrorEncoding=enc
            };
            psi.ArgumentList.Add("-");
            if(current.Handle!=IntPtr.Zero) psi.ArgumentList.Add(current.Handle.ToInt64().ToString());
            engine=Process.Start(psi) ?? throw new Exception("No se pudo iniciar el motor.");
            engine.StandardInput.AutoFlush=true;
            var stderr=engine.StandardError.ReadToEndAsync();
            engine.StandardInput.WriteLine(JsonSerializer.Serialize(session));
            while(await engine.StandardOutput.ReadLineAsync() is string line)
            {
                if (!line.StartsWith("CLIP|")) continue;
                string[] fields=line.Split('|',3);
                if (fields.Length!=3) continue;
                var val=fields[2];
                switch(fields[1])
                {
                    case "READY":
                        if (state==Phase.Stopping) break;
                        actualEncoder=val.Split('·').ElementAtOrDefault(1)?.Trim()??prefs.FormatName();
                        capturedTime.Restart();
                        state=Phase.Ready;
                        attempts=0;
                        nextAttempt=0;
                        if(!shortcut) Notify("No hay atajos libres. Elige otra tecla en Ajustes o guarda desde la bandeja.",true);
                        else if(assignedKey!=prefs.HotkeyText()) Notify($"{prefs.HotkeyText()} está en uso. Para esta partida, pulsa {assignedKey} para guardar.",true);
                        else if(Auto) Notify($"Capturando {session.Label} · {KeyLabel} guarda los últimos {prefs.LengthText()}.");
                        method=val.Split('·')[0].Trim();
                        ShowState();
                        break;
                    case "SAVED":
                        if (state!=Phase.Stopping) state=Phase.Ready;
                        ShowState();
                        if(await TrackClip(val,session.Mode=="monitor"?"Pantalla":session.Label,true))
                            Notify("Clip guardado. Ya está en tu biblioteca.");
                        Chime.Play(session.ChimeVolume);
                        if(session.LimitGiB>0)StartCleanup(session,val);
                        page=0;
                        if (viewReady && Library.IsVisible && IsActive && WindowState!=WindowState.Minimized) _=RefreshClips();
                        else needReload=true;
                        break;
                    case "ERROR":
                        engineError=true;
                        errorDetail=val;
                        Notify(val,true);
                        break;
                    case "CLOSED":
                        capturedTime.Stop();
                        closedGame=true;
                        ShowState();
                        Notify(val);
                        Schedule(true,350);
                        break;
                    case "VISIBILITY":
                        suspended=val=="0";
                        if(suspended)capturedTime.Stop(); else if(!closedGame)capturedTime.Start();
                        ShowState();
                        break;
                    case "WARN":
                        if(state==Phase.Saving && (val.Contains("guardado") || val.Contains("escribir") || val.Contains("reanudar") || val.Contains("guardar") || val.Contains("Aún no"))) {state=Phase.Ready; ShowState();}
                        Notify(val,true);
                        break;
                    case "STATS":
                        if(int.TryParse(val,out int mib)) memoryText="   ·   Motor "+Prefs.Size(mib*1048576d);
                        if(IsVisible && IsActive && WindowState!=WindowState.Minimized) UpdateStats();
                        break;
                }
            }
            await engine.WaitForExitAsync();
            string errs=await stderr;
            if(state!=Phase.Stopping && !engineError && !closedGame) Notify("La captura se ha detenido. Comprueba la fuente.",true);
            if(engine.ExitCode!=0)
            {
                try { File.WriteAllText(Path.Combine(Paths.Root,"motor.log"),$"{engine.ExitCode}\n{errorDetail}\n{errs}"); } catch { }
            }
        }
        catch(Exception ex) { Notify(ex.Message,true); }
        finally
        {
            if(shortcut) Native.UnregisterHotKey(hwnd,725);
            shortcut=false;
            assignedKey=null;
            try { engine?.StandardInput.Close(); } catch {}
            engine?.Dispose();
            engine=null;
            bool expected=state==Phase.Stopping || closedGame;
            closedGame=false;
            suspended=false;
            capturedTime.Reset();
            target=null;
            session=null;
            state=Phase.Off;
            ShowState();
            done?.TrySetResult();
            SessionEnded(expected);
            if(!exiting && IsActive && !settingsOpen && IsVisible){
                if(needReload && Library.IsVisible)_=RefreshClips();
                else if(editorPath!=null && !sleeping)LoadStrip();
            }
        }
    }

    void SaveNow()
    {
        if(state!=Phase.Ready || engine==null) return;
        if(capturedTime.ElapsedMilliseconds<800 && !closedGame){ Notify("El búfer se está llenando. Vuelve a pulsar en un segundo."); return; }
        try { engine.StandardInput.WriteLine("SAVE"); state=Phase.Saving; ShowState(); }
        catch(Exception ex){Notify(ex.Message,true);}
    }
    async void StopClick(object sender,RoutedEventArgs e) { if(Auto) PauseDetection(sender,e);else await StopAsync(); }
    async Task StopAsync()
    {
        if (state==Phase.Off || engine==null || done==null) return;
        if(state!=Phase.Stopping)
        {
            state=Phase.Stopping; ShowState();
            try {engine.StandardInput.WriteLine("STOP"); engine.StandardInput.Close();} catch {}
        }
        await done.Task;
    }

    async void ClosingApp(object? sender,CancelEventArgs e)
    {
        if (permitExit) return;
        e.Cancel=true;
        if (exiting) return;
        if(editorPath!=null)SavePlayback();
        exiting=true;
        StopPeek();
        searchDelay.Stop();
        StopWatching();
        StopUpdates();
        loadImages?.Cancel();
        if (editorPath!=null) CloseVideo();
        if (trimming!=null) try {await trimming;} catch {}
        await imageTask;
        if(cleanup!=null)try{await cleanup;}catch{}
        await StopAsync();
        timer.Stop();
        tray.Visible=false;
        tray.ContextMenuStrip?.Dispose();
        tray.Dispose();
        permitExit=true;
        _=Dispatcher.BeginInvoke(Close);
    }
    void FolderClick(object sender, RoutedEventArgs e)
    {
        try {
            Directory.CreateDirectory(prefs.Folder);
            Process.Start(new ProcessStartInfo(prefs.Folder){ UseShellExecute=true });
        } catch(Exception ex){Notify(ex.Message,true);}
    }
    void Reveal(object sender,RoutedEventArgs e)
    {
        if (editorPath==null) return;
        try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"), "/select,\""+editorPath+"\""){UseShellExecute=false}); }
        catch(Exception ex){Notify(ex.Message,true);}
    }
}
