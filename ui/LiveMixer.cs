using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Markup;

namespace Racha;

public partial class MainWindow
{
    MixerPopup? liveMixer;

    void SyncMixer()
    {
        bool available = state is Phase.Ready or Phase.Saving &&
                         session != null && engine != null && !closedGame && !exiting;
        MixerButton.Visibility=available?Visibility.Visible:Visibility.Collapsed;
        if(liveMixer is { } panel && (!available || !ReferenceEquals(panel.Engine,engine)))
            panel.Close();
    }

    void OpenMixer(object sender,RoutedEventArgs e)
    {
        SyncMixer();
        if(MixerButton.Visibility!=Visibility.Visible || settingsOpen || session==null || engine==null)return;
        if(liveMixer is { } open){open.Activate();return;}
        var popup=new MixerPopup(this,engine,session);
        liveMixer=popup;
        popup.Show();
    }

    // Ventana bajo demanda. Solo se envían cambios de ganancia a las fuentes existentes.
    // No abre dispositivos, sondea niveles ni crea temporizadores.
    sealed class MixerPopup : Window
    {
        readonly MainWindow host;
        public Process Engine { get; }
        readonly ControlTemplate track;
        readonly List<Channel> channels=[];
        bool pinned, closing, pipeFailed;

        sealed class Channel(string title,string icon,int index,Func<Prefs,int?> get,Action<Prefs,int> set,Prefs active)
        {
            public string Title {get;}=title;
            public string Icon {get;}=icon;
            public int Index {get;}=index;
            public Func<Prefs,int?> Read {get;}=get;
            public Action<Prefs,int> Write {get;}=set;
            public int Saved=get(active)??100;
            public int Volume=Math.Clamp(get(active)??100,0,150);
        }

