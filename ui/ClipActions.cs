namespace Racha;
public partial class MainWindow
{
    bool actionPending;
    FileInfo? currentFile;
    void UpdateClipTitle(FileInfo f)
    {
        var title=Marks.Get(f).Title;
        ClipName.Text=ClipLibrary.Game(f)+"   ·   "+(title.Length>0?title:DisplayName(f));
        UpdateFavorite(f);
        ClipName.ToolTip=f.Name;
        ClipBytes.Text=FileSize(f.Length);
        ClipBytes.ToolTip=$"{f.Length:N0} bytes";
    }
    void RevealClip(string path)
    {
        try {Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"), "/select,\""+path+"\""){UseShellExecute=false});}
        catch(Exception ex){Notify(ex.Message,true);}
    }
    async void TagEditor(object sender,RoutedEventArgs e){if(currentFile!=null)await AssignGame(currentFile);}
    async void DeleteEditor(object sender,RoutedEventArgs e){if(currentFile!=null)await RemoveClip(currentFile);}
    bool ClipQuestion(FileInfo file,bool remove,out string game,bool naming=false)
    {
        game=ClipLibrary.Game(file);
        var win=new Window{Owner=this,Style=(Style)FindResource("Frame"),Width=460,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Title=remove?"Eliminar clip":naming?"Editar título":"Asignar juego"};
        win.SourceInitialized+=(_,_)=>Native.Rounded(win);
        var body=new StackPanel();
        win.Content=new Border{Child=body,Padding=new Thickness(25),BorderThickness=new Thickness(1),BorderBrush=(Brush)FindResource("Line"),CornerRadius=new CornerRadius(8)};
        body.Children.Add(new TextBlock{Text=remove?"¿Mover el clip a la papelera?":naming?"Editar título":"Asignar juego",FontWeight=FontWeights.SemiBold,FontSize=21});
        body.Children.Add(new TextBlock{Text=file.Name+"   ·   "+FileSize(file.Length),Margin=new Thickness(0,13,0,12),Style=(Style)FindResource("Secondary"),TextWrapping=TextWrapping.Wrap});
        var input=new TextBox{Text=naming?Marks.Get(file).Title:game==ClipLibrary.Unknown?"":game,Height=38,VerticalContentAlignment=VerticalAlignment.Center,MaxLength=72,
            Padding=new Thickness(8,0,8,0),CaretBrush=Brushes.White,Foreground=Brushes.White,Background=(Brush)FindResource("Panel"),BorderBrush=(Brush)FindResource("Line")};
        var list=new ComboBox{Margin=new Thickness(0,8,0,0),ItemsSource=libraryFiles.Select(e=>e.Game).Append(ClipLibrary.Unknown).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n=>n).ToList()};
        if(!remove){
            body.Children.Add(input);
            list.SelectionChanged+=(_,_)=>input.Text=list.SelectedItem as string??"";
            if(!naming && list.Items.Count>1){
                body.Children.Add(new TextBlock{Text="O elige uno de la biblioteca",Style=(Style)FindResource("Secondary"),Margin=new Thickness(0,10,0,0)});
                body.Children.Add(list);
            }
            win.ContentRendered+=(_,_)=>{input.Focus();input.SelectAll();};
        }else body.Children.Add(new TextBlock{Text="Solo se quitará este archivo. Los demás clips y recortes se conservarán.",TextWrapping=TextWrapping.Wrap});
        var controls=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,22,0,0)};
        var cancel=new Button{Content="Cancelar",Style=(Style)FindResource("Plain"),IsCancel=true,IsDefault=remove,Margin=new Thickness(0,0,12,0)};
        var ok=new Button{Content=remove?"Mover a la papelera":"Guardar",Style=(Style)FindResource("Primary"),IsDefault=!remove};
        if(remove)ok.Background=BrushOf("#FFADA5");
        ok.Click+=(_,_)=>win.DialogResult=true;
        controls.Children.Add(cancel);controls.Children.Add(ok);body.Children.Add(controls);
        var confirmed=win.ShowDialog()==true;
        game=naming?input.Text.Trim():ClipLibrary.Normalize(input.Text);
        return confirmed;
    }
    async Task AssignGame(FileInfo file)
    {
        if(actionPending || trimming!=null || openingClip || exiting)return;
        actionPending=true;
        if(playing)Pause();
        try {
            if(!ClipQuestion(file,false,out string game))return;
            await Task.Run(()=>ClipLibrary.SetGame(file,game));
            if(editorPath!=null){UpdateClipTitle(file);needReload=true;}
            else await RefreshClips();
            Notify("Juego guardado · "+game);
        }catch(Exception ex){Notify("No se pudo asignar el juego. "+ex.Message,true);}
        finally{actionPending=false;}
    }
    async Task RemoveClip(FileInfo f)
    {
        if(actionPending || trimming!=null || openingClip || exiting)return;
        actionPending=true;
        if(playing)Pause();
        try {
            if(!ClipQuestion(f,true,out _))return;
            if(editorPath!=null)CloseVideo();
            loadImages?.Cancel(); await imageTask;
            if(!exiting){
                await Trash.One(f,prefs.Folder);
                Notify("Clip enviado a la papelera.");
            }
        } catch(OperationCanceledException){}
        catch(Exception ex){Notify("No se pudo mover el clip a la papelera. "+ex.Message,true);}
        finally{actionPending=false;if(!exiting && editorPath==null)await RefreshClips();}
    }
}

