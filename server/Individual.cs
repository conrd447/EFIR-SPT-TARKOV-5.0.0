using System.Text.Json;
using System.Text.Json.Nodes;

namespace Efir;

public record ApprovedGoal(string Kind,int Original,int Story,string Targets,int? Speedrun=null);
public record Individual(Dictionary<string,ApprovedGoal> Objectives,int? SpeedrunTotal)
{
    public static Dictionary<string,Individual> Read(string path)=>
        JsonSerializer.Deserialize<Dictionary<string,Individual>>(File.ReadAllText(path),JsonSerializerOptions.Web)
        ??throw new InvalidDataException("Missing individual rules");

    static JsonArray Conditions(JsonNode goal)=>goal["counter"]!["conditions"]!.AsArray();
    static JsonNode Location(JsonNode goal)=>Conditions(goal).Single(c=>c!["conditionType"]?.ToString()=="Location")!;
    static string Targets(JsonNode goal,bool pooled)=>string.Join(",",
        (pooled?Location(goal):goal)["target"]!.AsArray().Select(t=>t!.ToString()).Order());

    public void Apply(string id,JsonNode quest,List<TargetPlan> plans)
    {
        var finish=quest["conditions"]!["AvailableForFinish"]!.AsArray();
        if(quest["isStoryQuest"]?.ToString()!="false"||Objectives.Count==0||
           SpeedrunTotal!=null&&(SpeedrunTotal<1||finish.Count!=Objectives.Count))
            throw new InvalidDataException("Invalid approval "+id);
        foreach(var (key,rule) in Objectives)
        {
            var g=finish.Single(c=>c!["id"]!.ToString()==key)!;
            int i=plans.FindIndex(p=>p.Quest==id&&p.Condition==key);
            if(i<0||plans[i].Values[0]!=rule.Original||rule.Story<1||rule.Story>rule.Original||
               rule.Speedrun is int speed&&(speed<1||speed>rule.Original||SpeedrunTotal!=null)||
               SpeedrunTotal!=null&&rule.Kind!="CounterCreator"||
               g["conditionType"]!.ToString()!=rule.Kind||
               Targets(g,SpeedrunTotal!=null)!=string.Join(",",rule.Targets.Split(',').Order()))
                throw new InvalidDataException("Changed objective "+key);
            var prior=plans[i];
            plans[i]=prior with {Values=[rule.Original,rule.Story,SpeedrunTotal??rule.Speedrun??prior.Values[2]],Pool=SpeedrunTotal};
        }
    }

    // One native counter with an OR-list of locations. Keep the original melee and Scav constraints.
    public static void Merge(JsonNode quest,TargetPlan[] group)
    {
        var finish=quest["conditions"]!["AvailableForFinish"]!.AsArray();
        var first=group[0];
        if(finish.Count!=group.Length||group.Any(p=>p.Pool!=first.Pool))
            throw new InvalidDataException("Incomplete pool");
        var maps=new HashSet<string>();
        JsonNode? predicate=null;
        foreach(var p in group)
        {
            var g=finish.Single(n=>n!["id"]!.ToString()==p.Condition)!;
            if(Conditions(g).Count!=2)throw new InvalidDataException("Extra condition");
            var kill=Conditions(g).Single(n=>n!["conditionType"]!.ToString()=="Kills")!.DeepClone().AsObject();
            kill.Remove("id");
            if(kill["value"]!.GetValue<int>() is not (0 or 1))throw new InvalidDataException("Kill threshold");
            kill.Remove("value");
            foreach(var key in new[]{"weapon","savageRole"})
                kill[key]=JsonSerializer.SerializeToNode(kill[key]!.AsArray().Select(n=>n!.ToString()).Order());
            predicate??=kill;
            if(!JsonNode.DeepEquals(predicate,kill))throw new InvalidDataException("Incompatible kill conditions");
            foreach(var map in Location(g)["target"]!.AsArray())maps.Add(map!.ToString());
        }
        var keep=finish.Single(n=>n!["id"]!.ToString()==first.Condition)!;
        Location(keep)["target"]=JsonSerializer.SerializeToNode(maps);
        finish.Clear();
        finish.Add(keep);
        foreach(var (lang,loc) in quest["localization"]!.AsObject())
            if(loc?[first.Condition]!=null)loc[first.Condition]=lang=="ru"
                ?"Устранить Диких холодным оружием суммарно на любых из шести исходных локаций"
                :"Eliminate Scavs with melee weapons across any of the six eligible locations";
    }
}
