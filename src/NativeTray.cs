using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Efur.Desktop;

internal sealed class NativeTray:IDisposable
{
    private const int Callback=0x8000+19;
    private readonly HwndSource source;
    private NotifyData data;
    private readonly Action open,menu;
    private readonly uint explorerRestart;
    private Action? notificationClick;
    internal bool Available { get; private set; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct NotifyData
    {
        public uint Size;public IntPtr Window;public uint Id,Flags,Message;public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Tip;
        public uint State,StateMask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string InfoTitle;
        public uint InfoFlags;public Guid Guid;public IntPtr BalloonIcon;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,EntryPoint="Shell_NotifyIconW")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool Notify(uint message,ref NotifyData data);
    [DllImport("user32.dll")]private static extern IntPtr SendMessage(IntPtr hwnd,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr LoadIcon(IntPtr module,IntPtr name);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool SetForegroundWindow(IntPtr hwnd);
    internal NativeTray(Window window,Action open,Action menu)
    {
        this.open=open;this.menu=menu;var hwnd=new WindowInteropHelper(window).EnsureHandle();source=HwndSource.FromHwnd(hwnd)??throw new InvalidOperationException("Не удалось создать значок в трее.");
        IntPtr icon=SendMessage(hwnd,0x7f,new IntPtr(2),IntPtr.Zero);if(icon==IntPtr.Zero)icon=SendMessage(hwnd,0x7f,IntPtr.Zero,IntPtr.Zero);if(icon==IntPtr.Zero)icon=LoadIcon(IntPtr.Zero,new IntPtr(32512));
        data=new(){Size=(uint)Marshal.SizeOf<NotifyData>(),Window=hwnd,Id=1,Flags=0x87,Message=Callback,Icon=icon,Tip="eFur Desktop",Info="",InfoTitle=""};explorerRestart=RegisterWindowMessage("TaskbarCreated");source.AddHook(Hook);Add();
    }
    private void Add(){Available=Notify(0,ref data);if(Available){data.Version=4;Notify(4,ref data);}}
    private IntPtr Hook(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled)
    {
        if((uint)message==explorerRestart){Add();return IntPtr.Zero;}
        if(message!=Callback)return IntPtr.Zero;int code=(int)(l.ToInt64()&0xffff);handled=true;
        if(code==0x405){var action=notificationClick;notificationClick=null;(action??open)();}
        else if(code is 0x202 or 0x203 or 0x400 or 0x401)open();else if(code is 0x205 or 0x7b){SetForegroundWindow(hwnd);menu();}return IntPtr.Zero;
    }
    internal static string NotificationText(string value,int maximum)
    {value=value.Replace("\0","");if(value.Length<=maximum)return value;int length=maximum;if(length>0&&char.IsHighSurrogate(value[length-1]))length--;return value[..length];}
    internal bool ShowNotification(string title,string body,Action activate,bool sound)
    {
        if(!Available)return false;
        var balloon=data;balloon.Flags=0x10;balloon.Info="";Notify(1,ref balloon);
        balloon.InfoTitle=NotificationText(title,63);balloon.Info=NotificationText(body,255);balloon.InfoFlags=(uint)(1|0x80|(sound?0:0x10));balloon.Version=10000;
        bool accepted=Notify(1,ref balloon);if(accepted)notificationClick=activate;return accepted;
    }
    public void Dispose(){Notify(2,ref data);Available=false;source.RemoveHook(Hook);}
}
