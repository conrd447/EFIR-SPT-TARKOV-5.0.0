using System.Text.Json;
using System.Text.Json.Nodes;

namespace Efir;

public enum QuestMode { Original, Story, Speedrun }
public record TargetPlan(string Quest,string Condition,string Counter,int[] Values,int? Pool=null);
public record ModePolicy(int[][] Curve,int ProtectPrice,string[] ProtectedItems,
    Dictionary<string,Dictionary<string,int[]>> Quests)
{
    public static ModePolicy Read(string path)
    {
        var p=JsonSerializer.Deserialize<ModePolicy>(File.ReadAllText(path),JsonSerializerOptions.Web)!;
        int previous=0;
        foreach(var row in p.Curve)
        {
            Validate(row);
            if(row[0]<=previous)throw new InvalidDataException("Curve order");
            previous=row[0];
        }
        if(p.Curve.First()[0]!=1)throw new InvalidDataException("Missing minimum");
        return p;
    }
    static void Validate(int[] row)
    {
        if(row.Length!=3||row[2]<1||row[2]>row[1]||row[1]>row[0])
            throw new InvalidDataException("Invalid progression targets");
    }
    int[] Targets(int n)
    {
        var lo=Curve.Last(r=>r[0]<=n);
        var hi=Curve.FirstOrDefault(r=>r[0]>n);
        int At(int i)=>hi==null?lo[i]:lo[i]+(int)Math.Round((double)(n-lo[0])*(hi[i]-lo[i])/(hi[0]-lo[0]));
        return [n,At(1),At(2)];
    }

    // Only pass side quests cleared by the catalog's conflict and story checks.
    public IEnumerable<TargetPlan> Compile(JsonNode q,JsonNode prices)
    {
        string id=q["_id"]!.ToString();
        if(q["isStoryQuest"]?.ToString()!="false" || q["conditions"]?["Fail"]?.AsArray().Count>0)yield break;
        foreach(var g in q["conditions"]!["AvailableForFinish"]!.AsArray().OfType<JsonNode>())
        {
            if(!int.TryParse(g["value"]?.ToString(),out var n)||n<2||
               !string.IsNullOrEmpty(g["globalQuestCounterId"]?.ToString())||
               g["compareMethod"]?.ToString() is not (null or ">="))continue;
            string key=g["id"]!.ToString(),kind=g["conditionType"]!.ToString();
            bool item=kind is "HandoverItem" or "FindItem";
            bool kill=kind=="CounterCreator" && g["type"]?.ToString()=="Elimination" &&
                g["counter"]?["conditions"]?.AsArray().Any(c=>c?["conditionType"]?.ToString()=="Kills")==true;
            if(!kill&&!item)continue;
            var targets=(g["target"] as JsonArray)?.Select(x=>x!.ToString()).ToArray()??[];
            if(item&&(targets.Length==0||targets.Any(ProtectedItems.Contains)))continue;
            var values=Targets(n);
            if(item&&targets.Any(t=>!decimal.TryParse(prices[t]?.ToString(),out var price)||price<=0||price>=ProtectPrice))
                values=[n,n,n];
            if(Quests.TryGetValue(id,out var rules)&&rules.TryGetValue(key,out var custom))
            {
                Validate(custom);
                if(custom[0]!=n)throw new InvalidDataException("Stale objective "+key);
                values=custom;
            }
            yield return new(id,key,g["counter"]?["id"]?.ToString()??key,values);
        }
    }
}
