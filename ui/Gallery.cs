using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
namespace Racha;

public partial class MainWindow
{
    const int PerPage=12;
    int page;
    CancellationTokenSource? loadImages;
    Task imageTask=Task.CompletedTask;
    List<FileInfo> pageFiles=[];
    sealed record Entry(FileInfo File,string Game);
    sealed record Filter(string? Name,int Count) {
        public override string ToString()=>Name??"Todos los juegos";
    }
    List<Entry> libraryFiles=[];
    string? cacheChecked;
    long? freeSpace;
    bool filling,openingClip;
    readonly Dictionary<string,double> durations=new();
    readonly Dictionary<string,WeakReference<BitmapImage>> photos=new();
    internal static string FileSize(long bytes)=> bytes switch{
        >=1073741824=>$"{bytes/1073741824d:0.##} GiB",
        >=1048576=>$"{bytes/1048576d:0.#} MiB",
        _=>$"{bytes/1024d:0.#} KiB"
    };
    void InitGallery()
    {
        filling=true;
        ClipOrder.ItemsSource=new[]{"Por juego","Más recientes","Más antiguos","Mayor tamaño","Menor tamaño","Por fecha y juego"};
        ClipOrder.SelectedIndex=0;
        filling=false;
        Gallery.SizeChanged+=(_,e)=>{if(e.WidthChanged) ResizeTiles();};
        SizeChanged+=(_,e)=>{
            FolderCaption.Visibility=e.NewSize.Width<922?Visibility.Collapsed:Visibility.Visible;
            EmptyArt.Visibility=e.NewSize.Height<525?Visibility.Collapsed:Visibility.Visible;
            GameFilter.Width=Math.Clamp(e.NewSize.Width-650,130,220);
        };
    }
    void ResizeTiles()
    {
        int n=Math.Clamp((int)(Gallery.ActualWidth/300),2,6);
        foreach(var grid in Gallery.Children.OfType<UniformGrid>())
            if(grid.Columns!=n)grid.Columns=n;
    }
    async void RefreshClick(object sender,RoutedEventArgs e)=> await RefreshClips();
    void Prev(object sender, RoutedEventArgs e) {page--; DrawGallery();}
    void Next(object sender, RoutedEventArgs e) {page++; DrawGallery();}
    void ArrangeLibrary(object sender, SelectionChangedEventArgs e)
    {
        if(filling || !booted || exiting)return;
        page=0;
        DrawGallery();
    }
    CancellationToken CancelImages()
    {
        loadImages?.Cancel(); loadImages?.Dispose(); loadImages=new();
        return loadImages.Token;
    }
    async Task RefreshClips()
    {
        if(exiting)return;
        if(!Library.IsVisible || WindowState==WindowState.Minimized){needReload=true;return;}
        needReload=false;
        var token=CancelImages();
        string folder=prefs.Folder;
        bool clean=cacheChecked!=folder;
        try
        {
            var data=await Task.Run(()=>{
                var dir=new DirectoryInfo(folder);
                var files=new List<Entry>();
                if(dir.Exists)foreach(var f in dir.EnumerateFiles("*.mp4",SearchOption.TopDirectoryOnly)){
                    token.ThrowIfCancellationRequested();
                    if(f.Name.StartsWith(".racha-",StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".part.mp4",StringComparison.OrdinalIgnoreCase)
                       || f.Length<=1024 || (f.Attributes & FileAttributes.ReparsePoint)!=0)continue;
                    files.Add(new(f,ClipLibrary.Game(f)));
                }
                if(clean && Directory.Exists(Paths.Cache) && dir.Exists)
                {
                    try {
                        var keep=files.Select(e=>CacheName(e.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        foreach(string cached in Directory.EnumerateFiles(Paths.Cache,"*.jpg",SearchOption.TopDirectoryOnly)){
                            token.ThrowIfCancellationRequested();
                            string name=Path.GetFileName(cached);
                            if(!keep.Contains(name) && Regex.IsMatch(name,@"^[A-F0-9]{64}\.jpg$"))File.Delete(cached);
                        }
                    } catch(IOException){} catch(UnauthorizedAccessException){}
                }
                long? free=null;
                try { free=new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace; } catch {}
                return (files,free);
            },token);
            if(token.IsCancellationRequested || exiting)return;
            string? before=clean?null:(GameFilter.SelectedItem as Filter)?.Name;
            if(clean || durations.Count>256){durations.Clear();photos.Clear();}
            cacheChecked=folder; libraryFiles=data.files; freeSpace=data.free;
            var options=new List<Filter>{new(null,libraryFiles.Count)};
            options.AddRange(libraryFiles.GroupBy(f=>f.Game,StringComparer.OrdinalIgnoreCase)
                .OrderBy(g=>g.Key==ClipLibrary.Unknown).ThenBy(g=>g.Key,StringComparer.CurrentCultureIgnoreCase)
                .Select(g=>new Filter(g.Key,g.Count())));
            filling=true;
            GameFilter.ItemsSource=options;
            GameFilter.SelectedIndex=Math.Max(0,options.FindIndex(o=>string.Equals(o.Name,before,StringComparison.OrdinalIgnoreCase)));
            filling=false;
            DrawGallery();
        }
        catch(OperationCanceledException){}
        catch(Exception ex){Notify("No se pudo abrir la biblioteca. "+ex.Message,true);}
        finally{filling=false;}
    }
    void DrawGallery()
    {
        if(exiting || editorPath!=null || WindowState==WindowState.Minimized){needReload=true;return;}
        var token=CancelImages();
        string? selected=(GameFilter.SelectedItem as Filter)?.Name;
        GameFilter.ToolTip=selected??"Filtrar por juego";
        var filtered=selected==null?libraryFiles:libraryFiles.Where(e=>string.Equals(selected,e.Game,StringComparison.OrdinalIgnoreCase)).ToList();
        bool byDate=ClipOrder.SelectedIndex==5,grouped=ClipOrder.SelectedIndex==0 || byDate;
        string GroupName(Entry e){
            if(!byDate)return e.Game;
            var day=e.File.LastWriteTime.Date;
            string date=day==DateTime.Today?"Hoy":day==DateTime.Today.AddDays(-1)?"Ayer":day.ToString("d MMMM yyyy");
            return date+"    ·    "+e.Game;
        }
        var ordered=ClipOrder.SelectedIndex switch{
            5=>filtered.OrderByDescending(e=>e.File.LastWriteTime.Date).ThenBy(e=>e.Game,StringComparer.CurrentCultureIgnoreCase).ThenByDescending(e=>e.File.LastWriteTimeUtc),
            0=>filtered.OrderBy(e=>e.Game==ClipLibrary.Unknown).ThenBy(e=>e.Game,StringComparer.CurrentCultureIgnoreCase).ThenByDescending(e=>e.File.LastWriteTimeUtc),
            2=>filtered.OrderBy(e=>e.File.LastWriteTimeUtc),
            3=>filtered.OrderByDescending(e=>e.File.Length),
            4=>filtered.OrderBy(e=>e.File.Length),
            _=>filtered.OrderByDescending(e=>e.File.LastWriteTimeUtc)
        };
        int count=filtered.Count,pages=(count+PerPage-1)/PerPage;
        page=Math.Clamp(page,0,Math.Max(0,pages-1));
        PrevBtn.Visibility=NextBtn.Visibility=pages>1?Visibility.Visible:Visibility.Collapsed;
        PrevBtn.IsEnabled=page>0;NextBtn.IsEnabled=page<pages-1;
        PageNumber.Text=pages>1?$"{page+1} / {pages}":"";
        var sum=FileSize(filtered.Sum(e=>e.File.Length));
        CountLabel.Text=count.ToString("N0");
        CountLabel.ToolTip=selected??"Todos los clips";
        SpaceInfo.Text=(count==0?"":sum+(selected==null?" en clips":" del juego"))+(freeSpace.HasValue?(count==0?"":"   ·   ")+FileSize(freeSpace.Value)+" libres":"");
        SpaceInfo.ToolTip=prefs.Folder;
        Empty.Visibility=count==0?Visibility.Visible:Visibility.Collapsed;
        Gallery.Children.Clear(); Scroller.ScrollToTop();
        var chunk=ordered.ThenBy(e=>e.File.Name).Skip(page*PerPage).Take(PerPage).ToList();
        pageFiles=chunk.Select(e=>e.File).ToList();
        List<Card> items=[];
        var totals=grouped?filtered.GroupBy(GroupName,StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,g=>(Count:g.Count(),Size:g.Sum(e=>e.File.Length)),StringComparer.OrdinalIgnoreCase):null;
        foreach(var g in chunk.GroupBy(e=>grouped?GroupName(e):"",StringComparer.OrdinalIgnoreCase)){
            if(grouped){
                var all=totals![g.Key];
                var head=new DockPanel{Margin=new Thickness(1,1,7,12)};
                var title=new TextBlock{Text=g.Key,FontWeight=FontWeights.SemiBold,FontSize=16,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
                var summary=new TextBlock{Text=$"{all.Count} {(all.Count==1?"clip":"clips")}   ·   {FileSize(all.Size)}",Style=(Style)FindResource("Secondary")};
                DockPanel.SetDock(summary,Dock.Right);
                head.Children.Add(summary); head.Children.Add(title);
                Gallery.Children.Add(head);
            }
            var grid=new UniformGrid{Columns=3,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(-5,0,0,grouped?5:0)};
            Gallery.Children.Add(grid);
            foreach(var e in g)items.Add(BuildCard(grid,e,grouped));
        }
        ResizeTiles();
        imageTask=FillGallery(items,token);
    }

    static string DisplayName(FileInfo file)
    {
        var match=Regex.Match(file.Name,@"^Racha (\d{4}-\d\d-\d\d) (\d\d)-(\d\d)-(\d\d) [a-fA-F0-9]{8}(.*)\.mp4$");
        if(!match.Success || !DateTime.TryParseExact(match.Groups[1].Value,"yyyy-MM-dd",null,System.Globalization.DateTimeStyles.None,out var date))
            return Path.GetFileNameWithoutExtension(file.Name);
        var g=match.Groups;
        string day=date==DateTime.Today?"Hoy":date==DateTime.Today.AddDays(-1)?"Ayer":date.ToString("d MMM yyyy");
        return $"{day}, {g[2]}:{g[3]}:{g[4]}{g[5]}";
    }
    internal static string CacheName(FileInfo f)=> Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}")))+".jpg";
    record Card(FileInfo File,Image Image,TextBlock Duration,string Key);
    Button CardAction(string glyph,string label)
    {
        var b=new Button{Content=glyph,ToolTip=label,Style=(Style)FindResource("Plain"),
            FontFamily=new FontFamily("Segoe Fluent Icons"),Width=32,Height=34,FontSize=14,Padding=new Thickness(0)};
        AutomationProperties.SetName(b,label);
        return b;
    }
    Card BuildCard(UniformGrid grid,Entry entry,bool grouped)
    {
        var file=entry.File;
        var image=new Image{Stretch=Stretch.UniformToFill};
        var stamp=new TextBlock {Text="--:--",Foreground=Brushes.White,FontSize=12,FontWeight=FontWeights.SemiBold};
        var box=new Grid { Background=(Brush)FindResource("Bg"), ClipToBounds=true, Height=148 };
        box.SizeChanged+=(_,e)=>{if (e.WidthChanged && e.NewSize.Width>1)box.Height=Math.Round(e.NewSize.Width*9/16);};
        box.Children.Add(image);
        box.Children.Add(new Border{
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,
            Background=BrushOf("#E0101114"),CornerRadius=new CornerRadius(5), Margin=new Thickness(9),
            Padding=new Thickness(7,2,7,3),Child=stamp
        });
        var caption=new StackPanel {Margin=new Thickness(13,10,106,11)};
        var display=DisplayName(file);
        caption.Children.Add(new TextBlock{Text=grouped?display:entry.Game,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
        var sub=new TextBlock{Margin=new Thickness(0,4,0,0),TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12,Foreground=(Brush)FindResource("Pale")};
        sub.Inlines.Add(new System.Windows.Documents.Run(FileSize(file.Length)){Foreground=(Brush)FindResource("Accent"),FontWeight=FontWeights.SemiBold});
        if(!grouped)sub.Inlines.Add("   ·   "+display);
        caption.Children.Add(sub);
        var contents=new StackPanel();contents.Children.Add(box);contents.Children.Add(caption);
        var edge=new Border {CornerRadius=new CornerRadius(8),Child=contents};
        edge.SizeChanged+=(_,e)=>{edge.Clip=new RectangleGeometry(new Rect(e.NewSize),8,8);};
        var button=new Button{
            Height=double.NaN,VerticalAlignment=VerticalAlignment.Top,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(0),
            Background=(Brush)FindResource("Panel"),Content=edge,ToolTip=$"{entry.Game}   ·   {file.Length:N0} bytes\n{file.Name}",BorderThickness=new Thickness(1),BorderBrush=(Brush)FindResource("Line")
        };
        AutomationProperties.SetName(button,$"Abrir {entry.Game}, {display}, {FileSize(file.Length)}");
        button.MouseEnter+=(_,_)=>button.BorderBrush=(Brush)FindResource("Accent");
        button.MouseLeave+=(_,_)=>button.BorderBrush=(Brush)FindResource("Line");
        button.Click+=async (_,_)=> await Edit(file);
        button.PreviewKeyDown+=async (_,e)=>{if(e.Key==Key.Delete && !e.IsRepeat){e.Handled=true;await RemoveClip(file);}};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,6,14)};
        var tag=CardAction("\uE8EC","Asignar juego");
        tag.Click+=async (_,_)=>await AssignGame(file);
        var folder=CardAction("\uE8DA","Mostrar en la carpeta");
        folder.Click+=(_,_)=>RevealClip(file.FullName);
        var del=CardAction("\uE74D","Mover a la papelera");
        del.Foreground=BrushOf("#F1A6A1");
        del.Click+=async (_,_)=>await RemoveClip(file);
        actions.Children.Add(tag);actions.Children.Add(folder);actions.Children.Add(del);
        var tile=new Grid{Margin=new Thickness(6,0,6,15),VerticalAlignment=VerticalAlignment.Top};
        tile.Children.Add(button);tile.Children.Add(actions);
        grid.Children.Add(tile);
        return new Card(file,image,stamp,CacheName(file));
    }
    async Task FillGallery(List<Card> cards,CancellationToken token)
    {
        foreach(var c in cards){
            if(token.IsCancellationRequested)return;
            try {
                var f=c.File;
                if(!durations.TryGetValue(c.Key,out var sec)){
                    sec=await MediaTools.DurationAsync(f.FullName);
                    token.ThrowIfCancellationRequested();
                    durations[c.Key]=sec;
                }
                c.Duration.Text=Time(Math.Ceiling(sec-0.09));
                if(!photos.TryGetValue(c.Key,out var cached) || !cached.TryGetTarget(out var bmp)){
                    var jpg=Path.Combine(Paths.Cache,c.Key);
                    if(!File.Exists(jpg))await MediaTools.ThumbnailAsync(f.FullName,jpg,token);
                    token.ThrowIfCancellationRequested();
                    bmp=await Task.Run(()=>{
                        var b=new BitmapImage();
                        using var stream=File.OpenRead(jpg);
                        b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;
                        b.StreamSource=stream;b.EndInit();b.Freeze();
                        return b;
                    },token);
                    token.ThrowIfCancellationRequested();
                    photos[c.Key]=new(bmp);
                }
                c.Image.Source=bmp;
            } catch(OperationCanceledException){return;}
            catch(Exception ex){c.Image.ToolTip=ex.Message;}
        }
    }
}
