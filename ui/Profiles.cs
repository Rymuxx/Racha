using System.Text.Json;
namespace Racha;
internal static class Profiles
{
    // Reemplazar el ejecutable nunca reemplaza los datos del usuario.
    static readonly string[] files=["ajustes.json","biblioteca.json","marcas.json","actualizaciones.json","guardados.json","vista.json"];
    internal static void BeforeVersion(Version version)
    {
        string root=Paths.Root;
        var folder=Path.Combine(root,"copias","antes-de-"+version.ToString(3));
        if(Directory.Exists(folder) || !files.Any(f=>File.Exists(Path.Combine(root,f))))return;
        var temp=folder+"."+Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(temp);
        foreach(var f in files){
            var src=Path.Combine(root,f);
            if(File.Exists(src))File.Copy(src,Path.Combine(temp,f));
        }
        Directory.Move(temp,folder);
    }
    internal static void Write<T>(string name,T data)
    {
        string path=Path.Combine(Paths.Root,name);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                JsonSerializer.Serialize(output,data);
            File.Move(temp,path,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static T Read<T>(string name) where T:new()
    {
        string path=Path.Combine(Paths.Root,name);
        if(!File.Exists(path))return new T();
        try{return JsonSerializer.Deserialize<T>(File.ReadAllText(path))??new T();}
        catch(JsonException){File.Copy(path,path+"."+Guid.NewGuid().ToString("N")+".bak");return new T();}
    }
}
internal sealed record Mark(string Title="",bool Favorite=false);
internal static class Marks
{
    static readonly object gate=new();
    static Dictionary<string,Mark>? records;
    static Dictionary<string,Mark> Items=>records??=new(Profiles.Read<Dictionary<string,Mark>>("marcas.json"),StringComparer.OrdinalIgnoreCase);
    public static Mark Get(FileInfo f){lock(gate)return Items.GetValueOrDefault(f.FullName)??new Mark();}
    public static void Set(FileInfo f,Mark value)
    {
        lock(gate){
            var updated=new Dictionary<string,Mark>(Items,StringComparer.OrdinalIgnoreCase);
            if(value==new Mark())updated.Remove(f.FullName);else updated[f.FullName]=value;
            Profiles.Write("marcas.json",updated);
            records=updated;
        }
    }
}
internal sealed class ViewOptions
{
    public bool Collapsed{get;set;}
    public int Order{get;set;}=5;
    public double Volume {get;set;}=.65;
    public bool Muted {get;set;}
}

