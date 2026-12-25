using Efir;
using System.Text.Json.Nodes;

internal static class IndividualChecks
{
    internal static void Run(JsonObject db,List<TargetPlan> plans,TargetPlan[] previous,Dictionary<string,Individual> rules,Action<bool,string> check)
    {
        const string slaughter="63a9b36cc31b00242d28a99f";
        const string living="5b47891f86f7744d1b23c571";
        var expected=new Dictionary<string,(int original,int story)>{
            ["5e381b0286f77420e3417a74"]=(18,6),["5e383a6386f77465910ce1f3"]=(18,6),
            ["5e4d4ac186f774264f758336"]=(25,6),["5e4d515e86f77438b2195244"]=(25,6),
            ["60e71dc67fcf9c556f325056"]=(43,8),
            ["6613f3007f6666d56807c929"]=(50,5),["6613f307fca4f2f386029409"]=(50,5),
            ["66151401efb0539ae10875ae"]=(50,5),["6615141bfda04449120269a7"]=(50,5)
        };
        static IEnumerable<JsonNode> Items(JsonObject src)=>src.SelectMany(q=>
            q.Value?["conditions"]?["AvailableForFinish"]?.AsArray().OfType<JsonNode>()??[])
            .Where(g=>g["conditionType"]?.ToString() is "FindItem" or "HandoverItem");
        var originals=Items(db).ToArray();
        var subset=plans.Where(p=>rules.ContainsKey(p.Quest)).ToArray();
        JsonArray Goals(JsonNode src,string id)=>src[id]!["conditions"]!["AvailableForFinish"]!.AsArray();
        var profile=JsonNode.Parse("""{"characters":{"pmc":{"_id":"0123456789abcdef01234567","Quests":[{"qid":"63a9b36cc31b00242d28a99f","status":2,"completedConditions":[]}],"TaskConditionCounters":{}}}}""")!;
        var melee=subset.Where(p=>p.Quest==slaughter).ToArray();
        foreach(var mode in Enum.GetValues<QuestMode>())
        {
            var player=CharacterModes.Change(profile,mode,false,()=>{});
            var projection=CharacterModes.Project(db,player,plans);
            var items=Items(projection).ToArray();
            check(items.Length==originals.Length&&items.Zip(originals).All(pair=>{
                var (actual,source)=pair;
                if(JsonNode.DeepEquals(actual,source))return true;
                if(mode==QuestMode.Original||actual["value"]!.GetValue<int>()<1)return false;
                var restored=actual.DeepClone();
                restored["value"]=source["value"]!.DeepClone();
                return JsonNode.DeepEquals(restored,source);
            }),mode+" preserves all "+items.Length+" find and handover conditions");
            var collection=Goals(projection,living);
            check(collection.Count==6&&collection.All(g=>g!["target"]!.AsArray().Count==1&&
                g["value"]!.GetValue<int>()==(mode==QuestMode.Original?2:1))&&
                collection.Select(g=>g!["target"]![0]!.ToString()).Distinct().Count()==6,
                "Living High "+mode+" total "+collection.Sum(g=>g!["value"]!.GetValue<int>()));
            var goals=Goals(projection,slaughter);
            check(goals.Count==(mode==QuestMode.Speedrun?1:6)&&goals.Sum(g=>g!["value"]!.GetValue<int>())==
                new[]{60,6,3}[(int)mode],"Slaughterhouse "+mode);
            if(mode==QuestMode.Speedrun)
            {
                var maps=goals.Single()!["counter"]!["conditions"]!.AsArray().Single(n=>n!["conditionType"]!.ToString()=="Location")!["target"]!.AsArray();
                check(maps.Select(m=>m!.ToString()).ToHashSet().SetEquals(["factory4_day","TarkovStreets","Lighthouse","Shoreline","RezervBase","Sandbox","Sandbox_high"]),"approved locations incl. Ground Zero variants");
                var counters=player["characters"]!["pmc"]!["TaskConditionCounters"]!.AsObject();
                foreach(int[] pattern in new int[][]{[2],[3],[1,1,1],[0,0,0,0,0,3]})
                {
                    counters.Clear();
                    for(int i=0;i<pattern.Length;i++)counters[melee[i].Condition]=new JsonObject{["sourceId"]=slaughter,["value"]=pattern[i]};
                    var view=CharacterModes.Active(player,subset).Single();
                    check(view.Target==3&&view.Earned==pattern.Sum()&&view.Satisfied==(pattern.Sum()>=3),"shared kills "+string.Join("+",pattern));
                }
            }
            foreach(var (id,totals) in expected)
            {
                var hand=Goals(projection,id).Where(g=>g!["conditionType"]!.ToString()=="HandoverItem").ToArray();
                var sum=hand.Sum(g=>g!["value"]!.GetValue<int>());
                int speed=hand.Sum(g=>previous.Single(p=>p.Quest==id&&p.Condition==g!["id"]!.ToString()).Values[2]);
                if(totals.original is 18 or 25 or 43)
                {
                    speed=totals.original==43?4:3;
                    var pairs=Goals(projection,id).OfType<JsonNode>()
                        .GroupBy(g=>g["target"]!.AsArray().Single()!.ToString()).ToArray();
                    check(pairs.Length==speed&&pairs.All(pair=>pair.Count()==2&&
                        pair.Select(g=>g["conditionType"]!.ToString()).ToHashSet().SetEquals(["FindItem","HandoverItem"])&&
                        pair.All(g=>g["onlyFoundInRaid"]?.GetValue<bool>()==true)&&
                        pair.Select(g=>g["value"]!.GetValue<int>()).Distinct().Count()==1&&
                        (mode==QuestMode.Original||pair.First()["value"]!.GetValue<int>()==(mode==QuestMode.Story?2:1))),
                        id+" "+mode+" paired FIR types "+speed);
                }
                check(sum==new[]{totals.original,totals.story,speed}[(int)mode]&&hand.All(g=>JsonNode.DeepEquals(g!["target"],
                    Goals(db,id).Single(o=>o!["id"]!.ToString()==g["id"]!.ToString())!["target"])),id+" "+mode+" items "+sum);
            }
        }
        check(plans.Zip(previous).All(pair=>pair.First.Values[0]==pair.Second.Values[0]&&
            (rules.GetValueOrDefault(pair.First.Quest)?.Objectives.ContainsKey(pair.First.Condition)==true||
            pair.First==pair.Second)),"unchanged original and unapproved objectives");
    }
}
