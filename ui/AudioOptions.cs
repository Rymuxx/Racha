using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Automation;

namespace Racha;

internal sealed class AudioOptions : Window
{
    public Prefs Result { get; private set; }

    readonly StackPanel mix = new(), voice = new(), appsView = new(), extra = new();
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility=ScrollBarVisibility.Auto, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
    readonly ComboBox main = new(), windows = new(), devices = new();
    readonly List<AudioApp> apps;
    readonly Button mixTab, micTab, add, keyButton, testButton;
    readonly TextBlock appCount, testStatus, pttInfo;
    readonly Border meter = new() { CornerRadius=new(4), RenderTransform=new ScaleTransform(0,1) };
    readonly CheckBox microphone, mono, denoise, separate;
    readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromMilliseconds(50) };
    readonly Stopwatch clock = new();
    readonly ControlTemplate sliderStyle;
    int gameLevel, systemLevel, micLevel, chime, suppression, talk;
    bool listening;
    InputTest? test;

    public AudioOptions(Prefs prefs)
    {
        Result = prefs;
        Title = "Mezclador de audio";
        Style = (Style)FindResource("Frame");
        Background = ColorOf("#191B20");
        Width = Math.Min(704,SystemParameters.WorkArea.Width-12);
        Height = Math.Min(690,SystemParameters.WorkArea.Height-12);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode=ResizeMode.NoResize;
        ShowInTaskbar=false;
        SourceInitialized+=(_,_)=>Native.Rounded(this);
        Closed+=(_,_)=>EndTest();
        Deactivated+=(_,_)=>{ EndTest(); StopListening(); };
        timer.Tick+=(_,_)=>ReadLevel();

        sliderStyle=(ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Slider">
          <Grid Background="Transparent">
            <Border CornerRadius="2" Background="#41454F" Height="4"/>
            <Track x:Name="PART_Track">
              <Track.DecreaseRepeatButton>
                <RepeatButton Focusable="False" Command="Slider.DecreaseLarge">
                  <RepeatButton.Template><ControlTemplate TargetType="RepeatButton">
                    <Border Background="#B1DE75" Height="4" Margin="0,0,-6,0" CornerRadius="2"/>
                  </ControlTemplate></RepeatButton.Template>
                </RepeatButton>
              </Track.DecreaseRepeatButton>
              <Track.Thumb>
                <Thumb Width="14" Height="14" Cursor="Hand">
                  <Thumb.Template><ControlTemplate TargetType="Thumb">
                    <Ellipse Fill="#C1F87A" Stroke="#22331C" StrokeThickness="1"/>
                  </ControlTemplate></Thumb.Template>
                </Thumb>
              </Track.Thumb>
              <Track.IncreaseRepeatButton>
                <RepeatButton Focusable="False" Command="Slider.IncreaseLarge">
                  <RepeatButton.Template><ControlTemplate TargetType="RepeatButton">
                    <Border Background="Transparent"/>
                  </ControlTemplate></RepeatButton.Template>
                </RepeatButton>
              </Track.IncreaseRepeatButton>
            </Track>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsKeyboardFocused" Value="True">
              <Setter Property="Background" Value="#41454F"/>
              <Setter TargetName="PART_Track" Property="Opacity" Value=".85"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

        apps=(prefs.AudioApps??[]).Where(a=>a is not null && !string.IsNullOrWhiteSpace(a.Target))
            .DistinctBy(a=>ExeOf(a.Target), StringComparer.OrdinalIgnoreCase).Take(3).ToList();
        gameLevel=Math.Clamp(prefs.GameVolume,0,150);
        systemLevel=Math.Clamp(prefs.SystemVolume,0,150);
        micLevel=Math.Clamp(prefs.MicVolume,0,150);
        chime=Math.Clamp(prefs.ChimeVolume,0,150);
        suppression=Math.Clamp(prefs.SuppressionDb,-60,0);
        talk=prefs.TalkKey is >=1 and <=254 ? prefs.TalkKey : 0;

        var shell=new DockPanel();
        Content = new Border { Child=shell, Padding=new(28,0,28,0), CornerRadius=new(9),
            BorderBrush=BrushOf("Line"), BorderThickness=new(1) };
        var close=Btn("\uE8BB",null,"ChromeButton");
        close.ToolTip="Cerrar";
        close.IsCancel=true;
        var title=Label(Title);
        title.Style=(Style)FindResource("Title");
        var header=Row((0,title),(-1,close));
        header.Background=Brushes.Transparent;
        header.Height=64;
        header.MouseLeftButtonDown+=(_,e)=>{if(e.LeftButton==MouseButtonState.Pressed)DragMove();};
        DockPanel.SetDock(header,Dock.Top);
        shell.Children.Add(header);

        mixTab=Btn("Mezcla",()=>Switch(false),"Plain");
        micTab=Btn("Micrófono",()=>Switch(true),"Plain");
        var tabs=new UniformGrid { Columns=2 };
        tabs.Children.Add(mixTab);tabs.Children.Add(micTab);
        var nav=new Border{Child=tabs,Background=ColorOf("#101216"),CornerRadius=new(9),Padding=new(4),Margin=new(0,0,0,12)};
        DockPanel.SetDock(nav,Dock.Top);
        shell.Children.Add(nav);
        var cancel=Btn("Cancelar",null,"Plain");cancel.IsCancel=true;
        var footer=Row((0,Tip("Confirma los cambios al guardar los ajustes.")),(-1,cancel),(-1,Btn("Aplicar",Accept,"Primary")));
        footer.Height=70;
        DockPanel.SetDock(footer,Dock.Bottom);
        shell.Children.Add(footer);
        scroll.Padding=new(1,0,3,0);
        shell.Children.Add(scroll);

        var screens=prefs.Mode=="monitor";
        main.ItemsSource=screens ? new[]{"Sin audio principal","Todo el sistema"} : new[]{"Sin audio principal","Todo el sistema","Juego"};
        main.SelectedIndex=prefs.SystemAudio ? 1 : prefs.GameAudio && !screens ? 2 : 0;
        var mainGain=new Grid();
        mix.Children.Add(Heading("Audio principal"));
        mix.Children.Add(Row((194,main),(0,mainGain)));
        var sourceInfo=Tip("");
        mix.Children.Add(sourceInfo);

        // Al grabar todo el sistema, WASAPI ya incluye las aplicaciones adicionales.
        var block=Row((0,Heading("Aplicaciones adicionales")),(-1,appCount=Tip("")));
        block.Margin=new(0,13,0,0);
        extra.Children.Add(block);
        add=Btn("Añadir",AddApp);
        var reload=RefreshButton("Actualizar ventanas",RefreshApps);
        windows.DisplayMemberPath=nameof(AppChoice.Caption);
        windows.SelectionChanged+=(_,_)=>add.IsEnabled=windows.SelectedItem is AppChoice {Window:not null} && apps.Count<3;
        var chooser=Row((0,windows),(-1,reload),(-1,add));
        chooser.Margin=new(0,0,0,5);
        extra.Children.Add(chooser);
        extra.Children.Add(appsView);
        mix.Children.Add(extra);
        separate=Toggle("Guardar también una pista por fuente",prefs.SeparateAudio);
        var split=new StackPanel();
        split.Children.Add(separate);
        split.Children.Add(Tip("La primera pista contiene la mezcla completa. Las demás permiten escuchar cada fuente por separado."));
        mix.Children.Add(PanelBox(split));
        mix.Children.Add(Heading("Aviso al guardar el clip"));
        var chimeButton=Btn("Probar aviso",()=>Chime.Play(chime));
        chimeButton.IsEnabled=chime>0;
        var sound=Volume("Volumen del aviso",chime,n=>{chime=n;chimeButton.IsEnabled=n>0;});
        mix.Children.Add(Row((0,sound),(-1,chimeButton)));
        mix.Children.Add(Tip("Pon el aviso al 0 % para silenciarlo."));
        void SetPrimary() {
            bool system=main.SelectedIndex==1;
            mainGain.Children.Clear();
            if (main.SelectedIndex!=0)
                mainGain.Children.Add(Volume(system?"Volumen del sistema":"Volumen del juego",system?systemLevel:gameLevel,n=>{
                    if (system) systemLevel=n; else gameLevel=n;
                }));
            extra.Visibility=system?Visibility.Collapsed:Visibility.Visible;
            sourceInfo.Text=system?"Incluye todas las aplicaciones y notificaciones. Se omiten las fuentes adicionales para evitar duplicados."
                : main.SelectedIndex==0?"Puedes grabar el micrófono o las aplicaciones que elijas abajo."
                : "Elige otras aplicaciones si quieres incluir llamadas o música en la grabación.";
        }
        main.SelectionChanged+=(_,_)=>SetPrimary();
        SetPrimary();
        ShowApps();

        microphone=Toggle("Grabar micrófono",prefs.Mic);
        var micGain=Volume("Volumen del micrófono",micLevel,n=>micLevel=n);
        mix.Children.Insert(3,Row((194,microphone),(0,micGain)));
        var micSwitch=Toggle("Grabar micrófono",prefs.Mic);
        var micGain2=Volume("Volumen del micrófono",micLevel,n=>micLevel=n);
        // Las dos vistas mantienen el mismo interruptor y valor de ganancia.
        micSwitch.SetBinding(ToggleButton.IsCheckedProperty,new System.Windows.Data.Binding("IsChecked"){
            Source=microphone, Mode=System.Windows.Data.BindingMode.TwoWay });
        ((Slider)micGain2.Children[0]).SetBinding(Slider.ValueProperty,new System.Windows.Data.Binding("Value"){
            Source=(Slider)micGain.Children[0], Mode=System.Windows.Data.BindingMode.TwoWay });
        voice.Children.Add(Row((194,micSwitch),(0,micGain2)));
        voice.Children.Add(Heading("Dispositivo de entrada",12));
        voice.Children.Add(Row((0,devices),(-1,RefreshButton("Actualizar micrófonos",RefreshDevices))));
        testButton=Btn("Probar micro",ToggleTest);
        meter.Background=BrushOf("Accent");
        var level=new Border { Background=ColorOf("#41454F"), Height=8, CornerRadius=new(4),Child=meter };
        var testPanel=new StackPanel();
        testPanel.Children.Add(Row((-1,testButton),(0,level)));
        testStatus=Tip(TestHint);
        testPanel.Children.Add(testStatus);
        voice.Children.Add(PanelBox(testPanel));
        devices.SelectionChanged+=(_,_)=>{EndTest(); testButton.IsEnabled=devices.SelectedItem is DeviceChoice {Available:true};};

        mono=Toggle("Mezclar en mono",prefs.MonoMic);
        voice.Children.Add(mono);
        voice.Children.Add(Tip("Usa ambos canales cuando el micrófono solo se oye de un lado."));
        denoise=Toggle("Reducir ruido",prefs.Denoise);
        var attenuate=Volume("Reducción de ruido",suppression,n=>suppression=n,true);
        var noiseRow=Row((194,denoise),(0,attenuate));
        noiseRow.Margin=new(0,15,0,0);
        voice.Children.Add(noiseRow);
        voice.Children.Add(Tip("Cuanto más negativo sea el valor, más ruido se elimina. Si la voz suena metálica, acércalo a 0 dB."));
        void ShowFilter() {
            bool on=denoise.IsChecked==true; attenuate.IsEnabled=on; attenuate.Opacity=on?1:.4;
        }
        denoise.Click+=(_,_)=>ShowFilter(); ShowFilter();

        voice.Children.Add(Heading("Pulsar para hablar",17));
        keyButton=Btn("",null);
        keyButton.Click+=(_,_)=>{
            listening=true;
            keyButton!.Focus();
            keyButton.Content="Pulsa una tecla…";
        };
        keyButton.PreviewKeyDown+=ReceiveKey;
        keyButton.LostKeyboardFocus+=(_,_)=>StopListening();
        keyButton.PreviewMouseDown+=(_,e)=>{
            if (!listening || e.ChangedButton is not (MouseButton.XButton1 or MouseButton.XButton2 or MouseButton.Middle)) return;
            talk=e.ChangedButton==MouseButton.XButton1?5:e.ChangedButton==MouseButton.XButton2?6:4;
            e.Handled=true;
            StopListening();
        };
        voice.Children.Add(Row((0,keyButton),(-1,Btn("Quitar tecla",()=>{talk=0;StopListening();},"Plain"))));
        pttInfo=Tip("");
        voice.Children.Add(pttInfo);
        StopListening();
        Switch(false);
    }

    static Brush ColorOf(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    Brush BrushOf(string key) => (Brush)FindResource(key);
    TextBlock Label(string text)=>new(){Text=text,VerticalAlignment=VerticalAlignment.Center};
    TextBlock Tip(string text)=>new(){Text=text,Style=(Style)FindResource("Secondary"),Margin=new(0,6,0,0),TextWrapping=TextWrapping.Wrap};
    TextBlock Heading(string text,double top=0)=>new(){Text=text,FontWeight=FontWeights.SemiBold,Margin=new(0,top,0,7)};
    Border PanelBox(FrameworkElement child)=>new(){Child=child,Background=ColorOf("#22252B"),Padding=new(14,12,14,12),CornerRadius=new(9),Margin=new(0,12,0,14)};
    static CheckBox Toggle(string text,bool on) => new(){Content=text,IsChecked=on,VerticalAlignment=VerticalAlignment.Center};
    Button Btn(string label,Action? click,string? style=null)
    {
        var b=new Button{Content=label};
        if(style!=null)b.Style=(Style)FindResource(style);
        if(click!=null)b.Click+=(_,_)=>click();
        return b;
    }
    Button RefreshButton(string tip,Action click)
    {
        var b=Btn("\uE72C",click,"Plain");
        b.ToolTip=tip;b.FontFamily=new("Segoe Fluent Icons");b.Padding=new(5,0,5,0);
        AutomationProperties.SetName(b,tip);
        return b;
    }
    static Grid Row(params (int width,FrameworkElement child)[] cells)
    {
        var g=new Grid();
        for(int i=0;i<cells.Length;i++) {
            var (width,child)=cells[i];
            g.ColumnDefinitions.Add(new(){Width=width switch{ <0=>GridLength.Auto,0=>new GridLength(1,GridUnitType.Star), _=>new GridLength(width)}});
            Grid.SetColumn(child,i);
            if(i!=0)child.Margin=new(12,child.Margin.Top,child.Margin.Right,child.Margin.Bottom);
            child.VerticalAlignment=VerticalAlignment.Center;
            g.Children.Add(child);
        }
        return g;
    }
    Grid Volume(string name,int current,Action<int> change,bool db=false)
    {
        int min=db?-60:0,max=db?0:150;
        current=Math.Clamp(current,min,max);
        string Format(int n)=>n+(db?" dB":" %");
        var value=Label(Format(current));
        value.HorizontalAlignment=HorizontalAlignment.Right;
        value.Foreground=BrushOf("Pale");
        var bar=new Slider{Minimum=min,Maximum=max,TickFrequency=1,SmallChange=1,LargeChange=5,IsSnapToTickEnabled=true,
            IsMoveToPointEnabled=true,Value=current,Height=36,Template=sliderStyle,ToolTip=name};
        AutomationProperties.SetName(bar,name);
        bar.ValueChanged+=(_,e)=>{int n=(int)Math.Round(e.NewValue);value.Text=Format(n);change(n);};
        return Row((0,bar),(76,value));
    }
    void Switch(bool mic)
    {
        StopListening();
        EndTest();
        mixTab.Background=mic?Brushes.Transparent:ColorOf("#2B2F36");
        micTab.Background=mic?ColorOf("#2B2F36"):Brushes.Transparent;
        mixTab.Foreground=BrushOf(mic?"Pale":"Ink");
        micTab.Foreground=BrushOf(mic?"Ink":"Pale");
        if(mic && devices.Items.Count==0)RefreshDevices();
        scroll.Content=mic?voice:mix;
        scroll.ScrollToTop();
    }

    sealed record AppChoice(string Caption,Source? Window);
    static string ExeOf(string target)=>target.Split(':').Last();
    void RefreshApps()
    {
        var sources=Source.Windows().Where(s=>!apps.Any(a=>ExeOf(a.Target).Equals(ExeOf(s.Target),StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(s=>ExeOf(s.Target),StringComparer.OrdinalIgnoreCase).ToList();
        var choices=sources.Select(s=>new AppChoice(s.Label,s)).ToList();
        choices.Insert(0,new AppChoice(apps.Count>=3?"Ya has elegido tres aplicaciones":sources.Count>0?"Elige una aplicación abierta":"No se encontraron ventanas disponibles",null));
        windows.ItemsSource=choices;
        windows.SelectedIndex=0;
        windows.IsEnabled=sources.Count!=0 && apps.Count<3;
        add.IsEnabled=false;
        windows.ToolTip=sources.Count==0?"Abre una aplicación y actualiza la lista.":"Se capturará el audio del proceso seleccionado.";
    }
    void AddApp()
    {
        if(windows.SelectedItem is not AppChoice {Window:Source s} || apps.Count>=3)return;
        apps.Add(new AudioApp(s.Target,s.ShortLabel,100,true));
        ShowApps();
    }
    void ShowApps()
    {
        appCount.Text=$"{apps.Count} de 3";
        appsView.Children.Clear();
        for(int i=0;i<apps.Count;i++){
            int index=i;
            var app=apps[index];
            var on=Toggle(app.Label,app.Enabled);
            on.Content=new TextBlock{Text=app.Label,MaxWidth=140,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=app.Label};
            var level=Volume("Volumen de "+app.Label,app.Volume,n=>apps[index]=apps[index] with {Volume=n});
            on.Click+=(_,_)=>apps[index]=apps[index] with {Enabled=on.IsChecked==true};
            var remove=Btn("\uE711",()=>{apps.RemoveAt(index);ShowApps();},"ChromeButton");
            remove.ToolTip="Quitar "+app.Label;
            AutomationProperties.SetName(remove,"Quitar "+app.Label);
            appsView.Children.Add(Row((194,on),(0,level),(-1,remove)));
        }
        RefreshApps();
    }
    void ReceiveKey(object sender,KeyEventArgs e)
    {
        if(!listening)return;
        e.Handled=true;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key==Key.Escape){StopListening();return;}
        int code=KeyInterop.VirtualKeyFromKey(key);
        if(code is >0 and <=254) {talk=code;StopListening();}
    }
    void StopListening()
    {
        listening=false;
        keyButton.Content=talk switch {
            0=>"Asignar tecla",4=>"Botón central",5=>"Botón lateral 1",6=>"Botón lateral 2",
            _=>KeyInterop.KeyFromVirtualKey(talk).ToString()
        };
        pttInfo.Text=talk==0?"Sin tecla asignada, el micrófono activado graba de forma continua.":
            "El micrófono activado solo graba mientras mantienes pulsada la tecla elegida.";
    }
    void Accept()
    {
        EndTest();
        Result=Result with {
            GameAudio=main.SelectedIndex==2, SystemAudio=main.SelectedIndex==1, GameVolume=gameLevel,SystemVolume=systemLevel,
            Mic=microphone.IsChecked==true,MicVolume=micLevel,ChimeVolume=chime,MonoMic=mono.IsChecked==true,
            Denoise=denoise.IsChecked==true,SuppressionDb=suppression,TalkKey=talk,SeparateAudio=separate.IsChecked==true,
            MicrophoneId=(devices.SelectedItem as DeviceChoice)?.Id ?? Result.MicrophoneId, AudioApps=apps.ToArray()
        };
        DialogResult=true;
    }
    const string TestHint="Prueba de nivel de 15 s, antes de aplicar efectos. No se guarda ni se reproduce la voz.";
    sealed record DeviceChoice(string Id,string Name,bool Available=true) {public override string ToString()=>Name;}
    void RefreshDevices()
    {
        EndTest();
        string id=(devices.SelectedItem as DeviceChoice)?.Id ?? Result.MicrophoneId;
        if(string.IsNullOrWhiteSpace(id)) id="default";
        var options=new List<DeviceChoice>{new("default","Predeterminado de Windows")};
        try { InputTest.Enumerate(options); }
        catch(Exception) { testStatus.Text="No se pudieron consultar las entradas de audio. Actualiza la lista."; }
        var pick=options.FirstOrDefault(x=>x.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
        if(pick==null){pick=new(id,"Micrófono guardado · desconectado",false);options.Add(pick);}
        devices.ItemsSource=options;
        devices.SelectedItem=pick;
    }
    void ToggleTest()
    {
        if(test!=null){EndTest();return;}
        if(devices.SelectedItem is not DeviceChoice {Available:true} choice)return;
        try {
            test=new InputTest(choice.Id);
            testButton.Content="Detener";
            clock.Restart();timer.Start();ReadLevel();
        }
        catch(Exception) { EndTest();testStatus.Text="No se pudo abrir la entrada. Revisa el dispositivo y el permiso de micrófono de Windows."; }
    }
    void EndTest()
    {
        if(test==null)return;
        timer.Stop();clock.Stop();
        test.Dispose();test=null;
        testButton.Content="Probar micro";
        testStatus.Text=TestHint;
        ((ScaleTransform)meter.RenderTransform).ScaleX=0;
    }
    void ReadLevel()
    {
        if(test==null)return;
        int left=15-(int)clock.Elapsed.TotalSeconds;
        if(left<=0){EndTest();return;}
        try {
            double peak=test.Peak()*micLevel/100;
            double db=20*Math.Log10(Math.Max(.000001,peak));
            var scale=(ScaleTransform)meter.RenderTransform;
            scale.ScaleX=Math.Max(scale.ScaleX*.82,Math.Clamp(1+db/60,0,1));
            meter.Background=peak>=1?ColorOf("#FF947B"):BrushOf("Accent");
            string level=db<=-60?"Sin señal":peak>=1?"Nivel alto":$"{db:0} dB";
            testStatus.Text=$"Probando · {left} s    {level}    ·    Sin guardar audio";
        }catch(Exception){EndTest();testStatus.Text="Se perdió el acceso al micrófono. Actualiza la lista e inténtalo de nuevo.";}
    }

    // MMDevice solo enumera entradas. El único punto de apertura de WASAPI es
    // el constructor de InputTest, invocado de forma explícita con «Probar micro».
    sealed class InputTest : IDisposable
    {
        static readonly Guid Clsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
        static IDevices Enumerator() => (IDevices)Activator.CreateInstance(Type.GetTypeFromCLSID(Clsid,true)!)!;
        static void Release(object? obj)
        {
            if (obj!=null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }

        public static void Enumerate(List<DeviceChoice> result)
        {
            var list=Enumerator();
            IDeviceList? collection=null;
            try {
                list.EnumAudioEndpoints(1,1,out collection);
                collection.GetCount(out uint count);
                for(uint index=0;index<count;++index)
                {
                    IDevice? device=null;
                    IProps? props=null;
                    Variant value=default;
                    try {
                        collection.Item(index,out device);
                        device.GetId(out string id);
                        device.OpenPropertyStore(0,out props);
                        var key=new PropKey{Format=new("A45C254E-DF1C-4EFD-8020-67D146A850E0"),Id=14};
                        props.GetValue(ref key,out value);
                        string? label=value.Type==31?Marshal.PtrToStringUni(value.Ptr):null;
                        result.Add(new(id,label??$"Micrófono {index+1}"));
                    } catch(COMException) { /* Puede haberse desconectado durante la consulta. */ }
                    finally { PropVariantClear(ref value); Release(props); Release(device); }
                }
            } finally { Release(collection); Release(list); }
        }

        IClient? client;
        IInput? input;
        readonly int sampleBytes, frameBytes;
        readonly bool floating;
        bool started;
        public InputTest(string id)
        {
            var devices=Enumerator();
            IDevice? device=null;
            nint fmt=0;
            try {
                if (id=="default") devices.GetDefaultAudioEndpoint(1,0,out device);
                else devices.GetDevice(id,out device);
                var iid=typeof(IClient).GUID;
                device.Activate(ref iid,23,0,out client);
                client.GetMixFormat(out fmt);
                int tag=(ushort)Marshal.ReadInt16(fmt);
                int bits=(ushort)Marshal.ReadInt16(fmt,14);
                frameBytes=(ushort)Marshal.ReadInt16(fmt,12);
                sampleBytes=bits/8;
                if(tag==65534 && (ushort)Marshal.ReadInt16(fmt,16)>=22)tag=Marshal.ReadInt32(fmt,24);
                floating=tag==3;
                if (frameBytes==0 || bits is not (16 or 24 or 32) || frameBytes%sampleBytes!=0 ||
                    tag is not (1 or 3) || (floating && bits!=32))throw new NotSupportedException();
                client.Initialize(0,0,2_000_000,0,fmt,0);
                iid=typeof(IInput).GUID;
                client.GetService(ref iid,out input);
                client.Start();
                started=true;
            }
            catch {Dispose();throw;}
            finally { if(fmt!=0)Marshal.FreeCoTaskMem(fmt);Release(device);Release(devices); }
        }

        // Las muestras permanecen en el búfer compartido de Windows. Solo devolvemos
        // su máximo absoluto y liberamos cada paquete en el mismo hilo que lo adquirió.
        public double Peak()
        {
            if(input==null)return 0;
            double max=0;
            for(int n=0;n<32;n++)
            {
                input.GetNextPacketSize(out uint frames);
                if (frames==0)break;
                input.GetBuffer(out nint data,out uint count,out uint flags,0,0);
                if (count==0)break;
                try {
                    if (data==0 || (flags & 2)!=0)continue;
                    int bytes=checked((int)count*frameBytes);
                    for(int i=0;i<bytes;i+=sampleBytes)
                    {
                        double sample=floating?BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data,i)):
                            sampleBytes==2?Marshal.ReadInt16(data,i)/32768d:
                            sampleBytes==3?((Marshal.ReadInt16(data,i+1)<<8)|Marshal.ReadByte(data,i))/8388608d:
                            Marshal.ReadInt32(data,i)/2147483648d;
                        if(double.IsFinite(sample))max=Math.Max(max,Math.Abs(sample));
                    }
                } finally {input.ReleaseBuffer(count);}
            }
            return max;
        }

        public void Dispose()
        {
            try {if(started)client?.Stop();} catch (COMException) { }
            started=false;
            Release(input);input=null;
            Release(client);client=null;
        }

        [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Format; public uint Id; }
        [StructLayout(LayoutKind.Explicit,Size=24)] struct Variant {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public nint Ptr;
        }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref Variant value);
        [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevices {
            void EnumAudioEndpoints(int flow,uint state,out IDeviceList collection);
            void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id,out IDevice device);
        }
        [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDeviceList { void GetCount(out uint count); void Item(uint index,out IDevice device); }
        [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice {
            void Activate(ref Guid iid,uint clsctx,nint parameters,out IClient client);
            void OpenPropertyStore(uint access,out IProps props);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string name);
        }
        [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IProps {
            void GetCount(out uint count);
            void GetAt(uint index,out PropKey key);
            void GetValue(ref PropKey key,out Variant value);
        }
        [ComImport,Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient {
            void Initialize(int share,uint flags,long duration,long periodicity,nint format,nint session);
            void GetBufferSize(out uint frames);
            void GetStreamLatency(out long latency);
            void GetCurrentPadding(out uint frames);
            void IsFormatSupported(int share,nint format,out nint closest);
            void GetMixFormat(out nint format);
            void GetDevicePeriod(out long normal,out long minimum);
            void Start();
            void Stop();
            void Reset();
            void SetEventHandle(nint handle);
            void GetService(ref Guid iid,out IInput service);
        }
        [ComImport,Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInput {
            void GetBuffer(out nint data,out uint frames,out uint flags,nint position,nint qpc);
            void ReleaseBuffer(uint frames);
            void GetNextPacketSize(out uint frames);
        }
    }
}
