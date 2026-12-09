using System.IO;
using System.Text;
using Microsoft.Win32;

namespace Efur.Desktop;

internal interface IStartupEntry {string? Read();void Write(string command);void Delete();}
internal sealed class UserStartupEntry:IStartupEntry
{
    private const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run",Name="eFurDesktop";
    public string? Read(){using var key=Registry.CurrentUser.OpenSubKey(Key);return key?.GetValue(Name) as string;}
    public void Write(string command){using var key=Registry.CurrentUser.CreateSubKey(Key);key.SetValue(Name,command,RegistryValueKind.String);}
    public void Delete(){using var key=Registry.CurrentUser.OpenSubKey(Key,true);key?.DeleteValue(Name,false);}
}
internal sealed class WindowsStartup(string directory,IStartupEntry? storage=null)
{
    private readonly IStartupEntry entry=storage??new UserStartupEntry();
    internal bool Enabled=>entry.Read() is not null;
    internal static string Script(string exe,string? externalLauncher)
    {
        static string Ps(string s)=>"'"+s.Replace("'","''")+"'";
        if(externalLauncher is not null)
        {
            if(externalLauncher.Contains('%')||externalLauncher.Contains('"'))throw new ArgumentException("Недопустимый путь батника автозапуска.");
            return "$ErrorActionPreference='Stop'\r\n$launcher="+Ps(externalLauncher)+"\r\nStart-Process -FilePath $env:ComSpec -ArgumentList @('/d','/c',('call \"'+$launcher+'\" --startup')) -WindowStyle Hidden\r\n";
        }
        return "$ErrorActionPreference='Stop'\r\nStart-Process -FilePath "+Ps(exe)+" -ArgumentList '--startup'\r\n";
    }
    internal void Set(bool enabled,string exe,string? launcher)
    {
        if(!enabled){entry.Delete();return;}
        if(!Path.IsPathFullyQualified(exe))throw new ArgumentException("Для автозапуска нужен полный путь приложения.");
        string script=Path.Combine(directory,"launch-startup.ps1");Directory.CreateDirectory(directory);string body=Script(exe,launcher);
        if(!File.Exists(script)||File.ReadAllText(script)!=body)File.WriteAllText(script,body,new UTF8Encoding(true));
        string powershell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe");string command=$"\"{powershell}\" -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{script}\"";
        if(command.Length>260)throw new IOException("Слишком длинный путь для автозапуска Windows.");if(entry.Read()!=command)entry.Write(command);
    }
}
