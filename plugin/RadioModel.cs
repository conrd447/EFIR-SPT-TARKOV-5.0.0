using System.Text.Json;

namespace Efir.Client;

internal record Objective(string Id,string Text,string[] Requires,int Value);
internal record Contact(string Key,string Name);
internal record Card(string Id,string Title,string Icon,bool Story,string Brief,string[] Places,Objective[] Goals,
    string[] Rewards,string Trader,Contact[] People,string[] Unlocks,string[] After,string? TraderName=null,bool SingleOnly=false,bool Early=false,bool NativeOnly=false);
internal record GoalState(bool Complete,int? Count=null,int? Target=null,bool CanGive=false);
internal record State(int Status,Dictionary<string,GoalState> Goals,bool Actionable=true);
internal record Entry(Card Card,string Status,string Sender,string[] Places,string[] Goals,bool Archived,int? NativeStatus,Dictionary<string,GoalState> Progress,bool Actionable=true);

internal sealed class AcceptanceBatch(IEnumerable<string> ids)
{
    private readonly HashSet<string> requested=new(ids);
    private readonly HashSet<string> confirmed=new();
    internal int Accepted=>confirmed.Count;
    internal bool Suppress(string id,int status)=>status==2&&requested.Contains(id);
    internal void Record(string id,bool success)
    {
        if(success&&requested.Contains(id))confirmed.Add(id);
    }
    internal string Summary=>$"Accepted {Accepted} of {requested.Count} tasks";
}

internal static class RadioModel
{
    internal static bool Confirmed(int prior,int status,bool received)=>
        received && (prior==1 && status is 2 or 3 or 4 || prior==3 && status==4);

    internal static bool CanAct(Card card,int? shown,int? current)=>
        !card.Story && shown==current && current is 1 or 3;

    internal static Card[] Read(Stream json)
    {
        var cards=JsonSerializer.Deserialize<Card[]>(json,JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("Empty radio catalog");
        var ids=cards.Select(c=>c.Id).ToHashSet();
        if(ids.Count==0 || ids.Count!=cards.Length || cards.Any(c=>c.Goals.Length==0 ||
            c.After.Any(id=>!ids.Contains(id)) || !c.NativeOnly && c.Goals.Any(g=>g.Requires.Any(req=>!c.Goals.Any(p=>p.Id==req)))))
            throw new InvalidDataException("Broken radio catalog links");
        return cards;
    }

    internal static Entry[] Filter(Entry[] entries,int mode,int map,string name) =>
        entries.Where(e=>e.Archived==(mode==3) &&
            (mode!=1||e.Card.Story) && (mode!=2||!e.Card.Story) &&
            (map switch {
                0=>true, 1=>e.Card.Places.Length>1, 2=>e.Card.Places.Length==0,
                _=>e.Card.Places.Length==0 || e.Places.Contains(name)
            })).ToArray();

    private static string Label(int? status)=>status switch
    {
        0=>"Locked",1=>"Available",2=>"In progress",3=>"Ready to turn in",4=>"Completed",
        5 or 7=>"Failed",6=>"Restart",8=>"Expired",9=>"Waiting",10=>"Automatic",_=>"Not offered"
    };

    internal const string Unknown="Unknown Contact";
    internal static Entry[] Journal(Card[] cards,IReadOnlyDictionary<string,State> states,HashSet<string> known,string alias=Unknown)
    {
        // A trader can be unlocked for commerce before the story introduction.
        var introductions=cards.Where(c=>c.Story).SelectMany(c=>c.People).Select(p=>p.Key).ToHashSet();
        var rows=Project(cards,states);
        var met=known.Except(introductions).ToHashSet();
        foreach(var step in rows.Where(e=>e.Card.Story&&e.NativeStatus==4))met.UnionWith(step.Card.People.Select(p=>p.Key));
        var hidden=cards.Where(c=>!met.Contains(c.Trader)&&!string.IsNullOrEmpty(c.TraderName))
            .Select(c=>c.TraderName!).Concat(cards.SelectMany(c=>c.People).Where(p=>!met.Contains(p.Key)).Select(p=>p.Name))
            .Where(s=>s.Length>0).Distinct().ToArray();
        string Mask(string reward)=>hidden.Aggregate(reward,(r,s)=>r.Replace(s,alias,StringComparison.OrdinalIgnoreCase));
        return rows
            .Where(e=>e.NativeStatus is 1 or 2 or 3 or 4 or 5 or 6 or 7 or 8)
            .Select(e=>{
                var c=e.Card;
                if(c.Rewards.Any(r=>Mask(r)!=r)||c.People.Any(p=>!met.Contains(p.Key)))
                    c=c with {Rewards=c.Rewards.Select(Mask).ToArray(),People=c.People.Where(p=>met.Contains(p.Key)).ToArray()};
                return e with {Card=c,Sender=met.Contains(c.Trader)&&e.Sender!="Radio channel"?e.Sender:alias};
            })
            .OrderBy(e=>e.NativeStatus switch {1 when e.Actionable=>0,3=>1,2=>2,_=>3})
            .ThenBy(e=>e.Sender).ThenBy(e=>e.Card.Title).ToArray();
    }

    internal static Entry[] Project(Card[] cards,IReadOnlyDictionary<string,State> states)
    {
        bool Done(string id)=>states.GetValueOrDefault(id)?.Status==4;
        var places=new HashSet<string>{"Ground Zero"};
        var people=new Dictionary<string,string>();
        // Traverse in dependency order, independent of catalog order. A downstream
        // success without its preceding story step cannot leak rewards.
        var valid=new HashSet<string>();
        bool changed;
        do
        {
            changed=false;
            foreach(var c in cards.Where(c=>c.Story && Done(c.Id) && c.After.All(valid.Contains)))
            {
                if(!valid.Add(c.Id))continue;
                changed=true;
                places.UnionWith(c.Unlocks);
                foreach(var contact in c.People)people[contact.Key]=contact.Name;
            }
        }while(changed);

        var rows=new List<Entry>();
        foreach(var c in cards)
        {
            var state=states.GetValueOrDefault(c.Id);
            // Server offers and active trader tasks must not disappear behind a demo map filter.
            if(c.NativeOnly && state?.Status is not (1 or 2 or 3 or 4 or 5 or 6 or 7 or 8))continue;
            if(c.NativeOnly && c.Story && state?.Status==1)continue;
            var available=c.Places.Where(places.Contains).ToArray();
            if(!c.After.All(valid.Contains))continue;
            if(c.NativeOnly && !c.Story && (c.Places.Length==1 || available.Length==0))
                available=c.Places;
            if(c.Places.Length>0 && available.Length==0 && !c.NativeOnly)continue;
            if(c.NativeOnly && c.Story && available.Length==0)available=c.Places;
            bool Complete(string id)=>state?.Goals.GetValueOrDefault(id)?.Complete==true;
            var lines=new List<string>();
            foreach(var goal in c.Goals)
            {
                if(!goal.Requires.All(Complete))continue;
                var progress=state?.Goals.GetValueOrDefault(goal.Id);
                var count=progress is {Count:>=0,Target:>1} ? $"   {progress.Count}/{progress.Target}" : "";
                lines.Add((Complete(goal.Id)?"[+]  ":"[  ]  ")+goal.Text+count);
            }
            rows.Add(new(c,Label(state?.Status),people.GetValueOrDefault(c.Trader,c.TraderName??"Radio channel"),
                available,lines.ToArray(),state?.Status is 4 or 5 or 7 or 8,state?.Status,state?.Goals??new(),state?.Actionable??false));
        }
        return rows.ToArray();
    }
}
