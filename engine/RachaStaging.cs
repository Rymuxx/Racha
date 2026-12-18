using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

// La biblioteca solo contiene entregas finales. Preferimos la misma unidad para
// publicar cada MP4 mediante un único renombrado, sin copiar otra vez el vídeo.
internal static class RachaStaging
{
    internal static string ForFolder(string folder)
    {
        var clips=new DirectoryInfo(Path.GetFullPath(folder));
        var profile=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(string.IsNullOrEmpty(profile))throw new IOException("Windows no proporcionó la carpeta temporal de Racha.");
        var local=Path.Combine(profile,"Racha","temporales");
        static bool Same(string a,string b)=>string.Equals(Path.TrimEndingDirectorySeparator(a),
            Path.TrimEndingDirectorySeparator(b),StringComparison.OrdinalIgnoreCase);
        if(!Same(clips.Root.FullName,Path.GetPathRoot(local)!) && clips.Parent is { } parent)
        {
            // Si el usuario elige otra unidad, evitar llenar la unidad del sistema.
            string id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile)))[..16];
            string adjacent=Path.Combine(parent.FullName,".Racha-temporales-"+id);
            if(!Same(adjacent,clips.FullName)){
                try{return Prepare(adjacent,true);}
                catch(UnauthorizedAccessException){}
                catch(IOException){}
            }
        }
        if(Same(local,clips.FullName))local=Path.Combine(profile,"Racha","temporales-aux");
        return Prepare(local,false);
    }

    static string Prepare(string path,bool hide)
    {
        bool existed=Directory.Exists(path);
        var directory=Directory.CreateDirectory(path);
        if((directory.Attributes & FileAttributes.ReparsePoint)!=0)
            throw new IOException("La carpeta temporal no puede ser un enlace.");
        if(hide && !existed)directory.Attributes|=FileAttributes.Hidden;
        return directory.FullName;
    }
}
