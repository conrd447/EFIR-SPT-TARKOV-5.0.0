using Efir;
using Efir.Client;
using System.Text.Json;
using System.Text.Json.Nodes;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

internal static partial class Catalog
{
    static JsonNode[] Items(JsonNode? n)=>n?.AsArray().OfType<JsonNode>().ToArray()??[];
    static JsonNode[] Goals(JsonNode q,string key="AvailableForFinish")=>Items(q["conditions"]?[key]);
    static string Key(JsonNode q)=>q["_id"]+"";
    static string T(JsonNode? n)=>n?.ToString()??"";
    static int Number(JsonNode? n)=>int.TryParse(T(n),out var value)?value:1;
    static bool Yes(JsonNode? n)=>T(n)=="true";
    static string[] Names(IEnumerable<string> a)=>a.Where(x=>x.Length>0).Distinct().ToArray();

    public static void Build(JsonObject data,JsonNode en,JsonNode chapters,JsonNode variables,JsonNode config,
        Campaign campaign,SPTarkov.Server.Core.Utils.JsonUtil json,Action<bool,string> check)
    {
        var all=data.Select(p=>p.Value!).ToArray();
        var roots=Items(chapters["chapters"]).Select(c=>T(c["ChapterId"])).ToHashSet();
        var groups=Items(variables).Select(g=>T(g["id"])).ToHashSet();
        var parent=new Dictionary<string,string>();
        foreach(var root in roots)
            foreach(var goal in Goals(data[root]!))parent.TryAdd(T(goal["target"]),root);
        var conflicts=all.SelectMany(q=>Goals(q,"Fail")).Select(g=>T(g["target"])).ToHashSet();
        var excluded=new HashSet<string>();
        foreach(var k in new[]{"eventQuests","hiddenVariableGates","withheldQuests","retiredQuests",
            "startedOnUnlockQuests","profileOnlyQuests","startedWithQuests","profileBlacklist","profileWhitelist"})
        {
            if(config[k] is JsonObject obj)excluded.UnionWith(obj.Select(p=>p.Key));
            if(config[k] is JsonArray arr)excluded.UnionWith(arr.Select(T));
        }

        string Location(string id)=>T(en[id+" Name"]) is {Length:>0} name && name!="Any location"?name:"";
        var maps=config["locationIdMap"]!.AsObject().ToDictionary(x=>x.Key,x=>Location(T(x.Value)));
        foreach(var pair in campaign.Maps)maps[pair.Key]=pair.Value;
        maps["laboratory_dark"]="The Lab";maps["laboratory_event"]="Infected Lab";
        maps["Labyrinth"]="The Labyrinth";maps["factory_event"]="Infected Factory";
        maps["Icebreaker"]="Icebreaker";maps["Terminal"]="Terminal";
        string[] Places(JsonNode q)
        {
            var assigned=Location(T(q["location"]));
            var explicitMaps=Goals(q).SelectMany(g=>Items(g["counter"]?["conditions"]))
                .Where(c=>T(c["conditionType"])=="Location").SelectMany(c=>Items(c["target"]))
                .Select(id=>maps.GetValueOrDefault(T(id),""));
            if(Yes(q["isStoryQuest"]))return Names([assigned]);
            var places=Names(explicitMaps.Prepend(assigned));
            if(assigned.Length==0)
            {
                var loc=q["localization"]?["en"];
                var text=string.Join(" ",Goals(q).Select(c=>T(loc?[T(c["id"])])));
                places=Names(places.Concat(maps.Values.Where(m=>m.Length>0 && text.Contains(m,StringComparison.Ordinal))));
            }
            return places;
        }
        var route=new Dictionary<string,string>();
        foreach(var q in all.Where(q=>Yes(q["isStoryQuest"])))
            foreach(var r in Items(q["rewards"]?["Success"]).Where(r=>T(r["type"])=="LocationUnlock"))
                route[Location(T(r["target"]))]=Key(q);
        using var demo=File.OpenRead("out/Radio.json");
        var baseCards=RadioModel.Read(demo);
        var openings=new List<Opening>();
        var changes=new List<Change>();
        var catalog=new List<Card>();
        var report=new List<string>{"Quest ID\tTrader\tTask\tLocations\tEarly after\tReduced objectives\tIndividual only"};
        var earlyIds=new HashSet<string>(JsonSerializer.Deserialize<string[]>(File.ReadAllText("config/early.json"))!);
        var priority=new[]{"Ground Zero","Interchange","Customs","Factory","Woods","Shoreline","Reserve","Lighthouse","Streets of Tarkov"};
        var balance=ModePolicy.Read("config/progression.json");
        var prices=JsonNode.Parse(File.ReadAllText("../SPT_Runtime/SPT_Data/database/templates/prices.json"))!;
        var plans=new List<TargetPlan>();
        foreach(var q in all)
        {
            var id=Key(q);
            bool story=Yes(q["isStoryQuest"]);
            if(Yes(q["notDisplayedQuest"])||Yes(q["secretQuest"])||roots.Contains(id))continue;
            var loc=q["localization"]?["en"];
            var title=T(loc?[id+" name"]);
            var trader=T(q["traderId"]);
            var who=T(en[trader+" Nickname"]);
            var places=Places(q);
            var original=baseCards.FirstOrDefault(c=>c.Id==id);
            var finish=Goals(q);
            bool single=Goals(q,"Fail").Length!=0 || conflicts.Contains(id) || Yes(q["instantComplete"]) ||
                finish.Any(g=>Number(g["timeLimit"])>1);
            var starts=Goals(q,"AvailableForStart");
            var atStart=changes.Count;
            Opening? opening=null;
            if(!story && !single && (!excluded.Contains(id)||LiveState.InitialOffer(id)) && title!="" && who.Length>0)
                plans.AddRange(balance.Compile(q,prices));
            if(!story && !single && !excluded.Contains(id) && title!="" && who.Length>0)
            {
                // Only replace an isolated soft gate. Never rewrite a predecessor or a dialogue chain.
                if(starts.Length==1 && T(starts[0]["compareMethod"])==">=")
                {
                    var g=starts[0];var kind=T(g["conditionType"]);var target=T(g["target"]);
                    var variable=kind=="GlobalVariableValue" && groups.Contains(target);
                    var loyalty=kind=="TraderLoyalty" && target==trader;
                    var first=priority.FirstOrDefault(places.Contains);
                    var early=earlyIds.Contains(id) && kind=="GlobalVariableValue";
                    var independent=finish.Length>0 && finish.All(c=>T(c["conditionType"]) is "FindItem" or "HandoverItem"
                        || T(c["type"])=="Elimination");
                    if(early || (variable || loyalty) &&
                        (first!=null && (first=="Ground Zero" || route.ContainsKey(first)) ||
                         places.Length==0 && independent && Number(g["value"])<=3))
                    {
                        opening=new(id,T(g["id"]),kind,target,Number(g["value"]),first==null?null:route.GetValueOrDefault(first));
                        openings.Add(opening);
                    }
                }
                foreach(var c in finish)
                {
                    var key=T(c["id"]);var kind=T(c["conditionType"]);int n=Number(c["value"]);
                    if(campaign.Changes.Any(x=>x.Condition==key)||n<4||n>150||T(c["globalQuestCounterId"])!="")continue;
                    bool kill=kind=="CounterCreator" && T(c["type"])=="Elimination" &&
                        Items(c["counter"]?["conditions"]).Any(x=>T(x["conditionType"])=="Kills");
                    bool collect=kind is "HandoverItem" or "FindItem" && Items(c["target"]).Length>0 &&
                        !Items(c["target"]).Any(t=>T(t) is "5449016a4bdc2d6f028b456f" or "5696686a4bdc2da3298b456a" or "569668774bdc2da2298b4568");
                    if(kill||collect)changes.Add(new(id,key,kind,n,Math.Min(kill?5:3,(n+1)/2)));
                }
            }
            var goals=finish.Where(g=>!string.IsNullOrWhiteSpace(T(loc?[T(g["id"])]))).Select(g=>
            {
                var key=T(g["id"]);
                var requires=Items(g["visibilityConditions"]).Select(r=>
                    T(r["conditionType"])=="CompleteCondition"?T(r["target"]):"unresolved").ToArray();
                var value=changes.LastOrDefault(x=>x.Quest==id&&x.Condition==key)?.To??Number(g["value"]);
                return new Objective(key,T(loc![key]),requires,Math.Max(value,1));
            }).ToArray();
            if(original==null && (goals.Length==0 || title==""&&!parent.ContainsKey(id)))continue;
            var chapter=parent.GetValueOrDefault(id);
            if(title=="")title=T(data[chapter!]?["localization"]?["en"]?[chapter+" name"])+" · "+goals[0].Text;
            var brief=T(loc?[T(q["description"])]);
            if(brief=="")brief=T(loc?[id+" description"]);
            // Only use the start note. Success and failure notes may reveal later events.
            if(story && brief=="" && q["notes"]?["Started"] is {} started)
                brief=T(loc?[T(started)+" questNoteText"]);
            var rewards=new List<string>();
            var contacts=new List<Contact>();
            var unlocks=new List<string>();
            foreach(var r in Items(q["rewards"]?["Success"]).Where(r=>!Yes(r["isHidden"])))
            {
                var target=T(r["target"]);var n=T(r["value"]);
                switch(T(r["type"]))
                {
                    case "Item":
                        var item=T(en[T(Items(r["items"]).FirstOrDefault()?["_tpl"])+" Name"]);
                        rewards.Add((item==""?"Item":item)+" × "+n);break;
                    case "Experience":rewards.Add("EXP +"+n);break;
                    case "TraderStanding":rewards.Add(T(en[target+" Nickname"])+" rep "+(n.StartsWith('-')?"":"+")+n);break;
                    case "LocationUnlock":unlocks.Add(Location(target));rewards.Add("Access · "+Location(target));break;
                    case "TraderUnlock":contacts.Add(new(target,T(en[target+" Nickname"])));break;
                    case "AssortmentUnlock":rewards.Add("Trader offer unlocked");break;
                    case "ProductionScheme":rewards.Add("Craft unlocked");break;
                    case "Skill":rewards.Add(target+" +"+n);break;
                }
            }
            var icon=story?"exit":T(q["type"]) switch{"Elimination"=>"aim","PickUp"=>"box",_=>"file"};
            var card=original??new Card(id,title,icon,story,brief,places,goals,rewards.ToArray(),trader,
                contacts.ToArray(),Names(unlocks),[]);
            card=card with {TraderName=who,SingleOnly=single,Early=opening!=null||LiveState.InitialOffer(id),NativeOnly=original==null};
            catalog.Add(card);
            report.Add(string.Join("\t",id,who,card.Title.Replace("\n"," "),string.Join(", ",card.Places),
                opening==null?"":opening.After??"Start",changes.Count-atStart,single));
        }
        var previous=plans.ToArray();
        var approvals=Individual.Read("config/individual.json");
        foreach(var (id,rule) in approvals)rule.Apply(id,data[id]!,plans);
        IndividualChecks.Run(data,plans,previous,approvals,check);
        Review(data,en,prices,Places,roots.Concat(parent.Keys).ToHashSet(),excluded,
            catalog.Select(c=>c.Id).ToHashSet(),previous,plans,approvals);
        var index=plans.ToDictionary(p=>(p.Quest,p.Condition));
        int[] Values(string id,JsonNode goal)=>index.GetValueOrDefault((id,T(goal["id"])))?.Values
            ??Enumerable.Repeat(Number(goal["value"]),3).ToArray();
        foreach(var q in all)
        foreach(var find in Goals(q).Where(g=>T(g["conditionType"])=="FindItem"))
        foreach(var hand in Goals(q).Where(g=>T(g["conditionType"])=="HandoverItem"))
            if(Signature(find)==Signature(hand)&&Number(find["value"])==Number(hand["value"])&&
                !Values(Key(q),find).SequenceEqual(Values(Key(q),hand)))
                throw new InvalidDataException("Mismatched mode targets "+Key(q));
        check(plans.Count>0&&plans.All(p=>!conflicts.Contains(p.Quest)&&!parent.ContainsKey(p.Quest)&&
            !Yes(data[p.Quest]!["isStoryQuest"])),"mode pairs, story and conflicts");
        check(campaign.Changes.All(c=>plans.Any(p=>p.Quest==c.Quest&&p.Condition==c.Condition&&
            p.Values.SequenceEqual(new[]{c.From,c.From,c.To}))),"Ground Zero mode targets");
        check(balance.Quests.All(q=>q.Value.Keys.All(k=>plans.Any(p=>p.Quest==q.Key&&p.Condition==k))),"valid mode overrides");
        File.WriteAllText("out/targets.json",JsonSerializer.Serialize(plans,JsonSerializerOptions.Web));
        check(earlyIds.All(id=>openings.Any(r=>r.Quest==id)),"configured early offers");
        check(catalog.Count>500 && roots.Count==10 && catalog.Any(c=>c.Title=="Operation Aquarius") &&
            catalog.Single(c=>c.Title=="Supply Plans").SingleOnly,"campaign catalog and conflicting branch");
        var expansion=new Expansion(openings.ToArray(),changes.ToArray());
        var path="out/campaign.expansion.json";
        File.WriteAllText(path,JsonSerializer.Serialize(expansion,JsonSerializerOptions.Web));
        var quests=all.Select(q=>json.Deserialize<Quest>(q.ToJsonString())!).ToDictionary(q=>q.Id);
        var before=json.Serialize(quests.Values.ToArray());
        try
        {
            (expansion with {Counts=[..expansion.Counts,expansion.Counts[0]]}).Apply(quests);
            throw new Exception("Invalid expansion accepted");
        }
        catch(InvalidDataException){check(before==json.Serialize(quests.Values.ToArray()),"reject duplicate atomically");}
        campaign.Apply(quests);
        Expansion.Read(path).Apply(quests);
        check(openings.All(r=>{
            var start=quests[new MongoId(r.Quest)].Conditions!.AvailableForStart!;
            return r.After==null?start.Count==0:start.Single().ConditionType=="Quest" &&
                start.Single().Status!.SetEquals([SPTarkov.Server.Core.Models.Enums.QuestStatusEnum.Success])&&
                start.Single().Target!.Item==r.After;
        }),"early starts require the assigned map unlock");
        check(changes.All(r=>quests[new MongoId(r.Quest)].Conditions!.AvailableForFinish!
            .Single(g=>g.Id.ToString()==r.Condition).Value==r.To),"all objective reductions");
        check(changes.All(r=>catalog.Any(c=>c.Id==r.Quest)) && openings.All(r=>catalog.Any(c=>c.Id==r.Quest)),
            "every changed quest in catalog");
        string Signature(JsonNode g)=>string.Join("/",Items(g["target"]).Select(T).Order());
        int Updated(string id,JsonNode c)=>changes.Concat(campaign.Changes)
            .FirstOrDefault(r=>r.Quest==id&&r.Condition==T(c["id"]))?.To??Number(c["value"]);
        var pairs=from q in all
                  from find in Goals(q).Where(g=>T(g["conditionType"])=="FindItem")
                  from hand in Goals(q).Where(g=>T(g["conditionType"])=="HandoverItem")
                  where Signature(find)==Signature(hand) && Number(find["value"])==Number(hand["value"])
                  select Updated(Key(q),find)==Updated(Key(q),hand);
        check(pairs.Any()&&pairs.All(ok=>ok),"matching acquisition and handover goals");
        check(catalog.Where(c=>!c.Story).All(c=>!string.IsNullOrWhiteSpace(c.Brief) &&
            c.Brief==T(data[c.Id]!["localization"]!["en"]![c.Id+" description"])),"all English trader descriptions");
        check(roots.All(id=>catalog.Any(c=>parent.GetValueOrDefault(c.Id)==id)),"all story chapters represented");
        check(openings.All(r=>!conflicts.Contains(r.Quest)&&!excluded.Contains(r.Quest)) &&
            !changes.Any(r=>conflicts.Contains(r.Quest)||excluded.Contains(r.Quest)),"event and branch exclusions");
        var ordered=baseCards.Select(b=>catalog.Single(c=>c.Id==b.Id)).Concat(catalog.Where(c=>c.NativeOnly)).ToArray();
        File.WriteAllText("out/Catalog.json",JsonSerializer.Serialize(ordered,JsonSerializerOptions.Web));
        File.WriteAllLines("out/quests.tsv",report);
        Console.WriteLine($"CATALOG {all.Length} templates, {ordered.Length} cards ({ordered.Count(c=>!c.Story)} trader), {openings.Count} openings ({openings.Count(r=>r.After==null)} start), {changes.Count} reductions");
    }
}
