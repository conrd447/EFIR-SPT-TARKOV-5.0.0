using System.Text.Json.Nodes;

namespace Efir;

public record ObjectiveView(string Quest,string Condition,int Original,int Target,int Earned,bool Satisfied);

// Input is a detached, authoritative profile snapshot. Never mutate the shared SPT quest table.
public static class CharacterModes
{
    public const string Key="local.efir.progression";
    static JsonNode Pmc(JsonNode profile)=>profile["characters"]?["pmc"]??
        throw new InvalidDataException("Missing PMC");
    static string Id(JsonNode profile)=>Pmc(profile)["_id"]?.GetValue<string>() is {Length:24} id?id:
        throw new InvalidDataException("Missing character ID");

    public static QuestMode? Selected(JsonNode profile)
    {
        var entry=profile["spt"]?[Key];
        if(entry==null||entry["character"]?.ToString()!=Id(profile))return null;
        if(entry["version"]?.ToString()!="1"||!Enum.TryParse<QuestMode>(entry["mode"]?.ToString(),out var mode)
            ||!Enum.IsDefined(mode))throw new InvalidDataException("Unsupported progression data");
        return mode;
    }

    public static JsonNode Change(JsonNode profile,QuestMode mode,bool inRaid,Action backup)
    {
        if(inRaid||!Enum.IsDefined(mode))throw new InvalidOperationException("Invalid mode or active raid");
        var id=Id(profile);
        var copy=profile.DeepClone();
        if(Selected(profile)==mode)return copy;
        backup(); // Failure aborts the transition before any edit.
        copy["spt"]??=new JsonObject();
        copy["spt"]![Key]=new JsonObject {["version"]=1,["character"]=id,["mode"]=mode.ToString()};
        return copy;
    }

    // Called with a detached save from the profile owner. The owner commits the returned
    // snapshot only after the backup is flushed. This never writes into SPT's profiles folder.
    public static JsonNode Prepare(byte[] snapshot,QuestMode mode,bool inRaid,DirectoryInfo backups)
    {
        var profile=JsonNode.Parse(snapshot)??throw new InvalidDataException("Empty profile");
        return Change(profile,mode,inRaid,()=>{
            backups.Create();
            var path=Path.Combine(backups.FullName,$"efir-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.bak");
            using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            stream.Write(snapshot);
            stream.Flush(true);
        });
    }

    public static IEnumerable<ObjectiveView> Active(JsonNode profile,IEnumerable<TargetPlan> plans)
    {
        var mode=Selected(profile)??throw new InvalidOperationException("Choose a quest mode first");
        var pmc=Pmc(profile);
        var counters=pmc["TaskConditionCounters"];
        var grouped=plans.ToLookup(p=>p.Quest);
        foreach(var q in pmc["Quests"]!.AsArray().OfType<JsonNode>())
        {
            // Terminal, failed and ready-to-claim quests retain their native state.
            if(q["status"]?.ToString() is not ("2" or "Started"))continue;
            var targets=grouped[q["qid"]!.ToString()].ToArray();
            if(mode==QuestMode.Speedrun&&targets.FirstOrDefault()?.Pool is int total)
            {
                int sum=0;
                foreach(var part in targets)
                {
                    var raw=counters?[part.Condition]??counters?[part.Counter];
                    var count=raw?["sourceId"]?.ToString()==part.Quest?raw["value"]?.GetValue<int>()??0:0;
                    if(q["completedConditions"]?.AsArray().Any(k=>k?.ToString()==part.Condition)==true)
                        count=Math.Max(1,count);
                    sum+=count;
                }
                yield return new(targets[0].Quest,targets[0].Condition,targets.Sum(t=>t.Values[0]),total,sum,sum>=total);
                continue;
            }
            foreach(var p in targets)
            {
                var counter=counters?[p.Condition]??counters?[p.Counter];
                var earned=counter?["sourceId"]?.ToString()==p.Quest?counter["value"]?.GetValue<int>()??0:0;
                bool credited=q["completedConditions"]?.AsArray().Any(k=>k?.ToString()==p.Condition)==true;
                int target=p.Values[(int)mode];
                yield return new(p.Quest,p.Condition,p.Values[0],target,earned,credited||earned>=target);
            }
        }
    }

    // One session's response, built from original quantities, after the common availability rules.
    public static JsonObject Project(JsonObject templates,JsonNode profile,IEnumerable<TargetPlan> plans)
    {
        var mode=Selected(profile)??throw new InvalidOperationException("Missing mode");
        var keep=Pmc(profile)["Quests"]!.AsArray().OfType<JsonNode>()
            .Where(q=>q["status"]?.ToString() is not ("1" or "2" or "AvailableForStart" or "Started"))
            .Select(q=>q["qid"]!.ToString()).ToHashSet();
        var copy=templates.DeepClone().AsObject();
        var changes=plans.Where(p=>!keep.Contains(p.Quest)).ToArray();
        foreach(var p in changes)
        {
            var quest=copy[p.Quest]??throw new InvalidDataException("Unknown quest");
            if(quest["isStoryQuest"]?.ToString()!="false")throw new InvalidDataException("Story quest");
            var goal=quest["conditions"]!["AvailableForFinish"]!.AsArray().Single(g=>g!["id"]!.ToString()==p.Condition)!;
            if(goal["value"]!.GetValue<int>()!=p.Values[0])throw new InvalidDataException("Expected original quantity");
            goal["value"]=p.Values[(int)mode];
        }
        if(mode==QuestMode.Speedrun)
            foreach(var pool in changes.Where(p=>p.Pool!=null).GroupBy(p=>p.Quest))
                Individual.Merge(copy[pool.Key]!,pool.ToArray());
        return copy;
    }
}
