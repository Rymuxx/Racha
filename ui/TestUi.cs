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
        if(File.Exists(Path.Combine(Paths.Root,"restaurar"))){
            RestoreApp();
            Left=-20000;
            await Task.Delay(420);
            if(!viewReady || !Library.IsVisible || StateTitle.Text.Length==0)File.WriteAllText(Path.Combine(Paths.Root,"fail.txt"),"No se pudo restaurar.");
            else Picture(this,"restaurada");
        }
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
    [DllImport("user32.dll")]static extern bool GetWindowRect(nint h,out Native.Rect r);
    void CheckPreview(string label)
    {
        if(!playable || Player.Handle==0 || !GetWindowRect(Player.Handle,out var native))throw new Exception("No hay reproductor.");
        var origin=Player.PointToScreen(new Point(0,0));var edge=Player.PointToScreen(new Point(Player.ActualWidth,Player.ActualHeight));
        var b=TrimButton.PointToScreen(new Point(TrimButton.ActualWidth,TrimButton.ActualHeight));
        File.AppendAllText(Path.Combine(Paths.Root,"medidas.txt"),$"{label} área {origin} a {edge}, ventana interna {native.left},{native.top} a {native.right},{native.bottom}, recorte {b}\\n".Replace("\\n",Environment.NewLine));
        if(Math.Abs(native.left+native.right-edge.X-origin.X)>4 || Math.Abs(native.top+native.bottom-edge.Y-origin.Y)>4) throw new Exception("Vídeo descentrado.");
        if(WindowState==WindowState.Maximized){
            var bounds=Forms.Screen.FromHandle(hwnd).WorkingArea;
            if(b.Y>bounds.Bottom || b.X>bounds.Right)throw new Exception("El recorte está fuera del área de trabajo.");
        }
    }
    async Task TestUi()
    {
        try {
            await Task.Delay(350);
            await imageTask;
            if(File.Exists(Path.Combine(Paths.Root,"solo-lectura"))){
                if(libraryFiles.Count==0)throw new IOException("No hay clips para la prueba.");
                foreach(var entry in libraryFiles){
                    var f=entry.File;
                    if(!File.Exists(Path.Combine(Paths.Cache,CacheName(f))))throw new IOException("Falta miniatura.");
                    await Edit(f);
                    Player.IsMuted=true;
                    for(int i=0;i<60 && !playable;i++)await Task.Delay(100);
                    if(!playable)throw new IOException("Fallo al abrir.");
                    SwitchPlayback();await Task.Delay(950);Pause();
                    if(Player.Position.TotalSeconds<=0)throw new IOException("No avanzó el vídeo.");
                    CheckPreview("Lectura");
                    File.AppendAllText(Path.Combine(Paths.Root,"play.txt"),$"Vista verificada, duración {TimeBar.Total:0.00} s, posición {Player.Position.TotalSeconds:0.00} s.\\n".Replace("\\n",Environment.NewLine));
                    CloseVideo();
                }
                File.WriteAllText(Path.Combine(Paths.Root,"ok.txt"),$"{libraryFiles.Count} originales y miniaturas verificados. Duración {prefs.Seconds} s. Tecla {prefs.HotkeyText()}. CQ {prefs.Cq}.");
                Close();return;
            }
            if(File.Exists(Path.Combine(Paths.Root,"portada"))){
                // La imagen de documentación no incluye espacio libre de la unidad del desarrollador.
                freeSpace=null;DrawGallery();await imageTask;
                Width=1280;Height=614;await Task.Delay(180);
                Picture(this,"biblioteca");
                Go(1);await imageTask;await Task.Delay(210);Picture(this,"mis-clips");
                Close();return;
            }
            Picture(this,"biblioteca");
            bool extended=File.Exists(Path.Combine(Paths.Root,"ampliada"));
            if(extended){
                var audio=new AudioOptions(prefs){Owner=this,ShowActivated=false};
                audio.Show();await Task.Delay(150);Picture(audio,"audio");audio.Close();
                var updates=CreateUpdatesWindow();
                updates.ShowActivated=false;updates.Show();await Task.Delay(130);Picture(updates,"actualizar");updates.Close();
                if(libraryFiles.Count<2)throw new Exception("Faltan clips de prueba.");
                // La biblioteca activa debe resolver también una miniatura dañada
                // si el juego sigue abierto. Solo se modifica la caché aislada de QA.
                var jpg=Path.Combine(Paths.Cache,CacheName(libraryFiles[0].File));
                photos.Clear();
                File.WriteAllBytes(jpg,[0,1,2]);
                state=Phase.Ready;
                try{
                    Go(1);await imageTask;
                    if(new FileInfo(jpg).Length<100)throw new IOException("No se recuperó la miniatura.");
                }finally{state=Phase.Off;}
                ChangeFavorite(libraryFiles[0].File);
                Go(2);
                if(pageFiles.Count!=1 || !Marks.Get(pageFiles[0]).Favorite)throw new Exception("Error en favoritos.");
                ChangeFavorite(pageFiles[0]);
                await Task.Delay(210);Picture(this,"favoritos");
                Go(1);
                Search.Text="prueba-sin-coincidencias-34";
                await Task.Delay(280);
                if(pageFiles.Count!=0 || !Empty.IsVisible)throw new Exception("Error en el buscador.");
                Search.Clear();await Task.Delay(280);
                Width=790;Height=495;await Task.Delay(200);Picture(this,"lista-compacta");
                Width=1248;Height=820;await Task.Delay(200);
                if(File.Exists(Path.Combine(Paths.Root,"papelera"))){
                var victim=Path.Combine(Paths.DefaultFolder,"papelera-test-"+Guid.NewGuid().ToString("N")+".mp4");
                File.WriteAllBytes(victim,new byte[2048]);
                var info=new FileInfo(victim);
                await Trash.One(info,Paths.DefaultFolder);
                if(File.Exists(victim))throw new Exception("Error de papelera.");
                }
                ClipOrder.SelectedIndex=3;
                if(pageFiles[0].Length!=libraryFiles.Max(f=>f.File.Length))throw new Exception("Error de orden.");
                ClipOrder.SelectedIndex=5;
                await imageTask;Picture(this,"fecha");
                GameFilter.SelectedIndex=1;
                if(pageFiles.Select(ClipLibrary.Game).Distinct().Count()!=1)throw new Exception("Filtro incorrecto.");
                GameFilter.SelectedIndex=0;
                ClipOrder.SelectedIndex=0;
                await imageTask;
            }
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
            set.SwitchPage(3);
            await Task.Delay(180);Picture(set,"espacio");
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
                if(MixerButton.Visibility!=Visibility.Visible)throw new Exception("Falta el mezclador de sesión.");
                OpenMixer(this,new RoutedEventArgs());
                if(liveMixer==null)throw new Exception("No se abrió el mezclador.");
                liveMixer.Left=-20000;
                await Task.Delay(180);
                Picture(liveMixer,"mezcla-en-directo");
                liveMixer.Close();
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
                for(int i=0;i<60&&!playable;i++)await Task.Delay(100);
                if(playable)SwitchPlayback();
                await Task.Delay(650);Pause();
                File.WriteAllText(Path.Combine(Paths.Root,"play.txt"),"Abierto "+playable+" · posición "+Player.Position.TotalSeconds);
                TimeBar.SetLeft(.26*TimeBar.Total);
                TimeBar.SetRight(.85*TimeBar.Total);
                SetLabels();
                Picture(this,"editor");
                if(extended){
                    CheckPreview("Normal");
                    if(Player.AudioCount>1){
                        AudioTracks.SelectedIndex=1;await Task.Delay(120);
                        if(listenTrack!=1)throw new Exception("No cambió la pista de audio.");
                        AudioTracks.SelectedIndex=0;
                    }
                    SuspendEditor();
                    if(playing||playable||!sleeping||stripStop!=null)throw new Exception("Reproductor activo en segundo plano.");
                    ResumeEditor();
                    for(int i=0;i<60&&!playable;i++)await Task.Delay(100);
                    Width=790;Height=495;await Task.Delay(220);CheckPreview("Compacto");Picture(this,"compacto");
                    Width=1380;Height=800;await Task.Delay(220);CheckPreview("Horizontal");
                    if(File.Exists(Path.Combine(Paths.Root,"maximizar"))){
                        WindowState=WindowState.Maximized;await Task.Delay(340);CheckPreview("Máximo");Picture(this,"maximo");
                        WindowState=WindowState.Normal;Left=-20000;await Task.Delay(150);
                    }
                }
                TrimClick(this,new RoutedEventArgs());
                while(trimming!=null)await Task.Delay(100);
                await imageTask;
                Picture(this,"recorte");
                if(extended && !libraryFiles.Any(e=>e.File.Name.Contains("Recorte")))throw new Exception("No se guardó recorte.");
            }
            File.WriteAllText(Path.Combine(Paths.Root,"ok.txt"),"ok");
        } catch(Exception ex){File.WriteAllText(Path.Combine(Paths.Root,"fail.txt"),ex.ToString());}
        Close();
    }
}
