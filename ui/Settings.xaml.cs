namespace Racha;
internal partial class Settings : Window
{
    bool listening,ready;
    internal Prefs Result;
    readonly HashSet<string> included,excluded;
    readonly bool restarting;
    static readonly int[] ResolutionOptions=Prefs.Heights.Order().ToArray();
    static readonly (string Name,int Height,int Fps,int Rate,int Cq)[] QuickProfiles=[
        ("Ligero",360,24,8,23), ("Equilibrado",720,60,15,20),
        ("Alta calidad",1080,60,25,18), ("Ultra",1440,60,0,18)
    ];
    public Settings(Prefs prefs,int tab=0,bool recording=false)
    {
        InitializeComponent();
        restarting=recording;
        Result=prefs with {};
        included=new(prefs.Included,StringComparer.OrdinalIgnoreCase);
        excluded=new(prefs.Excluded,StringComparer.OrdinalIgnoreCase);
        included.ExceptWith(excluded);
        ListedBox.IsChecked=prefs.OnlyListed;
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-24);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-24);
        if(Height<720){HeadingBar.Height=56;Footer.Height=60;}
        if(Width<756)PageShell.LayoutTransform=new ScaleTransform(Width/756,Width/756);
        GpuBox.ItemsSource=new[]{"Automático · Preferir GPU","NVIDIA · NVENC","AMD · AMF","Intel · Quick Sync","CPU · x264 H.264"};
        GpuBox.SelectedIndex=Math.Max(0,Array.IndexOf(Devices,prefs.VideoDevice));
        Quota.ItemsSource=Limits.Select(n=>n==0?"Sin límite":n+" GiB");
        Quota.SelectedIndex=Math.Max(0,Array.IndexOf(Limits,prefs.LimitGiB));
        Recycle.IsChecked=prefs.AutoRecycle;
        LongOnly.IsChecked=prefs.OnlyLong;
        LimitChange(this,new RoutedEventArgs());
        SourceInitialized+=(_,_)=>Native.Rounded(this);
        DurationBox.ItemsSource=Enumerable.Range(1,40).Select(n=>Prefs.Length(n*30));
        FpsBox.ItemsSource=Prefs.Rates.Select(n=>$"{n} FPS");
        QualityBox.ItemsSource=new[]{"Máxima  ·  CQ 14","Muy alta  ·  CQ 16","Alta  ·  CQ 18","Equilibrada  ·  CQ 20","Compacta  ·  CQ 23"};
        HeightBox.ItemsSource=ResolutionOptions.Select(n=>n==0?"Automática":$"{n}p");
        CodecBox.ItemsSource=new[]{"H.264  ·  Compatibilidad","HEVC  ·  H.265","AV1  ·  Alta eficiencia"};
        RateBox.ItemsSource=Prefs.Bitrates.Select(n=>n==0?"Automático":$"{n} Mb/s");
        KeyButton.Content = prefs.HotkeyText();
        DurationBox.SelectedIndex = prefs.Seconds/30 - 1;
        FpsBox.SelectedIndex = Array.IndexOf(Prefs.Rates, prefs.Fps);
        QualityBox.SelectedIndex = Array.IndexOf(Prefs.Qualities,prefs.Cq);
        RateBox.SelectedIndex = Array.IndexOf(Prefs.Bitrates,prefs.MaxMbps);
        HeightBox.SelectedIndex = Array.IndexOf(ResolutionOptions,prefs.OutputHeight);
        CodecBox.SelectedIndex = Array.IndexOf(Prefs.Codecs,prefs.Codec);
        PresetBox.SelectedIndex = prefs.HighQuality?1:0;
        AspectBox.SelectedIndex = prefs.Aspect;
        BufferBox.SelectedIndex = prefs.BufferMode;
        ModeBox.SelectedIndex = prefs.Mode=="auto"?0:prefs.Mode=="window"?1:2;
        MicBox.IsChecked = prefs.Mic;
        CursorBox.IsChecked = prefs.Cursor;
        FolderLabel.Text=prefs.Folder;
        Login.IsChecked=StartAtLogin.Enabled;
        ready=true;
        SwitchPage(tab);
        UpdateInfo();
    }

    void Drag(object sender, MouseButtonEventArgs e) { if(e.LeftButton==MouseButtonState.Pressed) DragMove(); }
    void PageClick(object sender,RoutedEventArgs e) => SwitchPage(int.Parse((string)((Button)sender).Tag));
    internal void SwitchPage(int page)
    {
        Button[] tabs=[GeneralTab,VideoTab,GamesTab,StorageTab];
        StackPanel[] panels=[General,Video,Games,Disk];
        for(int i=0;i<tabs.Length;i++)
        {
            tabs[i].Background=i==page?MainWindow.BrushOf("#302446"):Brushes.Transparent;
            tabs[i].Foreground=(Brush)FindResource(i==page?"Lilac":"Pale");
            panels[i].Visibility=i==page?Visibility.Visible:Visibility.Collapsed;
        }
        Body.ScrollToTop();
        if(page==3)DiskStats();
        if(page==2){ListRunning(this,EventArgs.Empty);DrawRules();}
    }
    void ListRunning(object? sender,EventArgs e)
    {
        var list=Source.Windows();
        var last=WindowBox.SelectedItem as Source;
        WindowBox.ItemsSource=list;
        WindowBox.SelectedItem=list.FirstOrDefault(x=>x.Handle==last?.Handle);
    }
    void AddWindow(object sender,RoutedEventArgs e)
    {
        if(WindowBox.SelectedItem is Source s)AddRule(s.ExePath);
        else Validation.Text="Selecciona una ventana o busca el archivo .exe.";
    }
    void AddFile(object sender,RoutedEventArgs e)
    {
        var pick=new Microsoft.Win32.OpenFileDialog{Title="Añadir juego",Filter="Aplicaciones (*.exe)|*.exe",CheckFileExists=true};
        if(pick.ShowDialog(this)==true)AddRule(pick.FileName);
    }
    void AddRule(string path)
    {
        if(string.IsNullOrWhiteSpace(path))return;
        excluded.Remove(path);included.Add(path);
        ModeBox.SelectedIndex=0;
        DrawRules();
        WindowBox.SelectedIndex=-1;
        Validation.Text=restarting?"Guardar reiniciará el búfer actual.":"Guarda los ajustes para activar la detección automática.";
    }
    void RefreshRules(object sender,RoutedEventArgs e)=>DrawRules();
    void DrawRules()
    {
        Rules.Children.Clear();
        NoRules.Visibility=included.Count+excluded.Count==0?Visibility.Visible:Visibility.Collapsed;
        NoRules.Text=ListedBox.IsChecked==true?"Añade un juego para empezar a detectarlo.":"Los juegos compatibles se detectan automáticamente.";
        RuleCount.Text=$"{included.Count} {(included.Count==1?"incluido":"incluidos")}  ·  {excluded.Count} {(excluded.Count==1?"excluido":"excluidos")}";
        foreach(string path in included.Concat(excluded).OrderBy(p=>Path.GetFileName(p)))
        {
            bool yes=included.Contains(path);
            var row=new DockPanel{Margin=new Thickness(4,8,0,8)};
            var remove=new Button{Content="\uE8BB",Width=32,FontSize=12,Height=32,Padding=new Thickness(0),Style=(Style)FindResource("ChromeButton"),ToolTip="Quitar de la lista",Margin=new(8,0,0,0)};
            remove.Click+=(_,_)=>{included.Remove(path);excluded.Remove(path);DrawRules();};
            DockPanel.SetDock(remove,Dock.Right);
            row.Children.Add(remove);
            var toggle=new Button{Content=yes?"Excluir":"Permitir",FontSize=13,Height=32,Width=88,Padding=new(4,0,4,0)};
            toggle.Click+=(_,_)=>{if(yes){included.Remove(path);excluded.Add(path);}else{excluded.Remove(path);included.Add(path);}DrawRules();};
            DockPanel.SetDock(toggle,Dock.Right);
            row.Children.Add(toggle);
            var status=new TextBlock{Text=yes?"Incluido":"Excluido",VerticalAlignment=VerticalAlignment.Center,FontSize=12,Margin=new(0,0,16,0),Foreground=yes?(Brush)FindResource("Lilac"):MainWindow.BrushOf("#FFC5A6")};
            DockPanel.SetDock(status,Dock.Right);
            row.Children.Add(status);
            var stack=new StackPanel{ToolTip=path,Margin=new Thickness(0,0,12,0)};
            stack.Children.Add(new TextBlock{Text=GameDetector.DisplayName(path),FontWeight=FontWeights.SemiBold,Margin=new(0,0,0,4),TextTrimming=TextTrimming.CharacterEllipsis});
            stack.Children.Add(new TextBlock{Text=path,FontSize=12,Foreground=(Brush)FindResource("Muted"),TextTrimming=TextTrimming.CharacterEllipsis});
            row.Children.Add(stack);
            Rules.Children.Add(row);
        }
    }
    void ModeChanged(object sender,SelectionChangedEventArgs e)
    {
        if (SourceBox==null) return;
        int idx=ModeBox.SelectedIndex;
        ManualSource.Visibility=idx==0?Visibility.Collapsed:Visibility.Visible;
        Login.Visibility=idx==0?Visibility.Visible:Visibility.Collapsed;
        Privacy.Text=idx switch{0=>"La captura empieza al abrir un juego compatible y solo incluye su ventana.",1=>"Mantén la ventana abierta y sin minimizar para que aparezca en la lista.",_=>"Se grabará toda la pantalla seleccionada, incluidas las notificaciones."};
        int prev=AudioBox.SelectedIndex;
        AudioBox.ItemsSource=idx!=2?new[]{"Sin audio principal","Todo el sistema","Juego"}:new[]{"Sin audio principal","Todo el sistema"};
        AudioBox.SelectedIndex=prev<0?(Result.GameAudio?(idx!=2?2:0):(Result.SystemAudio?1:0)):(idx==2&&prev==2?0:prev);
        SetSources(Result.Target);
    }
    void RefreshSources(object sender,RoutedEventArgs e)=>SetSources((SourceBox.SelectedItem as Source)?.Target??Result.Target);
    void SetSources(string target)
    {
        if(ModeBox.SelectedIndex==0){UpdateInfo();return;}
        var sources=ModeBox.SelectedIndex==1?Source.Windows():Source.Screens();
        SourceBox.ItemsSource=sources;
        SourceBox.SelectedItem=Source.Match(sources,target)??(ModeBox.SelectedIndex==2?sources.FirstOrDefault():null);
        UpdateInfo();
    }
    void Changed(object sender,SelectionChangedEventArgs e)=>UpdateInfo();
    void SoundChanged(object sender,RoutedEventArgs e)=>UpdateInfo();
    void UpdateInfo()
    {
        if(!ready)return;
        Validation.Text=restarting?"Guardar reiniciará el búfer actual.":"";
        var s=ModeBox.SelectedIndex==0 ? Source.Screens()[0] : SourceBox.SelectedItem as Source;
        Result=Result with {
            VideoDevice=Devices[Math.Max(0,GpuBox.SelectedIndex)],
            LimitGiB=Limits[Math.Max(0,Quota.SelectedIndex)],AutoRecycle=Quota.SelectedIndex>0&&Recycle.IsChecked==true,OnlyLong=LongOnly.IsChecked==true,
            Schema=2, Seconds=30*(DurationBox.SelectedIndex+1),Fps=Prefs.Rates[FpsBox.SelectedIndex],Cq=Prefs.Qualities[QualityBox.SelectedIndex],
            OutputHeight=ResolutionOptions[HeightBox.SelectedIndex],Aspect=AspectBox.SelectedIndex,Codec=Prefs.Codecs[CodecBox.SelectedIndex],
            GameAudio=AudioBox.SelectedIndex==2,SystemAudio=AudioBox.SelectedIndex==1,Mic=MicBox.IsChecked==true,
            MaxMbps=Prefs.Bitrates[RateBox.SelectedIndex],HighQuality=PresetBox.SelectedIndex==1,BufferMode=BufferBox.SelectedIndex
        };
        bool stretch=Result.Aspect==2;
        HighlightProfile();
        CodecTip.Text=Result.VideoDevice=="cpu"
            ?"x264 usa la CPU y guarda en H.264. Elige un codificador de GPU para reducir la carga del procesador."
            :Result.Codec=="h264"?"Un CQ más bajo conserva más detalle y suele generar archivos más grandes."
            :"Si el códec no es compatible, se intentará H.264. Algunos reproductores requieren extensiones para AV1 o HEVC.";
        AspectFrame.Width=Result.Aspect==0?96:128;
        AspectImage.Width=stretch?128:96;
        AspectCircle.Width=stretch?44:33;
        AspectCross.Width=stretch?59:44;
        AspectTitle.Text=Result.Aspect switch{0=>"Formato original",1=>"Encajar en 16:9",_=>"Estirar a 16:9"};
        AspectInfo.Text=Result.Aspect switch{0=>"Un juego en 4:3 se guarda en 4:3. La resolución automática mantiene los píxeles de la fuente.",1=>"El juego conserva su forma y ocupa el máximo espacio posible. En 4:3 verás barras a los lados.",_=>"Un juego en 4:3 llena el vídeo panorámico sin barras. Solo cambia el clip, no la pantalla del juego."};
        BufferTip.Text=Result.BufferMode switch{0=>"Hasta 2 min en RAM. Para clips más largos se usa el disco local.",1=>"Evita escribir en el disco mientras juegas. Los clips largos ocupan más RAM.",3=>"Windows puede retener los segmentos en memoria si dispone de caché libre. Puede escribir en disco.",_=>"Usa archivos temporales en el disco para reducir el consumo de RAM."};
        if(s==null){MemoryInfo.Text=VideoSummary.Text="Selecciona una fuente para estimar el tamaño.";return;}
        Result=ModeBox.SelectedIndex==0?Result with{Mode="auto",Target="",Label="",Width=s.Width,Height=s.Height}:Result.WithSource(s);
        var c=Result.Session(s);
        var refText=ModeBox.SelectedIndex==0?"Estimación con la pantalla principal":"Salida";
        string kb=Prefs.Size(c.PeakMiB()*1048576);
        MemoryInfo.Text=$"{refText}  ·  {c.Width} × {c.Height}  ·  Hasta {kb} en {(c.PreferCache?"caché o disco":c.DiskBuffer?"disco":"RAM")}";
        VideoSummary.Text=$"{refText}  ·  {c.Width} × {c.Height}  ·  {c.Fps} FPS  ·  {(c.VideoDevice=="cpu"?"H.264":c.FormatName())}  ·  {c.PeakKbps()/1000} Mb/s máx.";
    }
    void Listen(object sender,RoutedEventArgs e) { listening=true; KeyButton.Content="Pulsa una combinación…"; }
    void StopListen(object sender, KeyboardFocusChangedEventArgs e) { listening=false; KeyButton.Content=Result.HotkeyText(); }
    void KeyPressed(object sender,KeyEventArgs e)
    {
        if(!listening) return;
        e.Handled=true;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
        if (key!=Key.Escape)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Windows)!=0 || key is Key.LWin or Key.RWin or Key.Tab or Key.F12 || ((key<Key.F1 || key>Key.F24) && (Keyboard.Modifiers & (ModifierKeys.Alt|ModifierKeys.Control))==0))
            { Validation.Text="Usa una tecla de función (salvo F12) o añade Ctrl o Alt."; return; }
            Result.Hotkey=key;
            Result.Modifiers=Keyboard.Modifiers;
        }
        KeyButton.Content=Result.HotkeyText();
        Validation.Text=restarting?"Guardar reiniciará el búfer actual.":"";
        listening=false;
    }
    void ViewFolder(object sender, RoutedEventArgs e)
    {
        try {
            var path=Path.GetFullPath(FolderLabel.Text);
            if(!Directory.Exists(path))throw new DirectoryNotFoundException("No se encuentra la carpeta seleccionada.");
            Process.Start(new ProcessStartInfo(path){ UseShellExecute=true });
        } catch(Exception ex){MessageBox.Show(this,ex.Message,"No se pudo abrir la carpeta",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var picker=new Microsoft.Win32.OpenFolderDialog {Title="Cambiar carpeta de clips · Solo se muestran carpetas, los vídeos se ocultan",InitialDirectory=Directory.Exists(FolderLabel.Text)?FolderLabel.Text:Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)};
        if (picker.ShowDialog(this)==true) {FolderLabel.Text=picker.FolderName;DiskStats();}
    }
    static readonly string[] Devices=["auto","nvidia","amd","intel","cpu"];
    static readonly int[] Limits=[0,5,10,20,25,50,75,100,150,200,250,500,750,1000,2000];
    void Mix(object sender,RoutedEventArgs e)
    {
        UpdateInfo();
        var dialog=new AudioOptions(Result with {Mode=ModeBox.SelectedIndex==2?"monitor":ModeBox.SelectedIndex==1?"window":"auto",GameAudio=AudioBox.SelectedIndex==2,SystemAudio=AudioBox.SelectedIndex==1,Mic=MicBox.IsChecked==true}){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        Result=dialog.Result;
        MicBox.IsChecked=Result.Mic;
        AudioBox.SelectedIndex=Result.SystemAudio?1:Result.GameAudio&&ModeBox.SelectedIndex!=2?2:0;
        UpdateInfo();
    }
    void Quick(object sender,RoutedEventArgs e)
    {
        int i=int.Parse((string)((Button)sender).Tag);
        var profile=QuickProfiles[i];
        ready=false;
        try {
            HeightBox.SelectedIndex=Array.IndexOf(ResolutionOptions,profile.Height);
            FpsBox.SelectedIndex=Array.IndexOf(Prefs.Rates,profile.Fps);
            RateBox.SelectedIndex=Array.IndexOf(Prefs.Bitrates,profile.Rate);
            QualityBox.SelectedIndex=Array.IndexOf(Prefs.Qualities,profile.Cq);
            PresetBox.SelectedIndex=0;
        } finally { ready=true; }
        UpdateInfo();
    }
    void HighlightProfile()
    {
        int index=Array.FindIndex(QuickProfiles,p=>p.Height==Result.OutputHeight && p.Fps==Result.Fps &&
            p.Cq==Result.Cq && p.Rate==Result.MaxMbps && !Result.HighQuality);
        ActiveProfile.Text=index<0?"Personalizado":"Activo  ·  "+QuickProfiles[index].Name;
        for(int i=0;i<QuickProfiles.Length;i++){
            var p=QuickProfiles[i];
            var b=(Button)Profiles.Children[i];
            b.Background=i==index?MainWindow.BrushOf("#302446"):(Brush)FindResource("Panel");
            b.BorderBrush=(Brush)FindResource(i==index?"Accent":"Line");
            b.Foreground=(Brush)FindResource(i==index?"Lilac":"Ink");
            b.ToolTip=$"{p.Height}p · {p.Fps} FPS · CQ {p.Cq} · {(p.Rate==0?"Bitrate automático":p.Rate+" Mb/s")} · P4";
        }
    }
    void LimitChange(object sender,RoutedEventArgs e)
    {
        if(Recycle==null||LongOnly==null)return;
        Recycle.IsEnabled=Quota.SelectedIndex>0;
        LongOnly.IsEnabled=Recycle.IsEnabled && Recycle.IsChecked==true;
        if(!Recycle.IsEnabled)Recycle.IsChecked=false;
    }
    async void DiskStats()
    {
        string path=FolderLabel.Text;
        try{
            var data=await Task.Run(()=>{
                var d=new DriveInfo(Path.GetPathRoot(path)!);
                long total=d.TotalSize,free=d.AvailableFreeSpace,clips=0,edit=0;
                foreach(var f in Storage.List(path)){
                    if(f.Name.Contains(" · Recorte"))edit+=f.Length;
                    else clips+=f.Length;
                }
                return(total,free,clips,edit,other:Math.Max(0,total-free-clips-edit),root:d.Name);
            });
            if(path!=FolderLabel.Text)return;
            GridLength WidthOf(long n)=>new((double)n/Math.Max(1,data.total),GridUnitType.Star);
            ClipCol.Width=WidthOf(data.clips);EditCol.Width=WidthOf(data.edit);
            OtherCol.Width=WidthOf(data.other);FreeCol.Width=WidthOf(data.free);
            FreeLabel.Text=$"{data.root}   ·   {MainWindow.FileSize(data.free)} libres de {MainWindow.FileSize(data.total)}";
            DiskClip.Text="Clips  "+MainWindow.FileSize(data.clips);
            DiskEdit.Text="Recortes  "+MainWindow.FileSize(data.edit);
            DiskOther.Text="Otros  "+MainWindow.FileSize(data.other);
        }catch(Exception){FreeLabel.Text="No se pudo consultar la unidad.";}
    }
    void Accept(object sender,RoutedEventArgs e)
    {
        UpdateInfo();
        if(ModeBox.SelectedIndex!=0 && SourceBox.SelectedItem is not Source){SwitchPage(0);Validation.Text="Elige una pantalla o una ventana de juego.";return;}
        if(ModeBox.SelectedIndex==0 && ListedBox.IsChecked==true && included.Count==0){SwitchPage(2);Validation.Text="Añade un juego a tu lista o desmarca la opción de limitar la detección.";return;}
        try {
            var path=FolderLabel.Text;
            if(new Uri(path).IsUnc || new DriveInfo(Path.GetPathRoot(path)!).DriveType==DriveType.Network) throw new IOException("Selecciona una unidad local.");
            Directory.CreateDirectory(path);
            Result=Result with {Folder=path, SystemAudio=AudioBox.SelectedIndex==1, GameAudio=AudioBox.SelectedIndex==2,
                Cursor=CursorBox.IsChecked==true,Mic=MicBox.IsChecked==true,OnlyListed=ListedBox.IsChecked==true,Included=included.ToArray(),Excluded=excluded.ToArray()};
            StartAtLogin.Set(Login.IsChecked==true);
            Result.Save();
            DialogResult=true;
        }catch(Exception ex){Validation.Text=ex.Message;}
    }
}
