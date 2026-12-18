using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Racha;

public partial class MainWindow
{
    const int PerPage=12;
    int page;
    string? cacheChecked;
    CancellationTokenSource? loadImages;
    Task imageTask=Task.CompletedTask;
    List<FileInfo> pageFiles=new();

    async void RefreshClick(object sender, RoutedEventArgs e)=> await RefreshClips();
    async void Prev(object sender, RoutedEventArgs e){page--;await RefreshClips();}
    async void Next(object sender, RoutedEventArgs e){page++;await RefreshClips();}

    async Task RefreshClips()
    {
        needReload=false;
        loadImages?.Cancel();
        loadImages?.Dispose();
        loadImages=new();
        CancellationToken token=loadImages.Token;
        string folder=prefs.Folder;
        try
        {
            var data=await Task.Run(()=>{
                var dir=new DirectoryInfo(folder);
                var files=dir.Exists? dir.EnumerateFiles("*.mp4",SearchOption.TopDirectoryOnly).Where(f=>!f.Name.StartsWith(".racha-",StringComparison.OrdinalIgnoreCase) && f.Length>1024).OrderByDescending(f=>f.LastWriteTimeUtc).ToList() : new List<FileInfo>();
                if(cacheChecked!=folder && Directory.Exists(Paths.Cache) && dir.Exists && !token.IsCancellationRequested)
                {
                    try {
                        var keep=files.Select(CacheName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        foreach(string cached in Directory.EnumerateFiles(Paths.Cache,"*.jpg",SearchOption.TopDirectoryOnly))
                        {
                            if(token.IsCancellationRequested)break;
                            string name=Path.GetFileName(cached);
                            if(!keep.Contains(name) && Regex.IsMatch(name,@"^[A-F0-9]{64}\.jpg$"))File.Delete(cached);
                        }
                    } catch(IOException){} catch(UnauthorizedAccessException){}
                }
                long free=0;
                try { free=new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace; } catch {}
                return (files,free);
            },token);
            if (token.IsCancellationRequested) return;
            cacheChecked=folder;
            int count=data.files.Count;
            int pages=(count+PerPage-1)/PerPage;
            page=Math.Clamp(page,0,Math.Max(0,pages-1));
            PrevBtn.Visibility=NextBtn.Visibility=pages>1?Visibility.Visible:Visibility.Collapsed;
            PrevBtn.IsEnabled=page>0;
            NextBtn.IsEnabled=page<pages-1;
            PageNumber.Text=pages>1?$"{page+1} / {pages}":"";
            CountLabel.Text=count.ToString("N0");
            SpaceInfo.Text=(count==0?"":Prefs.Size(data.files.Sum(f=>(double)f.Length))+" en clips   ·   ")+Prefs.Size(data.free)+" libres";
            SpaceInfo.ToolTip=folder;
            Empty.Visibility=count==0?Visibility.Visible:Visibility.Collapsed;
            Gallery.Children.Clear();
            Scroller.ScrollToTop();
            pageFiles=data.files.Skip(page*PerPage).Take(PerPage).ToList();
            var items=pageFiles.Select(BuildCard).ToList();
            imageTask=FillGallery(items,token);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){Notify("No se pudo abrir la biblioteca. "+ex.Message,true);}
    }

    static string DisplayName(FileInfo file)
    {
        var match=Regex.Match(file.Name,@"^Racha (\d{4}-\d\d-\d\d) (\d\d)-(\d\d)-(\d\d) [a-fA-F0-9]{8}(.*)\.mp4$");
        if(!match.Success) return Path.GetFileNameWithoutExtension(file.Name);
        var g=match.Groups;
        string day=g[1].Value==DateTime.Today.ToString("yyyy-MM-dd")?"Hoy":g[1].Value==DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd")?"Ayer":DateTime.ParseExact(g[1].Value,"yyyy-MM-dd",null).ToString("d MMM yyyy");
        return $"{day}, {g[2]}:{g[3]}:{g[4]}{g[5]}";
    }
    static string CacheName(FileInfo f) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}")))+".jpg";
    record Card(FileInfo File,Image Image,TextBlock Duration);

    Card BuildCard(FileInfo file)
    {
        var image=new Image{Stretch=Stretch.UniformToFill};
        var stamp=new TextBlock {Text="--:--",Foreground=Brushes.White,FontSize=12,FontWeight=FontWeights.SemiBold};
        var box=new Grid { Background=BrushOf("#101215"), ClipToBounds=true, Height=152 };
        box.SizeChanged+=(_,e)=>{if (e.WidthChanged && e.NewSize.Width>1) box.Height=e.NewSize.Width*9/16;};
        box.Children.Add(image);
        box.Children.Add(new Border{
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,
            Background=BrushOf("#D20C0D10"),CornerRadius=new CornerRadius(5), Margin=new Thickness(9),
            Padding=new Thickness(7,2,7,3),Child=stamp
        });
        var caption=new Grid {Margin=new Thickness(13,11,13,13)};
        caption.Children.Add(new TextBlock { Text=DisplayName(file),FontSize=14,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,78,0),TextTrimming=TextTrimming.CharacterEllipsis});
        caption.Children.Add(new TextBlock { Text=Prefs.Size(file.Length),Foreground=BrushOf("#ABB1BB"),FontSize=12,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right});
        var contents=new StackPanel();
        contents.Children.Add(box);
        contents.Children.Add(caption);
        var edge=new Border {CornerRadius=new CornerRadius(9),Child=contents};
        edge.SizeChanged+=(_,e)=>{edge.Clip=new RectangleGeometry(new Rect(e.NewSize),9,9);};
        var button=new Button{
            Height=double.NaN,VerticalAlignment=VerticalAlignment.Top,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(0),
            Background=BrushOf("#1E2127"),Content=edge,ToolTip="Abrir y recortar  ·  "+file.Name,BorderThickness=new Thickness(1),BorderBrush=BrushOf("#30333B"),
            Margin=new Thickness(Gallery.Children.Count%3*5,0,(2-Gallery.Children.Count%3)*5,16)
        };
        button.MouseEnter+=(_,_)=>button.BorderBrush=BrushOf("#B6E878");
        button.MouseLeave+=(_,_)=>button.BorderBrush=BrushOf("#30333B");
        button.Click+=async (_,_)=> await Edit(file);
        Gallery.Children.Add(button);
        return new Card(file,image,stamp);
    }

    async Task FillGallery(List<Card> cards,CancellationToken token)
    {
        foreach(var c in cards)
        {
            if(token.IsCancellationRequested) return;
            try
            {
                var f=c.File;
                var sec=await MediaTools.DurationAsync(f.FullName);
                token.ThrowIfCancellationRequested();
                c.Duration.Text=Time(Math.Ceiling(sec-0.09));
                var jpg=Path.Combine(Paths.Cache,CacheName(f));
                if(!File.Exists(jpg)) await MediaTools.ThumbnailAsync(f.FullName,jpg,token);
                token.ThrowIfCancellationRequested();
                var bmp=new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption=BitmapCacheOption.OnLoad;
                bmp.UriSource=new Uri(jpg);
                bmp.EndInit(); bmp.Freeze();
                c.Image.Source=bmp;
            }
            catch(OperationCanceledException){return;}
            catch(Exception ex){ c.Image.ToolTip=ex.Message; }
        }
    }
}
