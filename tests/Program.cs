using System.Security.Cryptography;
using System.Text.Json;
using Racha;

static void Check(bool test) { if(!test)throw new Exception("Fallo en la comprobación de actualización."); }
var old=new Version(2,0,0);
var current=new Version(2,1,0);
var bytes="Racha"u8.ToArray();
var hash=Convert.ToHexString(SHA256.HashData(bytes));
var metadata=JsonSerializer.SerializeToElement(new{
    draft=false,prerelease=false,tag_name="v2.1.0",body="Prueba",
    assets=new[]{ new {name="Racha-Portable.exe",state="uploaded",id=1,size=bytes.Length,
        url="https://api.github.com/repos/Rymuxx/Racha/releases/assets/1",
        browser_download_url="https://github.com/Rymuxx/Racha/releases/download/v2.1.0/Racha-Portable.exe",
        digest="sha256:"+hash} }
});
var candidate=ReleaseClient.Parse(metadata,old);
Check(candidate?.Version==current);
Check(ReleaseClient.Parse(metadata,current)==null);
Check(ReleaseClient.Parse(metadata,new Version(2,2,0))==null);
Check(!ReleaseClient.SafeRedirect(new Uri("http://release-assets.githubusercontent.com/github-production-release-asset/a")));
Check(!ReleaseClient.SafeRedirect(new Uri("https://release-assets.githubusercontent.com.example.org/github-production-release-asset/a")));
Check(!ReleaseClient.SafeRedirect(new Uri("https://release-assets.githubusercontent.com/other/a")));
Check(ReleaseClient.SafeRedirect(new Uri("https://release-assets.githubusercontent.com/github-production-release-asset/a")));
var progress=new Progress<int>();
await ReleaseClient.CopyAssetAsync(new MemoryStream(bytes),Stream.Null,candidate!,progress,default);
foreach(var bad in new byte[][] { bytes[..^1],new byte[bytes.Length],new byte[bytes.Length+1] }){
    bool rejected=false;
    try{await ReleaseClient.CopyAssetAsync(new MemoryStream(bad),Stream.Null,candidate!,progress,default);}
    catch(UpdateProblem){rejected=true;}
    Check(rejected);
}
try{
    var video=Path.Combine(Paths.Root,"clip.mp4");
    File.WriteAllBytes(video,bytes);
    Profiles.Write("ajustes.json",new{Seconds=300,Codec="av1",AnotherField=42});
    Profiles.Write("biblioteca.json",new Dictionary<string,string>{{video,"Juego"}});
    Profiles.BeforeVersion(current);
    Profiles.Write("ajustes.json",new{Seconds=600});
    Profiles.BeforeVersion(current);
    var backup=Path.Combine(Paths.Root,"copias","antes-de-2.1.0");
    var snapshot=JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(File.ReadAllText(Path.Combine(backup,"ajustes.json")))!;
    Check(snapshot["Seconds"].GetInt32()==300 && snapshot["AnotherField"].GetInt32()==42);
    Check(File.Exists(Path.Combine(backup,"biblioteca.json")) && !File.Exists(Path.Combine(backup,"clip.mp4")));
    Check(File.ReadAllBytes(video).SequenceEqual(bytes));
    var target=Path.Combine(Paths.Root,"Racha.exe");
    var staged=target+".tmp";
    var previous=target+".anterior";
    File.WriteAllText(target,"anterior");
    File.WriteAllBytes(staged,new byte[bytes.Length]);
    try{
        await ReleaseClient.ReplaceVerifiedAsync(staged,target,previous,hash,default,()=>throw new Exception());
        throw new Exception("Se aceptó una actualización alterada.");
    }catch(UpdateProblem){}
    Check(File.ReadAllText(target)=="anterior" && !File.Exists(previous));
    File.WriteAllBytes(staged,bytes);
    try{
        await ReleaseClient.ReplaceVerifiedAsync(staged,target,previous,hash,default,()=>throw new InvalidOperationException());
        throw new Exception("No se propagó el fallo de arranque.");
    }catch(InvalidOperationException){}
    Check(File.ReadAllText(target)=="anterior");
    File.WriteAllBytes(staged,bytes);
    bool launched=false;
    await ReleaseClient.ReplaceVerifiedAsync(staged,target,previous,hash,default,()=>{
        Check(File.ReadAllBytes(target).SequenceEqual(bytes));
        launched=true;
    });
    Check(launched && File.ReadAllText(previous)=="anterior" && !File.Exists(staged));
}finally{Directory.Delete(Paths.Root,true);}
Console.WriteLine("Verificados versiones, origen, integridad, copia de ajustes y conservación del vídeo.");

namespace Racha{
    static class Paths {
        public static string? Probe=>null;
        public static readonly string Root=Directory.CreateTempSubdirectory("racha-test-").FullName;
    }
}
