using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using System.Text.Json;

namespace Efir;

// Generated against the installed database. Revalidate each original condition before committing.
public record Opening(string Quest,string Condition,string Kind,string Target,int Value,string? After);
public record Expansion(Opening[] Openings,Change[] Counts)
{
    public static Expansion Read(string path)=>JsonSerializer.Deserialize<Expansion>(
        File.ReadAllText(path),JsonSerializerOptions.Web)??throw new InvalidDataException("Empty expansion");

    public void Apply(IReadOnlyDictionary<MongoId,Quest> all)
    {
        var updates=new List<Action>();
        var seen=new HashSet<string>();
        Quest Side(string id,string condition)
        {
            var q=all[new MongoId(id)];
            if(q.Id.ToString()!=id || q.IsStoryQuest!=false || q.NotDisplayedQuest==true ||
               q.Conditions!.Fail is {Count:>0} || !seen.Add(id+":"+condition))
                throw new InvalidDataException("Protected quest "+id);
            return q;
        }
        foreach(var rule in Openings)
        {
            var start=Side(rule.Quest,rule.Condition).Conditions!.AvailableForStart!;
            var c=start.Single();
            if(c.Id.ToString()!=rule.Condition || c.ConditionType!=rule.Kind ||
               rule.Kind is not ("GlobalVariableValue" or "TraderLoyalty") ||
               c.Target?.Item!=rule.Target || c.Value!=rule.Value || c.CompareMethod!=">=")
                throw new InvalidDataException("Unexpected start "+rule.Quest);
            if(rule.After is not {} after)updates.Add(start.Clear);
            else
            {
                if(all[new MongoId(after)].IsStoryQuest!=true)throw new InvalidDataException("Invalid route "+after);
                var gate=c with {ConditionType="Quest",Target=new(null,after),Value=null,CompareMethod=null,
                    Status=[QuestStatusEnum.Success],AvailableAfter=0,Dispersion=0,IsFinisher=false};
                updates.Add(()=>start[0]=gate);
            }
        }
        foreach(var rule in Counts)
        {
            var end=Side(rule.Quest,rule.Condition).Conditions!.AvailableForFinish!;
            var c=end.Single(g=>g.Id.ToString()==rule.Condition);
            if(c.ConditionType!=rule.Kind || c.Value!=rule.From || rule.To<1 || rule.From<=rule.To ||
               !(rule.Kind=="CounterCreator" && c.Type=="Elimination" || rule.Kind is "HandoverItem" or "FindItem"))
                throw new InvalidDataException("Unexpected objective "+rule.Quest);
            updates.Add(()=>c.Value=rule.To);
        }
        foreach(var apply in updates)apply();
    }
}
