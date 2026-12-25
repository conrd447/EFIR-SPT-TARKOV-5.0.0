using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using Path=System.IO.Path;

namespace Efir;

public record DifficultyRequest([property:System.Text.Json.Serialization.JsonPropertyName("mode")] int Mode=-1):SPTarkov.Server.Core.Models.Utils.IRequestData;

[Injectable]
public sealed class DifficultyRouter(JsonUtil json,Difficulty service):StaticRouter(json,[
    new RouteAction<DifficultyRequest>("/efir/difficulty",(_,request,id,_,ct)=>service.Handle(request,id,ct))
]);

// The shared templates retain the common campaign openings. Only return copies with
// quantities from the approved, compiled TargetPlan for the requesting PMC.
public sealed class DifficultyTable
{
    private readonly Dictionary<string,TargetPlan[]> plans;
    private readonly Dictionary<string,QuestCondition> pools=new();
    public DifficultyTable(TargetPlan[] targets,IReadOnlyDictionary<MongoId,Quest> db,JsonUtil json,string data)
    {
        if(targets.Length==0)throw new InvalidDataException("No target plans");
        plans=targets.GroupBy(p=>p.Quest).ToDictionary(g=>g.Key,g=>g.ToArray());
        foreach(var (id,group) in plans)
        {
            var quest=db[new MongoId(id)];
            if(quest.IsStoryQuest!=false||group.Select(p=>p.Condition).Distinct().Count()!=group.Length)
                throw new InvalidDataException("Protected quest or duplicate objective "+id);
            foreach(var p in group){
                var goal=quest.Conditions!.AvailableForFinish!.Single(c=>c.Id.ToString()==p.Condition);
                if(p.Values.Length!=3||p.Values.Any(v=>v<1||v>p.Values[0])||goal.ConditionType is not ("CounterCreator" or "HandoverItem" or "FindItem"))
                    throw new InvalidDataException("Invalid target "+p.Condition);
            }
            if(group[0].Pool==null)continue;
            using var input=File.OpenRead(data);
            using var raw=JsonDocument.Parse(input);
            var original=JsonNode.Parse(raw.RootElement.GetProperty(id).GetRawText())!;
            Individual.Merge(original,group);
            var first=original["conditions"]!["AvailableForFinish"]![0]!;
            first["value"]=group[0].Pool;
            pools[id]=json.Deserialize<QuestCondition>(first.ToJsonString())!;
        }
    }

    private static bool Keep(PmcData pmc,string id)=>pmc.Quests?.Any(q=>q.QId.ToString()==id && (int)q.Status is not (0 or 1 or 2 or 9))==true;
    public Quest Project(Quest q,PmcData pmc,QuestMode mode)
    {
        var id=q.Id.ToString();
        if(q.IsStoryQuest!=false||!plans.TryGetValue(id,out var group)||Keep(pmc,id))return q;
        var conditions=q.Conditions!;
        List<QuestCondition> finish=mode==QuestMode.Speedrun&&pools.TryGetValue(id,out var pooled)?[pooled]:
            conditions.AvailableForFinish!.Select(g=>group.FirstOrDefault(p=>p.Condition==g.Id.ToString()) is {} p?
                g with {Value=p.Values[(int)mode]}:g).ToList();
        return q with {Conditions=conditions with {AvailableForFinish=finish}};
    }
    public object Response(QuestMode? mode,PmcData pmc)
    {
        var goals=new Dictionary<string,Dictionary<string,int>>();
        if(mode!=null)foreach(var (id,group) in plans)
        {
            if(Keep(pmc,id))continue;
            var shown=mode==QuestMode.Speedrun&&pools.ContainsKey(id)?group.Take(1):group;
            goals[id]=shown.ToDictionary(p=>p.Condition,p=>p.Values[(int)mode]);
        }
        return new {ok=true,mode=mode==null?-1:(int)mode.Value,goals};
    }
}

[Injectable(InjectionType.Singleton, OnLoadOrder.Preload+2)]
public sealed class Difficulty(SaveServer saves,JsonUtil json,TemplateTable templates,ISptLogger<Difficulty> logger):IOnLoad
{
    private readonly SemaphoreSlim writing=new(1,1);
    private static Difficulty? active;
    private DifficultyTable? table;
    private static readonly string Folder=Path.GetDirectoryName(typeof(Difficulty).Assembly.Location)!;
    private const string Error="{\"ok\":false}";

