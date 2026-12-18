using System.Text.Json;
using System.Text.RegularExpressions;

namespace Racha;
internal static class Storage
{
    record Saved(long Length,long Time);
    static readonly object gate=new();
    static string Owned=>Path.Combine(Paths.Root,"guardados.json");
    static Dictionary<string,Saved> Read()
    {
        if(!File.Exists(Owned))return new(StringComparer.OrdinalIgnoreCase);
        var data=JsonSerializer.Deserialize<Dictionary<string,Saved>>(File.ReadAllText(Owned));
        return data==null ? new(StringComparer.OrdinalIgnoreCase) : new(data,StringComparer.OrdinalIgnoreCase);
    }
    static void Write(Dictionary<string,Saved> items)
    {
        string tmp=Owned+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(tmp,JsonSerializer.Serialize(items)); File.Move(tmp,Owned,true);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    internal static void Remember(FileInfo f)
    {
        lock(gate){
            var files=Read();
            files[f.FullName]=new(f.Length,f.LastWriteTimeUtc.Ticks);
            Write(files);
        }
    }
    internal static void Drop(string path)
    {
        lock(gate){
            var files=Read();
            if(files.Remove(path))Write(files);
        }
    }
    internal static IEnumerable<FileInfo> List(string path)=>Directory.Exists(path)?
        new DirectoryInfo(path).EnumerateFiles("*.mp4",SearchOption.TopDirectoryOnly)
        .Where(f=>!f.Name.StartsWith(".") && !f.Name.EndsWith(".part.mp4",StringComparison.OrdinalIgnoreCase) && (f.Attributes & FileAttributes.ReparsePoint)==0):[];
    internal static async Task<(int count,bool over)> Enforce(Prefs p,string latest,Func<bool> cancel)
    {
        long limit=p.LimitGiB*1073741824L;
        var files=List(p.Folder).ToList();
        long sum=files.Sum(f=>f.Length);
        if(limit<=0 || sum<=limit || !p.AutoRecycle)return (0,limit>0 && sum>limit);
        Dictionary<string,Saved> owned;
        lock(gate)owned=Read();
        int n=0;
        foreach(var f in files.OrderBy(f=>f.LastWriteTimeUtc)){
            if(sum<=limit || cancel())break;
            if(Marks.Get(f).Favorite || f.FullName.Equals(latest,StringComparison.OrdinalIgnoreCase) || !owned.TryGetValue(f.FullName,out var r) ||
                !Regex.IsMatch(f.Name,@"^Racha \d{4}-\d\d-\d\d \d\d-\d\d-\d\d [a-fA-F0-9]{8}\.mp4$") ||
                f.Length!=r.Length || f.LastWriteTimeUtc.Ticks!=r.Time)continue;
            if(p.OnlyLong && await MediaTools.DurationAsync(f.FullName)<299.9)continue;
            if(cancel())break;
            await Trash.One(f,p.Folder);sum-=r.Length;n++;
        }
        return(n,sum>limit);
    }
}
public partial class MainWindow
{
    Task? cleanup;
    async Task<bool> TrackClip(string saved,string game,bool original)
    {
        try{
            await Task.Run(()=>{
                var f=new FileInfo(saved);
                if(!f.Exists)throw new IOException("No se encontró el vídeo.");
                ClipLibrary.SetGame(f,game);
                if(original)Storage.Remember(f);
            });
            return true;
        }catch(Exception ex){if(!exiting)Notify("Clip guardado. No se pudo registrar en la biblioteca. "+ex.Message,true);return false;}
    }
    void StartCleanup(Prefs p,string path)
    {
        if(cleanup?.IsCompleted==false || exiting)return;
        cleanup=ApplyLimit(p,path);
    }
    async Task ApplyLimit(Prefs p,string path)
    {
        try{
            var result=await Task.Run(()=>Storage.Enforce(p,path,()=>exiting || actionPending || editorPath!=null || openingClip || trimming!=null));
            if(exiting)return;
            if(result.count>0){
                needReload=true;
                if(IsActive && Library.IsVisible)await RefreshClips();
            }
            if(result.over)Notify("Límite de clips superado. Revisa Almacenamiento en Ajustes.",true);
            else if(result.count>0)Notify($"Clips enviados a la papelera por el límite de espacio · {result.count}");
        }catch(Exception ex){if(!exiting)Notify("No se pudo completar la limpieza. "+ex.Message,true);}
    }
}
