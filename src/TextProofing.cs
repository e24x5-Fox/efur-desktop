using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Efur.Desktop;

internal static class TextProofing
{
    private static readonly DependencyProperty OptionsProperty=DependencyProperty.RegisterAttached("Options",typeof(Func<(bool Enabled,string Language)>),typeof(TextProofing));
    static TextProofing()
    {
        InputLanguageManager.Current.InputLanguageChanged+=(_,_)=>{if(Keyboard.FocusedElement is TextBox box)Apply(box);};
    }
    internal static void Attach(TextBox box,Func<(bool,string)> options)
    {
        if(box.ReadLocalValue(OptionsProperty)==DependencyProperty.UnsetValue)
        {
            box.GotKeyboardFocus+=(_,_)=>Apply(box);
            box.Loaded+=(_,_)=>Apply(box);
            box.ContextMenu=new ContextMenu();
            box.ContextMenuOpening+=(_,e)=>BuildMenu(box,e.CursorLeft>=0?box.GetCharacterIndexFromPoint(new Point(e.CursorLeft,e.CursorTop),true):box.CaretIndex);
        }
        box.SetValue(OptionsProperty,options);Apply(box);
    }
    internal static void BuildMenu(TextBox box,int index)
    {
        var menu=box.ContextMenu!;menu.Items.Clear();
        string Label(string ru,string en)=>Locale.Language=="ru"?ru:en;
        void Separator()=>menu.Items.Add(new Separator());
        if(SpellCheck.GetIsEnabled(box)&&!box.IsReadOnly&&box.Text.Length>0)
        {
            int at=Math.Clamp(index,0,box.Text.Length-1);
            var error=box.GetSpellingError(at);
            if(error is not null)
            {
                string original=box.Text;
                var suggestions=error.Suggestions.Take(8).ToList();
                if(suggestions.Count==0)menu.Items.Add(new MenuItem { Header=Label("Нет вариантов исправления","No spelling suggestions"),IsEnabled=false });
                foreach(string suggestion in suggestions)
                {
                    var item=new MenuItem { Header=suggestion,FontWeight=FontWeights.SemiBold };
                    item.SetResourceReference(Control.ForegroundProperty,"Accent");
                    item.Click+=(_,_)=>{if(box.Text==original&&!box.IsReadOnly)error.Correct(suggestion);};menu.Items.Add(item);
                }
                var ignore=new MenuItem { Header=Label("Пропустить слово","Ignore word") };ignore.Click+=(_,_)=>{if(box.Text==original)error.IgnoreAll();};menu.Items.Add(ignore);Separator();
            }
        }
        void Command(string ru,string en,RoutedUICommand command,string shortcut)
        {menu.Items.Add(new MenuItem { Header=Label(ru,en),Command=command,CommandTarget=box,InputGestureText=shortcut });}
        Command("Отменить","Undo",ApplicationCommands.Undo,"Ctrl+Z");Command("Повторить","Redo",ApplicationCommands.Redo,"Ctrl+Y");Separator();
        Command("Вырезать","Cut",ApplicationCommands.Cut,"Ctrl+X");Command("Копировать","Copy",ApplicationCommands.Copy,"Ctrl+C");Command("Вставить","Paste",ApplicationCommands.Paste,"Ctrl+V");Separator();Command("Выделить всё","Select all",ApplicationCommands.SelectAll,"Ctrl+A");
    }
    internal static void Apply(TextBox box)
    {
        if(box.GetValue(OptionsProperty) is not Func<(bool Enabled,string Language)> get)return;
        var options=get();SpellCheck.SetIsEnabled(box,options.Enabled&&!box.IsReadOnly);
        string language=options.Language=="auto"?InputLanguageManager.Current.CurrentInputLanguage.IetfLanguageTag:options.Language;
        try{box.Language=XmlLanguage.GetLanguage(CultureInfo.GetCultureInfo(language).IetfLanguageTag);}catch(CultureNotFoundException){box.Language=XmlLanguage.GetLanguage("ru-RU");}
    }
    internal static void Refresh(DependencyObject parent)
    {
        if(parent is TextBox box)Apply(box);
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)Refresh(VisualTreeHelper.GetChild(parent,i));
    }
}

public partial class MainWindow
{
    private TextBox Proofread(TextBox box){TextProofing.Attach(box,()=> (preferences.SpellChecking,preferences.SpellingLanguage));return box;}
    private void ProofingSettings()
    {
        SettingsHeading(T("Ввод текста","Text input"));
        SettingSwitch("comment",T("Проверка орфографии","Spell checking"),T("Ошибки подчёркиваются. Нажмите ПКМ на слово, чтобы выбрать исправление.","Misspelled words are underlined. Right-click a word for corrections."),preferences.SpellChecking,value=>{preferences.SpellChecking=value;preferences.Save();TextProofing.Refresh(this);return Task.CompletedTask;});
        string Label(string value)=>value switch{"ru-RU"=>"Русский","en-US"=>"English",_=>T("По раскладке клавиатуры","Keyboard language")};
        SettingRow("comment",T("Язык проверки","Spelling language"),Label(preferences.SpellingLanguage),async()=>
        {
            string? language=await Choice(T("Язык проверки","Spelling language"),new[]{("auto",Label("auto")),("ru-RU","Русский"),("en-US","English")},preferences.SpellingLanguage);
            if(language is null)return;preferences.SpellingLanguage=language;preferences.Save();TextProofing.Refresh(this);await ShowWindowsSettings(false);
        });
    }
}
