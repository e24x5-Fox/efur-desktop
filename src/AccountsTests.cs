using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Efur.Desktop;

internal static class AccountsTests
{
    public static async Task Run(List<string> log,string directory)
    {
        void Check(bool ok,string name) { if(!ok)throw new Exception(name); log.Add("PASS "+name); }
        bool reject=false; int logouts=0;
        var handler=new TestHandler();
        handler.Handle=async request=>
        {
            string id;
            if(request.RequestUri!.AbsolutePath.EndsWith("/login"))
            {
                Check(!request.Headers.Contains("X-Parse-Session-Token"),"Adding account sends no previous account token");
                id=JsonNode.Parse(await request.Content!.ReadAsStringAsync()).S("username");
            }
            else
            {
                if(request.RequestUri.AbsolutePath.EndsWith("/logout"))logouts++;
                id=request.Headers.GetValues("X-Parse-Session-Token").Single().Replace("fake-","");
                if(reject)return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content=new StringContent("{\"code\":209,\"error\":\"invalid session\"}") };
            }
            var profile=new JsonObject { ["objectId"]=id,["username"]=id,["dn"]="Account "+id,["sessionToken"]="fake-"+id };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(profile.ToJsonString()) };
        };
        using var api=new EfurApi(handler,false);
        await api.Login("alpha","fake password",true); await api.Login("beta","fake password",true);
        Check(api.SavedAccounts().Count==2 && api.User.S("objectId")=="beta","Adding a second account retains the first");
        await api.ActivateAccount("alpha");
        Check(api.User.S("objectId")=="alpha" && logouts==0,"Account switching verifies identity without logging out");
        reject=true;
        try { await api.ActivateAccount("beta"); throw new Exception("Expected rejected switch"); } catch(ApiException ex) when(ex.Code==209) { }
        Check(api.User.S("objectId")=="alpha" && api.Token=="fake-alpha" && api.SignedIn,"Rejected switch restores previous active account");
        reject=false;
        var window=new MainWindow(false,false,api); window.SmokeAccounts(Path.Combine(directory,"accounts-wide.png"));
        Check(await window.SmokeAvatarCrop(),"Header avatar fills its square and clips rounded corners");
        api.ForgetAccount("beta"); Check(api.SavedAccounts().Count==1 && api.SignedIn,"Forgetting an inactive account keeps current login");
        string folder=Path.Combine(Path.GetTempPath(),"efur-accounts-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder); string path=Path.Combine(folder,"accounts.bin");
        try
        {
            var vault=new AccountVault(path);
            vault.Remember(SavedAccount.Create("synthetic-token-alpha",new JsonObject { ["objectId"]="alpha",["dn"]="Alpha" },true),true);
            vault.Remember(SavedAccount.Create("synthetic-token-beta",new JsonObject { ["objectId"]="beta" },true),true);
            Check(vault.Read().Accounts.Count==2 && vault.Read().ActiveUserId=="beta" && !Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("synthetic-token"),"Account vault encrypts both sessions with Windows DPAPI");
            vault.Deactivate(); Check(vault.Read().ActiveUserId is null && vault.Read().Accounts.Count==2,"Temporary login does not erase remembered accounts");
            vault.Remove("beta"); Check(vault.Read().Accounts.Single().UserId=="alpha","Removing one saved account preserves others");
            File.WriteAllText(path,"corrupt test data");
            try { vault.Read(); throw new Exception("Expected corrupt vault error"); } catch(System.ComponentModel.Win32Exception) { }
            Check(File.ReadAllText(path)=="corrupt test data","Corrupt vault remains unchanged");
        }
        finally { if(File.Exists(path))File.Delete(path); Directory.Delete(folder); }
    }
}

public partial class MainWindow
{
    internal void SmokeAccounts(string path)
    {
        UpdateAccount(); DesktopSnapshot(path);
        Palette.Apply("light"); DesktopSnapshot(Path.Combine(Path.GetDirectoryName(path)!,"accounts-light.png"),440,900);
        AnimateDrawer(true); DesktopSnapshot(Path.Combine(Path.GetDirectoryName(path)!,"accounts-light.png"),440,900);
        if(!Equals(AccountLabel.Foreground.ToString(),"#FFF6F3EB"))throw new Exception("Header lost photo contrast");
        Palette.Apply("dark");
    }
    internal async Task<bool> SmokeAvatarCrop()
    {
        var pixels=new byte[300*100*4];
        for(int y=0;y<100;y++) for(int x=0;x<300;x++) { int at=(y*300+x)*4; pixels[at+1]=(byte)(x>=100&&x<200?255:0); pixels[at+2]=(byte)(x<100||x>=200?255:0); pixels[at+3]=255; }
        DrawerAvatar.Source=BitmapSource.Create(300,100,96,96,PixelFormats.Bgra32,null,pixels,1200);
        MobileRoot.UpdateLayout();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        int width=(int)MobileRoot.ActualWidth, height=(int)MobileRoot.ActualHeight;
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32); bitmap.Render(MobileRoot);
        byte[] result=new byte[width*height*4]; bitmap.CopyPixels(result,width*4,0);
        var transform=DrawerAvatarFrame.TransformToAncestor(MobileRoot);
        var center=transform.Transform(new Point(45,5)); var corner=transform.Transform(new Point(0,0));
        int green=result[((int)center.Y*width+(int)center.X)*4+1];
        int cornerGreen=result[((int)corner.Y*width+(int)corner.X)*4+1];
        if(green<240 || cornerGreen>=240)throw new Exception($"Header crop: centerGreen={green}, cornerGreen={cornerGreen}");
        return true;
    }
}
