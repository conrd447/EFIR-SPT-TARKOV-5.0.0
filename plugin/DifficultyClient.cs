using System.Text.Json;
using EFT.Quests;
using SPTushonka.Common.Http;

namespace Efir.Client;

internal sealed class DifficultyClient
{
    private Task<string>? pending;
    private static async Task<string> Fetch(int mode)
    {
        try{
            return await RequestHandler.PostJsonAsync("/efir/difficulty","{\"mode\":"+mode+"}").WaitAsync(TimeSpan.FromSeconds(15));
        }catch(Exception e){Plugin.Logger.LogWarning("Efir: "+e.Message);return "";}
    }

    internal void Begin(int mode)
    {
        if(pending==null&&mode is >=-1 and <=2)pending=Fetch(mode);
    }

    internal string? Poll(QuestController? controller)
    {
        if(pending==null||!pending.IsCompleted)return null;
        var response=pending;pending=null;
        try{
            using var doc=JsonDocument.Parse(response.Result);
            var result=doc.RootElement;
            if(result.TryGetProperty("data",out var inner))result=inner;
            if(!result.GetProperty("ok").GetBoolean())return "{\"ok\":false}";
            int mode=result.GetProperty("mode").GetInt32();
            bool reload=false;
            if(mode>=0)reload=Refresh(controller,result.GetProperty("goals"));
            Plugin.Logger.LogInfo("Efir: server difficulty "+mode);
            return JsonSerializer.Serialize(new{ok=true,mode,reload});
        }catch(Exception ex){
            Plugin.Logger.LogWarning("Efir difficulty: "+ex.Message);
            return "{\"ok\":false}";
        }
    }

    // Only update native targets. EFT owns status changes, counters, handover and rewards.
    private static bool Refresh(QuestController? controller,JsonElement targets)
    {
        var book=controller?.Quests;
        if(book==null)return true;
        bool reload=false;
        for(int i=0;i<book.Count;i++){
            try{
                var q=book[i];
                if(q==null||q.Template==null||q.Template.IsMainQuest||(int)q.QuestStatus is not (0 or 1 or 2 or 9)||
                    !targets.TryGetProperty(q.Id,out var values))continue;
                if(q.Id=="63a9b36cc31b00242d28a99f"&&q.Conditions.TryGetValue(EQuestStatus.AvailableForFinish,out var parts)&&
                    parts.Count!=values.EnumerateObject().Count()){
                    reload=true;continue;
                }
                foreach(var field in values.EnumerateObject()){
                    var goal=q.GetCondition(new EFT.MongoID(field.Name));
                    if(goal!=null&&goal.value!=field.Value.GetInt32())goal.value=field.Value.GetInt32();
                }
            }catch(Exception e){reload=true;Plugin.Logger.LogWarning("Efir target refresh: "+e.Message);}
        }
        return reload;
    }
}