    public Task OnLoadAsync(CancellationToken token)
    {
        try{
            var plans=JsonSerializer.Deserialize<TargetPlan[]>(File.ReadAllText(Path.Combine(Folder,"targets.json")),JsonSerializerOptions.Web)!;
            var rules=new DifficultyTable(plans,templates.Quests!,json,Path.Combine(Folder,"../../../SPT_Data/database/templates/quests.json"));
            var harmony=new Harmony("local.efir.difficulty");
            harmony.Patch(AccessTools.Method(typeof(QuestHelper),nameof(QuestHelper.GetClientQuests)),
                postfix:new HarmonyMethod(typeof(Difficulty),nameof(ListPostfix)));
            harmony.Patch(AccessTools.Method(typeof(QuestHelper),nameof(QuestHelper.GetQuestFromDb)),
                postfix:new HarmonyMethod(typeof(Difficulty),nameof(QuestPostfix)));
            table=rules;active=this;
            logger.Info($"Efir: character difficulty ready ({plans.Length} targets)");
        }catch(Exception e){logger.Error("Efir: difficulty disabled",e);}
        return Task.CompletedTask;
    }

    private static QuestMode? Selected(SptProfile profile)
    {
        if(profile.SptData?.ExtensionData?.TryGetValue(CharacterModes.Key,out var value)!=true)return null;
        var item=JsonSerializer.SerializeToNode(value);
        if(item?["character"]?.ToString()!=profile.CharacterData?.PmcData?.Id?.ToString())return null;
        return item?["version"]?.ToString()=="1"&&Enum.TryParse<QuestMode>(item["mode"]?.ToString(),out var m)&&Enum.IsDefined(m)?m:null;
    }

    private static void ListPostfix(MongoId sessionId,ref List<Quest> __result)
    {
        if(active?.table is not {} rules||!active.Saves.GetProfiles().TryGetValue(sessionId,out var p)||
           p.CharacterData?.PmcData is not {} pmc||Selected(p) is not {} mode)return;
        __result=__result.Select(q=>rules.Project(q,pmc,mode)).ToList();
    }
    private SaveServer Saves=>saves;
    private static void QuestPostfix(PmcData? pmcData,ref Quest? __result)
    {
        if(__result==null||active?.table is not {} rules||pmcData?.SessionId is not {} session||
           !active.Saves.GetProfiles().TryGetValue(session,out var p)||p.CharacterData?.PmcData?.Id!=pmcData.Id||
           Selected(p) is not {} mode)return;
        __result=rules.Project(__result,pmcData,mode);
    }

    public async ValueTask<string> Handle(DifficultyRequest request,MongoId session,CancellationToken ct)
    {
        if(active!=null&&active!=this)return await active.Handle(request,session,ct);
        await writing.WaitAsync(ct);
        try{
            if(table==null||request.Mode is <-1 or >2||!saves.GetProfiles().TryGetValue(session,out var p)||
               p.CharacterData?.PmcData is not {Id:not null} pmc||p.SptData==null)return Error;
            var mode=Selected(p);
            if(request.Mode>=0 && mode!=(QuestMode)request.Mode){
                var raid=p.InraidData?.Location;
                if(!string.IsNullOrEmpty(raid)&&!raid.Equals("none",StringComparison.OrdinalIgnoreCase))return Error;
                var snapshot=Encoding.UTF8.GetBytes(json.Serialize(p)!);
                var changed=CharacterModes.Prepare(snapshot,(QuestMode)request.Mode,false,
                    new DirectoryInfo(Path.Combine(Folder,"../../../../ModBackups/Efir-difficulty")));
                var before=p.SptData.ExtensionData;
                var next=(p.SptData with {ExtensionData=before==null?[]:new(before)}).ExtensionData!;
                next[CharacterModes.Key]=JsonSerializer.SerializeToElement(changed["spt"]![CharacterModes.Key]);
                try{
                    p.SptData.ExtensionData=next;
                    if(Selected(p)!=(QuestMode)request.Mode||await saves.SaveProfileAsync(session,CancellationToken.None)<0)
                        throw new IOException("Difficulty save failed");
                }catch{p.SptData.ExtensionData=before;throw;}
                mode=Selected(p);
                logger.Info("Efir: difficulty saved "+mode);
            }
            return JsonSerializer.Serialize(table.Response(mode,pmc));
        }catch(Exception e){logger.Error("Efir: profile difficulty request failed",e);return Error;}
        finally{writing.Release();}
    }
}
