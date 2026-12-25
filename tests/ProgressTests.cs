using Efir;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

internal static class ProgressTests
{
    internal static void Run(RadioMod mod, Action<bool,string> check, SPTarkov.Server.Core.Utils.JsonUtil json)
    {
        const string intro="6895bbb0e7dac53c7c08797b", cans="657315df034d76585f032e01";
        const string kill="6a54a310b22ea41cf1c54a20", mount="657333fee3fbaa77d3b5cd7c";
        const string therapist="54cb57776803fa99248b456e", ragman="5ac3b934156ae10c4430e83c";
        const string skier="58330581ace78e27b8b10cee", map="5714dbc024597771384a510d";
        var first=new QuestStatus { StartTime=0, StatusTimers=[], QId=new MongoId(intro), Status=QuestStatusEnum.AvailableForFinish };
        var task=new QuestStatus { StartTime=0, StatusTimers=[], QId=new MongoId(cans), Status=QuestStatusEnum.Started, CompletedConditions=[mount] };
        var pmc=new PmcData {
            Quests=[first,task],
            TradersInfo=new(){
                [new MongoId(therapist)]=new TraderInfo { Unlocked=true },
                [new MongoId(ragman)]=new TraderInfo { Unlocked=true },
                [new MongoId(skier)]=new TraderInfo { Unlocked=true }
            },
            TaskConditionCounters=new(){
                [new MongoId("6a54a310da83b6a8b870762d")]=new TaskConditionCounter { SourceId=task.QId, Value=1 },
                [new MongoId(mount)]=new TaskConditionCounter { SourceId=first.QId, Value=77 }
            },
            UnlockedLocations=[]
        };
        var before=json.Serialize(pmc);
        var snapshot=mod.ReadProgress(pmc);
        check(json.Serialize(pmc)==before,"read-only profile projection");
        check(snapshot.Contacts.Length==0 && snapshot.Locations.Length==0,"no early contacts or map");
        var goals=snapshot.Contracts.Single(c=>c.Id==cans).Goals;
        check(goals.Single(g=>g.Id==kill) is { Count:1, Completed:false },"nested counter progress");
        check(goals.Single(g=>g.Id==mount) is { Count:null, Completed:true },"ignore counter belonging to another quest");
        check(snapshot.Contracts.Single(c=>c.Id==Interchange.Id).Status==null,"missing status stays unknown");
        first.Status=QuestStatusEnum.Success;
        pmc.UnlockedLocations!.Add(map);
        var second=mod.ReadProgress(pmc);
        check(second.Contacts.ToHashSet().SetEquals([therapist,ragman]) && second.Locations.SequenceEqual([map]),"story contacts and location");
        check(snapshot.Contracts.Single(c=>c.Id==intro).Status==QuestStatusEnum.AvailableForFinish &&
              snapshot.Locations.Length==0,"detached snapshot");
        pmc.Quests!.Add(new QuestStatus { StartTime=0, StatusTimers=[], QId=new MongoId(Interchange.Id), Status=QuestStatusEnum.Success });
        check(mod.ReadProgress(pmc).Contacts.Contains(skier),"Skier after Interchange");
        pmc.TradersInfo![new MongoId(skier)].Disabled=true;
        check(!mod.ReadProgress(pmc).Contacts.Contains(skier),"disabled trader suppressed");
        check(mod.ReadProgress(new PmcData()).Contracts.All(c=>c.Status==null),"no state shared between profiles");
    }
}

