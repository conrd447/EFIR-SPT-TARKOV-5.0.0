using System.Text.Json;

namespace Efir.Client;

internal static class LiveState
{
    internal static string InitialPage(string html,string payload) =>
        html.Replace("</body>","<script>window.efirTick("+payload+");</script></body>");

    internal static string? PollResult(string? text)
    {
        if(text==null || text.Length>32768)return null;
        int offset=text.IndexOf("EFIR:",StringComparison.Ordinal);
        int end=text.IndexOf(":END",StringComparison.Ordinal);
        return offset>=0 && end>offset+5 ? text[(offset+5)..end] : null;
    }

    public static bool InitialOffer(string id)=>id is "5936d90786f7742b1420ba5b" or "657315df034d76585f032e01";

    public static string Serialize(Entry[] entries,bool connected,bool busy,string notice)
    {
        var rows=entries.Select(e=>{
            var card=e.Sender is RadioModel.Unknown or "Неизвестный контакт"?e.Card with {Trader="unknown",TraderName=null}:e.Card;
            bool available=connected&&e.Actionable&&RadioModel.CanAct(card,e.NativeStatus,e.NativeStatus);
            var goals=card.Goals.Where(g=>g.Requires.All(k=>e.Progress.GetValueOrDefault(k)?.Complete==true))
                .Select(g=>{
                    var current=e.Progress.GetValueOrDefault(g.Id);
                    var target=Math.Max(1,current?.Target??g.Value);
                    bool complete=e.NativeStatus is 3 or 4 || current?.Complete==true;
                    return new {g.Id,g.Text,complete,target,canGive=connected && e.NativeStatus==2 && current?.CanGive==true,
                        count=complete?target:Math.Clamp(current?.Count??0,0,target)};
                });
            var reason=e.Archived?"":card.Story?"Story task · Follow the in-game journal":
                !connected?"Quest journal unavailable":
                !e.Actionable && e.NativeStatus is 1 or 3?"Use the trader screen":
                card.SingleOnly && e.NativeStatus==1?"Individual acceptance only. Check conditions with the trader.":
                e.NativeStatus is null or 0 or 9 ? "Requires further progress":"";
            var percent=e.NativeStatus is 3 or 4?100:e.NativeStatus!=2||card.Goals.Length==0?0:
                Math.Min(99,(int)Math.Round(100*card.Goals.Average(g=>{
                    var p=e.Progress.GetValueOrDefault(g.Id);
                    return p?.Complete==true?1d:Math.Clamp((p?.Count??0)/(double)Math.Max(1,p?.Target??g.Value),0,1);
                })));
            return new {card,e.Status,e.Sender,e.Places,goals,percent,e.Archived,e.NativeStatus,
                canAccept=available&&e.NativeStatus==1,canFinish=available&&e.NativeStatus==3,reason};
        });
        return JsonSerializer.Serialize(new{rows,busy,notice},JsonSerializerOptions.Web);
    }

    public static Entry[] Parse(string command,Entry[] entries)
    {
        if(command.Length>32000)return [];
        var parts=command.Split(':');
        if(parts.Length!=2 || parts[0] is not ("accept" or "bulk" or "finish"))return [];
        var required=parts[0]=="finish"?3:1;
        var ids=parts[1].Split(',');
        if(ids.Length!=ids.Distinct().Count() || required==3 && ids.Length!=1)return [];
        var batch=entries.Where(e=>ids.Contains(e.Card.Id)&&e.Actionable&&(parts[0]!="bulk"&&ids.Length==1||!e.Card.SingleOnly)&&RadioModel.CanAct(e.Card,e.NativeStatus,required)).ToArray();
        return batch.Length==ids.Length?batch:[];
    }
}
