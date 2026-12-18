namespace Racha;
public partial class MainWindow
{
    internal async void TrayProbe()
    {
        prefs=prefs with {Mode="auto",OnlyListed=true,Included=[],Excluded=[]};
        StartInTray();
        await Task.Delay(1800);
        using var proc=Process.GetCurrentProcess();
        var start=proc.TotalProcessorTime;
        var clock=Stopwatch.StartNew();
        await Task.Delay(8500);
        proc.Refresh();
        File.WriteAllText(Path.Combine(Paths.Root,"bandeja.txt"),$"Idle CPU {(proc.TotalProcessorTime-start).TotalSeconds*100/clock.Elapsed.TotalSeconds/Environment.ProcessorCount:0.000}% UI {proc.WorkingSet64/1048576} MiB visible={IsVisible} capture={engine!=null} tray={tray.Visible} hooks={focusHook!=0&&shownHook!=0}");
        Close();
    }
    static void Picture(Window w,string file)
    {
        w.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(w);
        var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output=File.Create(Path.Combine(Paths.Root,file+".png")); png.Save(output);
    }
    async Task TestUi()
    {
        try {
            await Task.Delay(350);
            await imageTask;
            Picture(this,"biblioteca");
            var set=new Settings(prefs with {Seconds=1200}){Owner=this,ShowActivated=false};
            set.Show();
            await Task.Delay(350);
            Picture(set,"ajustes");
            set.SwitchPage(1);
            set.AspectBox.SelectedIndex=2;
            set.CodecBox.SelectedIndex=2;
            set.HeightBox.SelectedIndex=4;
            set.QualityBox.SelectedIndex=1;
            set.PresetBox.SelectedIndex=1;
            await Task.Delay(150);
            Picture(set,"video");
            set.SwitchPage(2);
            await Task.Delay(150);
            set.WindowBox.SelectedIndex=-1;
            Picture(set,"juegos");
            set.SwitchPage(0);
            if(set.DurationBox.Items.Count!=40)throw new Exception("Faltan duraciones.");
            for(int i=0;i<40;i++){
                set.DurationBox.SelectedIndex=i;
                if(set.Result.Seconds!=(i+1)*30)throw new Exception("Duración equivocada");
            }
            set.Result.Save();
            if(Prefs.Load().Seconds!=1200)throw new Exception("No persiste el ajuste de 20 minutos.");
            set.Close();
            if(tray.Visible) {
                WindowState=WindowState.Minimized;
                await Task.Delay(350);
                if(IsVisible)throw new Exception("No se ocultó la ventana");
                Show();
                WindowState=WindowState.Normal;
                await Task.Delay(300);
                if(!IsVisible)throw new Exception("No se restauró la ventana");
            }
            if(File.Exists(Path.Combine(Paths.Root,"test-sierra")))
            {
                string exe=File.ReadAllText(Path.Combine(Paths.Root,"test-sierra")).Trim();
                if (Path.GetFileName(exe)!="Sierra.exe" || !File.Exists(exe))throw new Exception("Falta la aplicación sintética.");
                prefs=set.Result with {Mode="auto",OnlyListed=true, Included=[exe], Excluded=[],SystemAudio=false, Mic=false, GameAudio=true,
                   Seconds=30,BufferMode=2,Modifiers=ModifierKeys.Control|ModifierKeys.Shift,Hotkey=Key.F11};
                ShowState();
                ListenForGames();
                await Task.Delay(1350);
                if(engine!=null)throw new Exception("El motor arrancó sin juego.");
                File.WriteAllText(Path.Combine(Paths.Root,"listo.txt"),"Esperando un juego");
                for(int n=0;n<250&&state!=Phase.Ready;n++)await Task.Delay(100);
                if(state!=Phase.Ready || engine==null)throw new Exception("Inicio fallido");
                WindowState=WindowState.Minimized;
                await Task.Delay(350);
                using var proc=Process.GetCurrentProcess();
                var cpu=engine.TotalProcessorTime;
                var uicpu=proc.TotalProcessorTime;
                var sw=Stopwatch.StartNew();
                await Task.Delay(32400);
                engine.Refresh();proc.Refresh();
                var seconds=sw.Elapsed.TotalSeconds;
                File.WriteAllText(Path.Combine(Paths.Root,"metrics.txt"),$"Engine cpu {(engine.TotalProcessorTime-cpu).TotalSeconds*100/seconds/Environment.ProcessorCount:0.00}% UIcpu {(proc.TotalProcessorTime-uicpu).TotalSeconds*100/seconds/Environment.ProcessorCount:0.00}% Engine {engine.WorkingSet64/1048576} MiB UI {proc.WorkingSet64/1048576} MiB {seconds} s");
                Native.PostMessage(hwnd,0x312,725,0);
                await Task.Delay(500);
                for(int n=0;n<180&&state==Phase.Saving;n++) await Task.Delay(100);
                WindowState=WindowState.Normal;
                await Task.Delay(450);
                UpdateStats();
                Picture(this,"activa");
                for(int i=0;i<200 && !closedGame;i++)await Task.Delay(100);
                if(!closedGame)throw new Exception("No detectó el cierre del juego.");
                File.AppendAllText(Path.Combine(Paths.Root,"metrics.txt")," | cierre detectado");
                Native.PostMessage(hwnd,0x312,725,0);
                for(int i=0;i<180 && state!=Phase.Off;i++)await Task.Delay(100);
                if(state!=Phase.Off)throw new Exception("El motor no se detuvo.");
                await Task.Delay(900);
                if(engine!=null)throw new Exception("Motor reactivado sin juego.");
                await RefreshClips();
                await imageTask;
            }
            if(pageFiles.Count>0)
            {
                await Edit(pageFiles[0]);
                Player.IsMuted=true;
                await Task.Delay(1100);
                if(playable)SwitchPlayback();
                await Task.Delay(650);Pause();
                File.WriteAllText(Path.Combine(Paths.Root,"play.txt"),"Abierto "+playable+" · posición "+Player.Position.TotalSeconds);
                TimeBar.SetLeft(.26*TimeBar.Total);
                TimeBar.SetRight(.85*TimeBar.Total);
                SetLabels();
                Picture(this,"editor");
                TrimClick(this,new RoutedEventArgs());
                while(trimming!=null)await Task.Delay(100);
                await imageTask;
                Picture(this,"recorte");
            }
            File.WriteAllText(Path.Combine(Paths.Root,"ok.txt"),"ok");
        } catch(Exception ex){File.WriteAllText(Path.Combine(Paths.Root,"fail.txt"),ex.ToString());}
        Close();
    }
}
