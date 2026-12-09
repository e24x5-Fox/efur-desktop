namespace Efur.Desktop;

internal sealed record DesktopNotice(string Title,string Body,Action Open);

internal sealed class DesktopNoticeState
{
    internal string Identity="";
    internal bool Initialized;
    internal long Chats,Events;
    internal DateTime NextScan;
    private readonly HashSet<string> seen=[];
    private readonly Queue<string> order=[];
    internal bool Seen(string id)=>seen.Contains(id);
    internal void Mark(string id){if(!seen.Add(id))return;order.Enqueue(id);while(order.Count>1024)seen.Remove(order.Dequeue());}
    internal void Reset(string identity){Identity=identity;Initialized=false;Chats=Events=0;NextScan=DateTime.MinValue;seen.Clear();order.Clear();}
}