        public MixerPopup(MainWindow owner,Process engine,Prefs active)
        {
            host=owner;
            Engine=engine;
            Owner=owner;
            Style=(Style)FindResource("Frame");
            Title="Mezclador de Racha";
            Background=BrushOf("#191B20");
            WindowStartupLocation=WindowStartupLocation.Manual;
            ResizeMode=ResizeMode.NoResize;
            ShowInTaskbar=false;
            SizeToContent=SizeToContent.Height;
            Width=378;
            track=(ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Slider">
              <Grid Background="Transparent">
                <Border Background="#40444C" Height="4" CornerRadius="2"/>
                <Track x:Name="PART_Track">
                  <Track.DecreaseRepeatButton>
                    <RepeatButton Focusable="False" Command="Slider.DecreaseLarge">
                      <RepeatButton.Template><ControlTemplate TargetType="RepeatButton">
                        <Border Background="#AFE373" CornerRadius="2" Height="4" Margin="0,0,-6,0"/>
                      </ControlTemplate></RepeatButton.Template>
                    </RepeatButton>
                  </Track.DecreaseRepeatButton>
                  <Track.Thumb>
                    <Thumb Width="14" Height="14" Cursor="Hand">
                      <Thumb.Template><ControlTemplate TargetType="Thumb">
                        <Ellipse Fill="#C1F87A" Stroke="#32452D" StrokeThickness="1"/>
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
            </ControlTemplate>
            """);
            Plan(active);
            var body=new StackPanel();
            Content=new Border { Background=Background,BorderBrush=BrushOf("#393D46"),BorderThickness=new(1),
                CornerRadius=new(9),Padding=new(13,6,13,9),Child=body };
            var header=new DockPanel { Height=38,Background=Brushes.Transparent };
            var close=IconButton("\uE8BB","Cerrar mezclador");
            close.Click+=(_,_)=>Close();
            DockPanel.SetDock(close,Dock.Right);
            header.Children.Add(close);
            var pin=IconButton("\uE718","Mantener siempre visible");
            pin.Click+=(_,_)=>{
                pinned=!pinned;
                if(pinned)Owner=null;
                Topmost=pinned;
                if(!pinned) {
                    if(!host.IsVisible || host.WindowState==WindowState.Minimized){Close();return;}
                    Owner=host;
                }
                pin.Content=pinned?"\uE77A":"\uE718";
                pin.Foreground=(Brush)FindResource(pinned?"Accent":"Pale");
                pin.ToolTip=pinned?"Dejar de mantener encima":"Mantener siempre visible";
                AutomationProperties.SetName(pin,(string)pin.ToolTip);
            };
            DockPanel.SetDock(pin,Dock.Right);
            header.Children.Add(pin);
            var heading=new TextBlock {Text="Mezclador",FontSize=17,FontWeight=FontWeights.SemiBold,
                VerticalAlignment=VerticalAlignment.Center,Margin=new(6,0,0,0)};
            header.Children.Add(heading);
            header.MouseLeftButtonDown+=(_,e)=>{if(e.LeftButton==MouseButtonState.Pressed)DragMove();};
            body.Children.Add(header);
            if(channels.Count==1)
                body.Children.Add(new TextBlock{Text="No hay fuentes de audio activas.",Foreground=(Brush)FindResource("Pale"),
                    Margin=new(6,5,0,9),FontSize=13});
            foreach(var channel in channels){
                if(channel.Index<0)body.Children.Add(new Border{Height=1,Background=(Brush)FindResource("Line"),Margin=new(5,5,5,5)});
                body.Children.Add(MakeRow(channel));
            }

            // Ajustar al área útil del monitor del botón, también con escalado de Windows.
            var button=host.MixerButton;
            Point physical=button.PointToScreen(new Point(button.ActualWidth,button.ActualHeight+7));
            var area=Forms.Screen.FromPoint(new System.Drawing.Point((int)physical.X,(int)physical.Y)).WorkingArea;
            var map=PresentationSource.FromVisual(button)?.CompositionTarget?.TransformFromDevice??Matrix.Identity;
            var corner=map.Transform(physical);
            var bounds=new Rect(map.Transform(new Point(area.Left,area.Top)),map.Transform(new Point(area.Right,area.Bottom)));
            Left=Math.Clamp(corner.X-Width,bounds.Left,Math.Max(bounds.Left,bounds.Right-Width));
            Top=Math.Clamp(corner.Y,bounds.Top,Math.Max(bounds.Top,bounds.Bottom-(70+channels.Count*42)));
            SourceInitialized+=(_,_)=>Native.Rounded(this);
            ContentRendered+=(_,_)=>Top=Math.Clamp(Top,bounds.Top,Math.Max(bounds.Top,bounds.Bottom-ActualHeight));
            PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
            Deactivated+=(_,_)=>{
                if(closing)return;
                if(pinned)FlushChanges();
                else Close();
            };
            host.Closed+=HostClosed;
        }

        void HostClosed(object? sender,EventArgs e){if(!closing)Close();}
        protected override void OnClosed(EventArgs e)
        {
            closing=true;
            host.Closed-=HostClosed;
            if(ReferenceEquals(host.liveMixer,this))host.liveMixer=null;
            FlushChanges();
            base.OnClosed(e);
        }

        // Los índices son los de AudioInput.Plan del motor (desde cero), incluso si
        // hay apps desactivadas, una app duplicada o el sistema ya captura su sonido.
        void Plan(Prefs p)
        {
            int index=0;
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(p.SystemAudio)
                channels.Add(new("Sistema","\uE7F4",index++,s=>s.SystemVolume,(s,v)=>s.SystemVolume=v,p));
            else if(p.GameAudio){
                used.Add(p.Target.Split(':').Last());
                channels.Add(new("Juego","\uE7FC",index++,s=>s.GameVolume,(s,v)=>s.GameVolume=v,p));
            }
            int micIndex=p.Mic?index++:-1;
            if(!p.SystemAudio){
                int appCount=0;
                foreach(var app in p.AudioApps){
                    if(appCount==3)break;
                    if(app is not { Enabled:true } || string.IsNullOrWhiteSpace(app.Target))continue;
                    var parts=app.Target.Split(':');
                    if(parts.Length!=3 || string.IsNullOrWhiteSpace(parts[2]) || !used.Add(parts[2]))continue;
                    string target=app.Target;
                    int Find(Prefs s)=>Array.FindIndex(s.AudioApps,a=>a is {Enabled:true} && a.Target==target);
                    int? Read(Prefs s) {int i=Find(s);return i<0?null:s.AudioApps[i].Volume;}
                    void Write(Prefs s,int value)
                    {
                        int i=Find(s);
                        if(i<0)return;
                        var copy=(AudioApp[])s.AudioApps.Clone();
                        copy[i]=copy[i] with {Volume=value};
                        s.AudioApps=copy;
                    }
                    var title=string.IsNullOrWhiteSpace(app.Label)?Path.GetFileNameWithoutExtension(parts[2]):app.Label;
                    channels.Add(new(title,"\uE8FD",index++,Read,Write,p));
                    appCount++;
                }
            }
            if(p.Mic)channels.Add(new("Micrófono","\uE720",micIndex,s=>s.MicVolume,(s,v)=>s.MicVolume=v,p));
            // El aviso es un sonido local de la interfaz, no una fuente de la grabación.
            channels.Add(new("Aviso","\uEA8F",-1,s=>s.ChimeVolume,(s,v)=>s.ChimeVolume=v,p));
        }

        Button IconButton(string glyph,string tip)
        {
            var b=new Button{Content=glyph,ToolTip=tip,Style=(Style)FindResource("ChromeButton"),
                Width=32,Height=30,Padding=new(0),FontSize=14};
            AutomationProperties.SetName(b,tip);
            return b;
        }

        Grid MakeRow(Channel channel)
        {
            var row=new Grid{Height=42};
            foreach(int width in new[]{34,100,0,58})
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=width==0?new(1,GridUnitType.Star):new(width)});
            var mute=IconButton(channel.Icon,channel.Title);
            row.Children.Add(mute);
            var label=new TextBlock{Text=channel.Title,FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis,
                VerticalAlignment=VerticalAlignment.Center,Margin=new(3,0,8,0),ToolTip=channel.Title};
            Grid.SetColumn(label,1);row.Children.Add(label);
            var slider=new Slider{Minimum=0,Maximum=150,SmallChange=1,LargeChange=5,TickFrequency=1,IsSnapToTickEnabled=true,
                IsMoveToPointEnabled=true,Value=channel.Volume,Height=32,VerticalAlignment=VerticalAlignment.Center,Template=track};
            AutomationProperties.SetName(slider,"Volumen de "+channel.Title);
            Grid.SetColumn(slider,2);row.Children.Add(slider);
            var text=new TextBlock{FontSize=13,HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,4,0)};
            Grid.SetColumn(text,3);row.Children.Add(text);
            int restore=channel.Volume>0?channel.Volume:100;
            void UpdateLabel()
            {
                bool muted=channel.Volume==0;
                mute.Content=muted?"\uE74F":channel.Icon;
                mute.Foreground=BrushOf(muted?"#FFA589":"#C1F87A");
                mute.ToolTip=(muted?"Restaurar volumen de ":"Silenciar ")+channel.Title;
                AutomationProperties.SetName(mute,(string)mute.ToolTip);
                text.Text=channel.Volume+" %";
                text.Foreground=(Brush)FindResource(channel.Volume>100?"Accent":"Pale");
            }
            slider.ValueChanged+=(_,e)=>{
                int value=(int)Math.Round(e.NewValue);
                if(channel.Volume==value)return;
                if(value>0)restore=value;
                Adjust(channel,value);
                UpdateLabel();
            };
            mute.Click+=(_,_)=>slider.Value=channel.Volume==0?restore:0;
            UpdateLabel();
            return row;
        }

        void Adjust(Channel channel,int value)
        {
            if(closing || !ReferenceEquals(Engine,host.engine) || host.session==null || host.closedGame)return;
            channel.Volume=value;
            channel.Write(host.session,value);
            channel.Write(host.prefs,value);
            if(channel.Index<0 || pipeFailed)return;
            try {Engine.StandardInput.WriteLine($"VOLUME|{channel.Index}|{value}");}
            catch(Exception e) when(e is IOException or InvalidOperationException)
            {
                pipeFailed=true;
                host.Notify("El motor se ha cerrado. El volumen se aplicará en la próxima sesión.",true);
            }
        }

        void FlushChanges()
        {
            if(!channels.Any(c=>c.Volume!=c.Saved))return;
            try {
                // Si los ajustes han cambiado mientras el panel estaba abierto, conservarlos.
                // Solo se escriben los controles tocados que no hayan cambiado en otra vista.
                var latest=File.Exists(Paths.Preferences)
                    ? JsonSerializer.Deserialize<Prefs>(File.ReadAllText(Paths.Preferences))??throw new JsonException()
                    : host.prefs with {};
                bool write=!File.Exists(Paths.Preferences);
                foreach(var c in channels){
                    if(c.Saved==c.Volume || c.Read(latest)!=c.Saved)continue;
                    c.Write(latest,c.Volume);
                    write=true;
                }
                if(write)latest.Save();
                foreach(var c in channels)c.Saved=c.Volume;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException)
            {
                if(!host.exiting)host.Notify("El volumen actual se mantiene, pero no se pudo guardar para otras partidas.",true);
            }
        }
    }
}
