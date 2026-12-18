namespace Racha;
public partial class MainWindow
{
    string? editorPath;
    bool playing, playable;
    Task? trimming;
    readonly DispatcherTimer clock=new(){ Interval=TimeSpan.FromMilliseconds(40) };
    readonly DispatcherTimer scrub=new(){ Interval=TimeSpan.FromMilliseconds(55) };
    static string Time(double s,bool precise=false)
    {
        var t=TimeSpan.FromSeconds(Math.Max(0,s));
        return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}"+(precise?$".{t.Milliseconds/10:00}":"");
    }
    void InitPlayer()
    {
        VolumeControl.ValueChanged+=(_,_)=>{
            Player.Volume=VolumeControl.Value;
            Player.IsMuted=Player.Volume==0;
            MuteButton.Content=Player.IsMuted?"\uE74F":"\uE995";
        };
        clock.Tick+=(_,_)=>{
            if(!playing)return;
            var pos=Player.Position.TotalSeconds;
            if(pos>=TimeBar.Right-.012){ Pause(); TimeBar.SetHead(TimeBar.Right); }
            else TimeBar.SetHead(pos);
            SetLabels();
        };
        TimeBar.Seek+=pos=>{
            Pause();
            if(!scrub.IsEnabled) scrub.Start();
            SetLabels();
        };
        scrub.Tick+=(_,_)=>{scrub.Stop(); if(playable) Player.Position=TimeSpan.FromSeconds(Math.Min(TimeBar.Head,Math.Max(TimeBar.Total-.035,0)));};
        Player.Click+=(_,_)=>SwitchPlayback();
        Player.Opened+=(_,_)=>{
            playable=true;
            Loading.Visibility=Visibility.Collapsed;
            Player.Visibility=Visibility.Visible;
            PlayButton.IsEnabled=true;
            MuteButton.IsEnabled=true;
        };
        Player.Ended+=(_,_)=>{Pause(); TimeBar.SetHead(TimeBar.Right);SetLabels();};
        Player.Failed+=msg=>{
            playable=false; Pause();
            Player.Visibility=Visibility.Hidden;
            Loading.Text="No se pudo reproducir el vídeo. Puedes recortarlo por tiempo.";
            Loading.Visibility=Visibility.Visible;
            Notify(msg,true);
        };
    }
    async Task Edit(FileInfo f)
    {
        if(editorPath!=null || exiting || actionPending || openingClip)return;
        openingClip=true;
        try
        {
            if(!durations.TryGetValue(CacheName(f),out double len))len=await MediaTools.DurationAsync(f.FullName);
            if(exiting || editorPath!=null) return;
            HideToast();
            editorPath=f.FullName;
            currentFile=f;
            UpdateClipTitle(f);
            if(!imageTask.IsCompleted){loadImages?.Cancel();needReload=true;}
            Library.Visibility=Visibility.Collapsed;
            Editor.Visibility=Visibility.Visible;
            OptionsButton.Visibility=Visibility.Hidden;
            Loading.Text="Abriendo clip…";
            Loading.Visibility=Visibility.Visible;
            Player.Visibility=Visibility.Hidden;
            PlayButton.IsEnabled=MuteButton.IsEnabled=playable=false;
            TimeBar.Init(len);
            SetLabels();
            Player.Open(f.FullName);
        }
        catch(Exception ex){Notify(ex.Message,true);}
        finally{openingClip=false;}
    }
    void CloseVideo()
    {
        Pause(); scrub.Stop(); Player.Close();
        playable=false;
        editorPath=null;currentFile=null;
        Editor.Visibility=Visibility.Collapsed;
        Library.Visibility=Visibility.Visible;
        OptionsButton.Visibility=Visibility.Visible;
    }
    async void Back(object sender,RoutedEventArgs e)
    {
        if(trimming!=null)return;
        CloseVideo();
        if (needReload) await RefreshClips();
    }
    void SetLabels()
    {
        var t=TimeBar;
        StartLabel.Text=Time(t.Left,true);
        EndLabel.Text=Time(t.Right,true);
        ClockLabel.Text=Time(t.Head,true)+" / "+Time(t.Total,true);
        SelectionInfo.Text=Time(t.Right-t.Left,true)+" seleccionados";
        TrimButton.IsEnabled=(t.Left>.001 || t.Right<t.Total-.001) && trimming==null;
        TrimButton.ToolTip=TrimButton.IsEnabled?"Crear otra copia sin recomprimir":"Arrastra los extremos verdes para elegir un fragmento";
    }
    void TogglePlay(object sender,RoutedEventArgs e)=>SwitchPlayback();
    void SwitchPlayback()
    {
        if(!playable || trimming!=null)return;
        if(playing){ Pause();return; }
        scrub.Stop();
        if(TimeBar.Head>=TimeBar.Right-.03 || TimeBar.Head<TimeBar.Left) TimeBar.SetHead(TimeBar.Left);
        Player.Position=TimeSpan.FromSeconds(TimeBar.Head);
        playing=true;
        PlayButton.Content="\uE769";
        Player.Play();
        clock.Start();
    }
    void Pause()
    {
        playing=false;
        clock.Stop();
        Player.Pause();
        PlayButton.Content="\uE768";
    }
    void ToggleSound(object sender,RoutedEventArgs e)
    {
        Player.IsMuted=!Player.IsMuted;
        MuteButton.Content=Player.IsMuted?"\uE74F":"\uE995";
    }
    void SetStart(object sender,RoutedEventArgs e){TimeBar.SetLeft(TimeBar.Head);SetLabels();}
    void SetEnd(object sender,RoutedEventArgs e){TimeBar.SetRight(TimeBar.Head);SetLabels();}
    void ResetRange(object sender,RoutedEventArgs e){TimeBar.SetLeft(0);TimeBar.SetRight(TimeBar.Total);SetLabels();}
    void KeyDownMain(object sender,KeyEventArgs e)
    {
        if(editorPath==null){ if(e.Key==Key.F5) RefreshClick(this,e); return; }
        if(trimming!=null || actionPending)return;
        switch(e.Key)
        {
            case Key.Delete: if(!e.IsRepeat)DeleteEditor(this,e);break;
            case Key.Space: SwitchPlayback();break;
            case Key.I:SetStart(this,e);break;
            case Key.O:SetEnd(this,e);break;
            case Key.Escape:Back(this,e);break;
            case Key.Left:case Key.Right:
                Pause();
                scrub.Stop();
                double step=(Keyboard.Modifiers & ModifierKeys.Shift)!=0?5:.1;
                TimeBar.SetHead(TimeBar.Head+step*(e.Key==Key.Left?-1:1));
                if(playable)Player.Position=TimeSpan.FromSeconds(TimeBar.Head);
                SetLabels();break;
            default:return;
        }
        e.Handled=true;
    }
    async void TrimClick(object sender,RoutedEventArgs e)
    {
        if(editorPath==null || trimming!=null || !TrimButton.IsEnabled)return;
        Pause();
        Editor.IsEnabled=false;
        TrimLabel.Text="Guardando…";
        try
        {
            var game=ClipLibrary.Game(currentFile!);
            var job=MediaTools.TrimAsync(editorPath,TimeBar.Left,TimeBar.Right,CancellationToken.None);
            trimming=job;
            var saved=await job;
            bool labeled=await TrackClip(saved,game,false);
            if(exiting)return;
            CloseVideo();
            page=0;
            await RefreshClips();
            if(labeled)Notify("Recorte guardado. Conservas el clip original.");
        }
        catch(Exception ex){Notify("No se pudo guardar el recorte. "+ex.Message,true);}
        finally{ Editor.IsEnabled=true; TrimLabel.Text="Guardar recorte"; trimming=null; }
    }
}
