using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
namespace Racha;

public partial class MainWindow
{
    readonly ViewOptions view=Profiles.Read<ViewOptions>("vista.json");
    int section;
    readonly DispatcherTimer searchDelay=new(){Interval=TimeSpan.FromMilliseconds(175)};
    readonly DispatcherTimer peekDelay=new(){Interval=TimeSpan.FromMilliseconds(430)};
    Preview? peek;
    Grid? peekBox;
    static Visibility ShowIf(bool condition)=>condition?Visibility.Visible:Visibility.Collapsed;
    void SaveView()
    {
        if(!booted || exiting)return;
        try{Profiles.Write("vista.json",view);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void InitNavigation()
    {
        ApplyNavigation();
        searchDelay.Tick+=(_,_)=>{searchDelay.Stop();page=0;DrawGallery();};
        peekDelay.Tick+=(_,_)=>{
            peekDelay.Stop();
            if(peekBox is not {IsMouseOver:true,Tag:FileInfo file} box || state!=Phase.Off || !IsActive || editorPath!=null || exiting || actionPending)return;
            peek=new Preview{PassPointer=true,IsMuted=true,Volume=0,Cursor=Cursors.Hand};
            var current=peek;
            current.Opened+=(_,_)=>{
                if(current!=peek)return;
                current.IsMuted=true;
                if(current.NaturalDuration.HasTimeSpan)
                    current.Position=TimeSpan.FromSeconds(Math.Min(1.0,current.NaturalDuration.TimeSpan.TotalSeconds*.10));
                current.Play();
            };
            current.Click+=async (_,_)=>{StopPeek();await Edit(file);};
            current.Ended+=(_,_)=>{if(current==peek)StopPeek();};
            current.Failed+=_=>{if(current==peek)Dispatcher.BeginInvoke(()=>{if(current==peek)StopPeek();});};
            box.Children.Add(current);
            try{current.Open(file.FullName);}catch{StopPeek();}
        };
        Scroller.ScrollChanged+=(_,e)=>{if(e.VerticalChange!=0)StopPeek();};
        Deactivated+=(_,_)=>{
            StopPeek();
            if(!imageTask.IsCompleted && Paths.Probe==null){loadImages?.Cancel();needReload=true;}
            if(editorPath!=null && state!=Phase.Off)SuspendEditor();
        };
        Activated+=(_,_)=>{if(editorPath!=null && !exiting)ResumeEditor();};
        SizeChanged+=(_,_)=>AdjustWidth();
        AdjustWidth();
    }
    void StopPeek()
    {
        peekDelay.Stop();
        var last=peek;
        peek=null;
        if(last!=null){peekBox?.Children.Remove(last);last.Dispose();}
        peekBox=null;
    }
    void BeginPeek(Grid box)
    {
        StopPeek();
        if(state!=Phase.Off || !IsActive || editorPath!=null || exiting || actionPending || !Library.IsVisible)return;
        peekBox=box;peekDelay.Start();
    }
    void AdjustWidth()
    {
        double width=ActualWidth>0?ActualWidth:Width;
        bool edit=editorPath!=null,narrow=view.Collapsed || width<1040;
        RailWidth.Width=new GridLength(edit?0:narrow?68:192);
        Rail.Visibility=ShowIf(!edit);
        Brand.Visibility=RailState.Visibility=ShowIf(!narrow);
        DriveCard.Visibility=ShowIf(!narrow && ActualHeight>=540);
        CollapseRail.Visibility=ShowIf(!edit);
        foreach(var b in new[]{HomeButton,AllButton,StarButton,OptionsButton})
            ((Grid)b.Content).Children[1].Visibility=ShowIf(!narrow);
        double room=width-RailWidth.Width.Value;
        bool small=room<850;
        Library.Margin=new Thickness(small?16:28,4,small?16:28,0);
        CaptureIcon.Visibility=LengthBlock.Visibility=ShowIf(!small);
        VolumeControl.Visibility=ShowIf(width>=940 || AudioTracks.Visibility!=Visibility.Visible);
        SelectionInfo.Visibility=ShowIf(width>=770);
        EmptyArt.Visibility=ShowIf(ActualHeight>590 || section!=0);
        SectionTop.Height=section==0?(ActualHeight<590?54:76):62;
        GameFilter.Width=Math.Clamp(room-520,164,218);
        RecordPanel.Padding=small?new Thickness(14,12,14,12):new Thickness(20,18,20,18);
        CollapseRail.ToolTip=width<1040?"Vista compacta por el ancho de la ventana":narrow?"Desplegar menú":"Plegar menú";
        CollapseRail.IsEnabled=width>=1040;
        ResizeTiles();
    }
    void ToggleRail(object sender,RoutedEventArgs e){view.Collapsed=!view.Collapsed;AdjustWidth();SaveView();}
    void Navigate(object sender,RoutedEventArgs e)=>Go(int.Parse((string)((Button)sender).Tag));
    void Go(int destination)
    {
        if(openingClip || actionPending || exiting || editorPath!=null)return;
        StopPeek();searchDelay.Stop();
        section=destination;page=0;
        filling=true;
        Search.Clear();GameFilter.SelectedIndex=GameFilter.Items.Count==0?-1:0;
        filling=false;
        ApplyNavigation();AdjustWidth();
        if(needReload)_=RefreshClips();else DrawGallery();
        if(SystemParameters.ClientAreaAnimation)
            Library.BeginAnimation(OpacityProperty,new DoubleAnimation(.60,1,TimeSpan.FromMilliseconds(180)){FillBehavior=FillBehavior.Stop});
    }
    void ApplyNavigation()
    {
        bool home=section==0;
        Overview.Visibility=ShowAll.Visibility=ShowIf(home);
        FilterStrip.Visibility=FolderCaption.Visibility=ShowIf(!home);
        var buttons=new[]{HomeButton,AllButton,StarButton};
        for(int i=0;i<3;i++){
            buttons[i].Background=i==section?BrushOf("#2B2246"):Brushes.Transparent;
            buttons[i].Foreground=(Brush)FindResource(i==section?"Soft":"Pale");
            buttons[i].FontWeight=i==section?FontWeights.SemiBold:FontWeights.Medium;
        }
        PageTitle.Text=home?"Clips recientes":section==1?"Mis clips":"Favoritos";
        PageTitle.FontSize=home?19:26;
        Breadcrumb.Text=section==0?"Captura":"Biblioteca";
        BackButton.ToolTip=home?"Volver a Inicio":"Volver a "+PageTitle.Text;
    }
    void SearchEdited(object sender,TextChangedEventArgs e)
    {
        if(ClearSearch==null)return;
        bool empty=string.IsNullOrEmpty(Search.Text);
        SearchHint.Visibility=ShowIf(empty);
        ClearSearch.Visibility=ShowIf(!empty);
        if(!filling){searchDelay.Stop();searchDelay.Start();}
    }
    void ClearQuery(object sender,RoutedEventArgs e){Search.Clear();Search.Focus();}
    async void DriveOptions(object sender,RoutedEventArgs e)=>await ShowSettings(3);
    void UpdateEmpty()
    {
        bool fav=section==2;
        bool filtered=section!=0&&(GameFilter.SelectedIndex>0||Search.Text.Trim().Length!=0);
        EmptyIcon.Text=fav?"\uE734":"\uE8B2";
        EmptyHeading.Text=filtered?"Sin resultados":fav?"Tus jugadas favoritas":"Aquí aparecerán tus clips";
        Hint.Text=filtered?"Prueba con otro nombre o elige todos los juegos.":fav?"Pulsa la estrella de un clip para tenerlo siempre a mano.":state==Phase.Ready
            ?$"Pulsa {KeyLabel} para guardar los últimos {prefs.LengthText()}."
            :Auto&&!paused?$"Abre un juego y pulsa {KeyLabel} para guardar los últimos {prefs.LengthText()}.":Auto?"Reanuda la detección en Inicio para capturar tu partida.":$"Inicia la grabación y pulsa {KeyLabel} para guardar un clip.";
    }
    void ChangeFavorite(FileInfo f)
    {
        try{
            var old=Marks.Get(f);
            Marks.Set(f,old with{Favorite=!old.Favorite});
            if(editorPath==null){var pos=Scroller.VerticalOffset;DrawGallery();Scroller.ScrollToVerticalOffset(pos);}
            else{UpdateFavorite(f);needReload=true;}
        }catch(Exception ex){Notify("No se pudo guardar el favorito. "+ex.Message,true);}
    }
    void ToggleEditorFavorite(object sender,RoutedEventArgs e){if(currentFile!=null)ChangeFavorite(currentFile);}
    void UpdateFavorite(FileInfo f)
    {
        bool starred=Marks.Get(f).Favorite;
        EditorFavorite.Content=starred?"\uE735":"\uE734";
        EditorFavorite.Foreground=(Brush)FindResource(starred?"Soft":"Pale");
        EditorFavorite.ToolTip=starred?"Quitar de favoritos":"Añadir a favoritos";
    }
    void EditTitle(FileInfo f)
    {
        var old=Marks.Get(f);
        if(!ClipQuestion(f,false,out var title,true))return;
        try{
            Marks.Set(f,old with{Title=title});
            DrawGallery();
        }catch(Exception ex){Notify(ex.Message,true);}
    }
    ContextMenu ActionsFor(FileInfo f)
    {
        var menu=new ContextMenu();
        void Item(string icon,string caption,Action action,bool danger=false){
            var it=new MenuItem{Header=caption,Icon=new TextBlock{Style=(Style)FindResource("Symbol"),Text=icon,FontSize=14},Foreground=danger?BrushOf("#FFA49D"):(Brush)FindResource("Ink")};
            it.Click+=(_,_)=>action();menu.Items.Add(it);
        }
        Item("\uE768","Reproducir y recortar",async ()=>await Edit(f));
        Item("\uE70F","Editar título",()=>EditTitle(f));
        Item("\uE8EC","Asignar juego",async ()=>await AssignGame(f));
        Item("\uE734",Marks.Get(f).Favorite?"Quitar de favoritos":"Añadir a favoritos",()=>ChangeFavorite(f));
        Item("\uE8C8","Copiar ruta local",()=>{try{Clipboard.SetText(f.FullName);Notify("Ruta copiada.");}catch{Notify("El portapapeles está ocupado.",true);}});
        Item("\uE8DA","Mostrar en la carpeta",()=>RevealClip(f.FullName));
        Item("\uE74D","Mover a la papelera",async ()=>await RemoveClip(f),true);
        menu.Opened+=(_,_)=>StopPeek();
        return menu;
    }
}
