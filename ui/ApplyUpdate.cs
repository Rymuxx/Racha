using System.Security.Cryptography;

namespace Racha;
public partial class MainWindow
{
    async Task ApplyUpdateAsync(string stagedFile,string target,string hash)
    {
        if(exiting || editorPath!=null || state!=Phase.Off || engine!=null || trimming!=null || openingClip || actionPending)
            throw new UpdateProblem("Espera a que termine la operación en curso.");
        if(!Path.IsPathFullyQualified(target) || !string.Equals(Path.GetDirectoryName(stagedFile),Path.GetDirectoryName(target),StringComparison.OrdinalIgnoreCase) ||
           !string.Equals(Paths.Origin,target,StringComparison.OrdinalIgnoreCase) || (File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0 ||
           FileVersionInfo.GetVersionInfo(target).ProductName!="Racha")
            throw new UpdateProblem("Abre el ejecutable original de Racha para actualizar.");
        string backup=target+"."+Guid.NewGuid().ToString("N")+".anterior";
        IsEnabled=false;
        try{
            await using(var stream=new FileStream(stagedFile,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,65536,true)){
                var actual=await SHA256.HashDataAsync(stream,updatesStop.Token);
                if(!CryptographicOperations.FixedTimeEquals(actual,Convert.FromHexString(hash)))throw new UpdateProblem("El archivo cambió tras la descarga.");
                if(exiting || state!=Phase.Off)throw new OperationCanceledException();
                var info=FileVersionInfo.GetVersionInfo(stagedFile);
                var version=new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart);
                if(info.ProductName!="Racha" || version!=offered?.Version || version<=Installed)throw new UpdateProblem("La versión del archivo no coincide con la publicada.");
                Profiles.BeforeVersion(version);
                File.Replace(stagedFile,target,backup);
            }
            try{
                var pi=new ProcessStartInfo(target){ UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(target)! };
                pi.Environment["RACHA_WAIT_EXIT"]=Environment.ProcessId.ToString();
                if(!IsVisible || WindowState==WindowState.Minimized)pi.ArgumentList.Add("--bandeja");
                using var process=Process.Start(pi)??throw new IOException("No se pudo iniciar Racha.");
            }catch{File.Replace(backup,target,null);throw;}
            ReleaseClient.Discard(backup);
            Close();
        }finally{if(!exiting)IsEnabled=true;}
    }
}

static class Dependencies
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint LoadLibraryExW(string path,nint file,uint flags);
    [DllImport("kernel32.dll")]static extern bool FreeLibrary(nint module);
    internal static bool Check()
    {
        foreach(string name in new[]{"msvcp140.dll","vcruntime140_1.dll","vcruntime140.dll"}){
            nint handle=LoadLibraryExW(name,0,0x800);
            if(handle==0){
                if(MessageBox.Show("Para capturar y recortar vídeo hace falta Microsoft Visual C++ x64. ¿Abrir la página oficial de Microsoft? Instala la versión x64 y vuelve a abrir Racha.","Falta un componente de Windows",MessageBoxButton.YesNo,MessageBoxImage.Information)==MessageBoxResult.Yes)
                    Process.Start(new ProcessStartInfo("https://learn.microsoft.com/es-es/cpp/windows/latest-supported-vc-redist"){UseShellExecute=true});
                return false;
            }
            FreeLibrary(handle);
        }
        return true;
    }
}