internal static class Trash
{
    internal static Task One(FileInfo f,string folder)
    {
        long length=f.Length,stamp=f.LastWriteTimeUtc.Ticks;
        string key=MainWindow.CacheName(f);
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{
            try{
                var now=new FileInfo(f.FullName);
                if(!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),now.DirectoryName,StringComparison.OrdinalIgnoreCase)
                   || !now.Extension.Equals(".mp4",StringComparison.OrdinalIgnoreCase) || now.Name.StartsWith(".") ||
                   !now.Exists || now.Length!=length || now.LastWriteTimeUtc.Ticks!=stamp || (now.Attributes & FileAttributes.ReparsePoint)!=0 ||
                   new DriveInfo(Path.GetPathRoot(now.FullName)!).DriveType!=DriveType.Fixed)
                    throw new IOException("El clip ha cambiado o la unidad no admite esta operación.");
                Recycle(now.FullName);
                if(File.Exists(now.FullName))throw new IOException("Windows no pudo reciclar este archivo.");
                try{ClipLibrary.Forget(f);Marks.Set(f,new Mark());Storage.Drop(f.FullName);File.Delete(Path.Combine(Paths.Cache,key));}catch(Exception){}
                done.SetResult();
            }catch(Exception e){done.SetException(e);}
        }){IsBackground=true,Name="Racha · Papelera"};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();return done.Task;
    }
    // El sistema de archivos decide si se puede reciclar. Nunca hay un segundo intento con File.Delete sobre un vídeo.
    static void Recycle(string path)
    {
        Guid itemId=new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        var operation=(IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"),true)!)!;
        nint item=0;
        try{
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path,0,in itemId,out item));
            operation.SetOperationFlags(0x00080000|0x0040|0x0004|0x0010|0x0400|0x1000|0x4000);
            operation.DeleteItem(item,0);
            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out bool aborted);
            if(aborted)throw new OperationCanceledException();
        }finally{if(item!=0)Marshal.Release(item);Marshal.ReleaseComObject(operation);}
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateItemFromParsingName(string path,nint context,in Guid iid,out nint item);
    [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise();void Unadvise();void SetOperationFlags(uint flags);
        void SetProgressMessage();void SetProgressDialog();void SetProperties();void SetOwnerWindow();void ApplyPropertiesToItem();
        void ApplyPropertiesToItems();void RenameItem();void RenameItems();void MoveItem();void MoveItems();void CopyItem();void CopyItems();
        void DeleteItem(nint item,nint sink);void DeleteItems();void NewItem();void PerformOperations();void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
}
