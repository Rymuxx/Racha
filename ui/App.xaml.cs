global using System;
global using System.Linq;
global using System.IO;
global using System.Diagnostics;
global using System.Collections.Generic;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Windows;
global using System.Windows.Media;
global using System.Windows.Input;
global using System.Windows.Controls;
global using System.Windows.Interop;
global using System.Windows.Threading;
global using System.Windows.Media.Imaging;
global using System.Runtime.InteropServices;
global using Forms = System.Windows.Forms;

namespace Racha;

public partial class App : Application
{
    Mutex? singleton;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
#if QA
        if (e.Args.Length == 2 && e.Args[0] == "--prueba-ui")
        {
            Paths.Probe = Path.GetFullPath(e.Args[1]);
            Directory.CreateDirectory(Paths.Probe);
        }
        else
#endif
        {
            if(int.TryParse(Environment.GetEnvironmentVariable("RACHA_WAIT_EXIT"),out int previous) && previous>0 && previous!=Environment.ProcessId){
                Environment.SetEnvironmentVariable("RACHA_WAIT_EXIT",null);
                try{using var process=Process.GetProcessById(previous);if(process.ProcessName=="Racha")process.WaitForExit(20000);}catch(ArgumentException){}catch(System.ComponentModel.Win32Exception){}
            }
            singleton = new Mutex(true, @"Local\Racha.Clips.1", out bool first);
            if (!first)
            {
                var ids=Process.GetProcessesByName("Racha").Where(p=>p.Id!=Environment.ProcessId).Select(p=>p.Id).ToHashSet();
                Native.EnumWindows((h,_)=>{
                    Native.GetWindowThreadProcessId(h,out int pid);
                    if(ids.Contains(pid)) Native.PostMessage(h,Native.Restore,IntPtr.Zero,IntPtr.Zero);
                    return true;
                },IntPtr.Zero);
                Shutdown();
                return;
            }
        }
        DispatcherUnhandledException += (_, a) =>
        {
            try { File.WriteAllText(Path.Combine(Paths.Root, "error.log"), a.Exception.ToString()); } catch {}
            if(Paths.Probe==null) MessageBox.Show(a.Exception.Message, "Racha", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
            a.Handled = true;
        };
        if(Paths.Probe==null && !Dependencies.Check()){Shutdown(1);return;}
        Profiles.BeforeVersion(typeof(App).Assembly.GetName().Version!);
        Paths.Prepare();
        bool trayOnly=Paths.Probe==null && e.Args.Contains("--bandeja");
#if QA
        trayOnly|=Paths.Probe!=null && File.Exists(Path.Combine(Paths.Root,"inicio-bandeja"));
#endif
        var appWindow=new MainWindow(trayOnly);
        MainWindow=appWindow;
        if(Paths.Probe==null && trayOnly){ appWindow.StartInTray(); return; }
        if(Paths.Probe!=null) {
            MainWindow.ShowActivated=false;
            MainWindow.WindowStartupLocation=WindowStartupLocation.Manual;
            MainWindow.Left=-20000;
#if QA
            if(File.Exists(Path.Combine(Paths.Root,"inicio-bandeja"))){appWindow.TrayProbe();return;}
#endif
        }
        MainWindow.Show();
    }
}
