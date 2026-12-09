using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Efur.Desktop;

public partial class MainWindow
{
    internal static async Task RunProofingTests(List<string> log,string directory)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);log.Add("PASS "+name);}
        var window=new MainWindow(false);
        try
        {
            var box=window.Proofread(new TextBox { AcceptsReturn=true,Text="превет\nмир" });
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-20000;window.Top=-20000;window.ShowActivated=false;window.ShowInTaskbar=false;window.FeedPanel.Children.Add(box);window.Show();await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            window.preferences.SpellingLanguage="ru-RU";TextProofing.Apply(box);
            var error=box.GetSpellingError(0);
            Check(SpellCheck.GetIsEnabled(box)&&error is not null&&error.Suggestions.Contains("привет"),"Russian misspelling has native correction suggestions");
            Check(box.Text=="превет\nмир","Checking never automatically rewrites the user's text");
            box.Select(7,3);TextProofing.BuildMenu(box,0);Check(box.SelectionStart==7&&box.SelectionLength==3,"Opening spelling menu preserves the current text selection");
            var correction=box.ContextMenu!.Items.OfType<MenuItem>().Single(item=>item.Header?.ToString()=="привет");correction.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Check(box.Text=="привет\nмир","Selecting a correction replaces only the wrong word and preserves the rest");box.Undo();Check(box.Text=="превет\nмир","Spelling correction can be undone normally");
            Check(box.ContextMenu.Items.OfType<MenuItem>().Where(item=>item.Command is not null).All(item=>ReferenceEquals(item.CommandTarget,box)),"Edit actions target the original editor in the themed menu");
            TextProofing.BuildMenu(box,7);Check(!box.ContextMenu.Items.OfType<MenuItem>().Any(item=>item.Header?.ToString()=="привет"),"Opening the menu on a correct word clears old correction suggestions");
            window.preferences.SpellingLanguage="en-US";box.Text="helo world";TextProofing.Apply(box);error=box.GetSpellingError(0);Check(error is not null&&error.Suggestions.Contains("hello"),"English misspelling offers hello from the Windows dictionary");
            window.preferences.SpellingLanguage="auto";TextProofing.Apply(box);Check(box.Language.IetfLanguageTag.Equals(System.Windows.Input.InputLanguageManager.Current.CurrentInputLanguage.IetfLanguageTag,StringComparison.OrdinalIgnoreCase),"Automatic proofing follows the active keyboard language");
            window.preferences.SpellChecking=false;TextProofing.Apply(box);Check(!SpellCheck.GetIsEnabled(box),"Disabling proofing turns off underlines for an existing editor");window.preferences.SpellChecking=true;box.IsReadOnly=true;TextProofing.Apply(box);Check(!SpellCheck.GetIsEnabled(box),"Read-only text is excluded from spelling checks");
            var username=new TextBox { Text="user_name_123" };Check(!SpellCheck.GetIsEnabled(username),"Technical fields remain unchecked unless explicitly opted in");
            string path=Path.Combine(directory,"proofing-prefs-"+Guid.NewGuid().ToString("N")+".json");window.preferences.SpellingLanguage="ru-RU";window.preferences.SpellChecking=false;window.preferences.Save(path);var prefs=ClientPreferences.Load(path);Check(!prefs.SpellChecking&&prefs.SpellingLanguage=="ru-RU","Spelling preferences survive save and reload");
            File.WriteAllText(path,"{\"SpellingLanguage\":\"invalid\"}");Check(ClientPreferences.Load(path).SpellingLanguage=="auto"&&ClientPreferences.Load(path).SpellChecking,"Old or invalid preferences use safe enabled defaults");
            await window.ShowWindowsSettings();Check(window.FeedPanel.Children.Count>0,"Windows settings include text-input controls without errors");
        }
        finally{window.Close();}
    }
}
