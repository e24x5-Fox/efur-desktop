using System.Windows;

namespace Efur.Desktop;

public partial class MainWindow
{
    private readonly DesktopNoticeState desktopNotices=new();
    private Func<DesktopNotice,bool>? desktopNoticeSink;
    private bool desktopShellReady;
    private async Task CheckDesktopNotices(string identity,long chats,long events)
    {
        if(identity.Length==0||!preferences.WindowsNotifications||!desktopShellReady&&desktopNoticeSink is null)return;
        if(desktopNotices.Identity!=identity)desktopNotices.Reset(identity);
        bool baseline=!desktopNotices.Initialized,scan=DateTime.UtcNow>=desktopNotices.NextScan;
        bool getChats=preferences.NotifyChats&&chats>0&&(baseline||scan||chats>desktopNotices.Chats);
        bool getEvents=preferences.NotifyAccountEvents&&events>0&&(baseline||scan||events>desktopNotices.Events);
        var conversations=getChats?(await Api.Chats()).Items().Select(ChatItem.From).OfType<ChatItem>().Where(c=>c.Unread>0).ToList():[];
        var notifications=getEvents?(await Api.Notifications()).Items().Select(NotificationItem.From).OfType<NotificationItem>().ToList():[];
        if(identity!=Api.User.S("objectId"))return;
        var incoming=conversations.Where(c=>c.Raw["m"].S("objectId").Length>0&&c.Raw["m"]?["u"].S("objectId")!=identity&&!desktopNotices.Seen("c:"+c.Id+":"+c.Raw["m"].S("objectId"))).OrderByDescending(c=>c.Updated).FirstOrDefault();
        var account=notifications.Where(n=>n.Actor.S("objectId")!=identity&&!desktopNotices.Seen("n:"+n.Id+":"+n.Cursor)).OrderByDescending(n=>n.Cursor).FirstOrDefault();
        foreach(var chat in conversations)desktopNotices.Mark("c:"+chat.Id+":"+chat.Raw["m"].S("objectId"));foreach(var item in notifications)desktopNotices.Mark("n:"+item.Id+":"+item.Cursor);
        desktopNotices.Initialized=true;desktopNotices.Chats=chats;desktopNotices.Events=events;if(scan||baseline)desktopNotices.NextScan=DateTime.UtcNow.AddSeconds(60);
        if(baseline||IsActive&&IsVisible&&WindowState!=WindowState.Minimized&&!preferences.NotifyWhileActive)return;
        if(incoming is not null&&account is not null)
        {
            EmitDesktopNotice(new("eFur Desktop",T("Новые сообщения и события аккаунта. Откройте приложение, чтобы посмотреть их.","New messages and account activity. Open the app to view them."),()=>OpenDesktopNotice(identity,()=>ShowChats())));return;
        }
        if(incoming is not null)
        {
            string title=preferences.NotificationPreview?incoming.Name:T("Новое сообщение в eFur","New eFur message");string body=preferences.NotificationPreview&&incoming.Preview.Length>0?incoming.Preview:T("Откройте приложение, чтобы прочитать новые сообщения.","Open the app to read your new messages.");
            EmitDesktopNotice(new(title,body,()=>OpenDesktopNotice(identity,async()=>{await ShowChats();var chat=chatItems.FirstOrDefault(c=>c.Id==incoming.Id);if(chat is not null)await OpenChat(chat);})));return;
        }
        if(account is not null)
        {
            string title=T("Новое уведомление eFur","New eFur notification");string body=preferences.NotificationPreview?account.Actor.Name()+": "+account.Label:T("В вашем аккаунте новое событие.","There is a new event in your account.");
            EmitDesktopNotice(new(title,body,()=>OpenDesktopNotice(identity,()=>OpenNotification(account))));
        }
    }
    private void OpenDesktopNotice(string identity,Func<Task> open)
    {
        RestoreFromTray(!preferences.Transient);if(identity!=Api.User.S("objectId")){Notify(T("Уведомление относится к другому аккаунту.","This notification belongs to another account."));return;}
        if(activeDialog is not null||busy){Notify(T("Завершите текущее действие и откройте чаты или уведомления.","Finish the current action, then open chats or notifications."));return;}_=Run(open);
    }
    private bool EmitDesktopNotice(DesktopNotice notice)
    {
        if(desktopNoticeSink is not null)return desktopNoticeSink(notice);
        if(preferences.Transient||!EnsureTray())return false;
        return tray!.ShowNotification(notice.Title,notice.Body,notice.Open,preferences.NotificationSound);
    }
    private void WindowsNoticeSettings()
    {
        SettingsHeading(T("Уведомления Windows","Windows notifications"));
        SettingSwitch("notifications",T("Системные уведомления","System notifications"),T("Работают, пока приложение запущено, в том числе в трее. Частота проверки зависит от активности окна и настраивается ниже.","Work while the app is running, including in the tray. Polling depends on window activity and can be configured below."),preferences.WindowsNotifications,value=>{preferences.WindowsNotifications=value;desktopNotices.Reset(Api.User.S("objectId"));preferences.Save();return Task.CompletedTask;});
        SettingSwitch("chats",T("Новые сообщения","New messages"),T("Оповещать о сообщениях в чатах.","Notify about chat messages."),preferences.NotifyChats,value=>{preferences.NotifyChats=value;desktopNotices.Reset(Api.User.S("objectId"));preferences.Save();return Task.CompletedTask;});
        SettingSwitch("notifications",T("События аккаунта","Account activity"),T("Комментарии, ответы, реакции и другие события.","Comments, replies, reactions and other events."),preferences.NotifyAccountEvents,value=>{preferences.NotifyAccountEvents=value;desktopNotices.Reset(Api.User.S("objectId"));preferences.Save();return Task.CompletedTask;});
        SettingSwitch("person",T("Показывать текст в уведомлениях","Show notification previews"),T("Имя отправителя и текст сообщения будут видны на экране.","Sender names and message text will be visible on screen."),preferences.NotificationPreview,value=>{preferences.NotificationPreview=value;preferences.Save();return Task.CompletedTask;});
        SettingSwitch("new",T("Уведомлять при активном окне","Notify while the window is active"),T("Обычно уведомления показываются, когда вы работаете в другом окне.","Normally notifications are shown while you use another window."),preferences.NotifyWhileActive,value=>{preferences.NotifyWhileActive=value;preferences.Save();return Task.CompletedTask;});
        SettingSwitch("notifications",T("Звук уведомлений","Notification sound"),T("Учитываются настройки звука и уведомлений Windows.","Respects Windows notification and sound settings."),preferences.NotificationSound,value=>{preferences.NotificationSound=value;preferences.Save();return Task.CompletedTask;});
        SettingRow("notifications",T("Проверить уведомление","Test notification"),T("Показать тестовое системное уведомление.","Show a test system notification."),()=>{if(!EmitDesktopNotice(new("eFur Desktop",T("Уведомления работают. Нажмите, чтобы открыть приложение.","Notifications are working. Click to open the app."),RestoreFromTray)))Notify(T("Не удалось показать уведомление. Проверьте настройки уведомлений Windows.","Could not display a notification. Check Windows notification settings."));return Task.CompletedTask;});
    }
}
