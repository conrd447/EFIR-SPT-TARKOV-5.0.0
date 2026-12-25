using EFT;
using EFT.Quests;

namespace Efir.Client;

internal static class ProfileReader
{
    private static bool warned;
    private static void Warn(Exception e)
    {
        if(!warned)Plugin.Logger.LogWarning("Efir: partial journal entry: "+e.Message);
        warned=true;
    }

    // Daily, weekly and locally added tasks may not exist when the client DLL is built.
    private static Card? FromJournal(Quest q)
    {
        var t=q.Template;
        if(t==null || string.IsNullOrWhiteSpace(q.Name) || t.IsMainQuest || t.IsInvisible)return null;
        var goals=new List<Objective>();
        if(q.Conditions!=null && q.Conditions.TryGetValue(EQuestStatus.AvailableForFinish,out var list))
        {
            for(int i=0;i<list.Count;i++)
            {
                var c=list[i];
                if(c==null || c.HiddenByDefault || string.IsNullOrWhiteSpace(c.FormattedDescription))continue;
                goals.Add(new(c.id.ToString(),c.FormattedDescription,[],Math.Max(1,(int)c.value)));
            }
        }
        var trader=t.TraderId??"";
        var issuer=Plugin.Cards.FirstOrDefault(c=>c.Trader==trader)?.TraderName;
        bool single=q.Conditions==null||q.Conditions.TryGetValue(EQuestStatus.Fail,out var failures)&&failures.Count>0;
        return new(q.Id,q.Name,"file",false,q.Description??"",[],goals.ToArray(),[],trader,[],[],[],issuer,single,false,true);
    }

    internal static Entry[] Read(Profile profile,QuestController? controller)
    {
        var states=new Dictionary<string,State>();
        var cards=new Dictionary<string,Card>(Plugin.ById);
        var book=QuestActions.Visible(controller);
        var quests=profile.QuestsData;
        for(int i=0;quests!=null && i<quests.Count;i++)
        {
            var data=quests[i];
            if(data==null)continue;
            var id=data.Id;
            if(id==null || !cards.TryGetValue(id,out var card))continue;
            if(!card.Story && (int)data.Status==1 && !book.ContainsKey(id))continue;
            var goals=new Dictionary<string,GoalState>();
            states[id]=new State((int)data.Status,goals,false);
            foreach(var goal in card.Goals)
            {
                try
                {
                    var key=new MongoID(goal.Id);
                    var complete=data.CompletedConditions?.Contains(key)==true;
                    goals[goal.Id]=new(complete);
                }
                catch(Exception ex){Warn(ex);}
            }
        }
        foreach(var (id,q) in book)
        {
            try
            {
                if(!cards.TryGetValue(id,out var card))
                {
                    card=FromJournal(q);
                    if(card==null)continue;
                    cards[id]=card;
                }
                if(id=="63a9b36cc31b00242d28a99f"&&q.Conditions.TryGetValue(EQuestStatus.AvailableForFinish,out var list)&&list.Count==1){
                    var goal=card.Goals.SingleOrDefault(g=>g.Id==list[0].id.ToString());
                    if(goal!=null)cards[id]=card=card with {Goals=[goal with {Text="Eliminate Scavs with melee weapons across any of the six eligible locations",Value=3}]};
                }
                var goals=states.GetValueOrDefault(id)?.Goals??new();
                var status=(int)q.QuestStatus;
                states[id]=new State(status,goals,false);
                var allowed=status is 1 or 3 && controller!.Quests.CanAcceptanceOrFinishing(q.Template);
                states[id]=new State(status,goals,allowed);
                foreach(var goal in card.Goals)
                {
                    try
                    {
                        var condition=q.GetCondition(new MongoID(goal.Id));
                        if(condition==null || condition.value<1)continue;
                        var complete=goals.GetValueOrDefault(goal.Id)?.Complete==true;
                        int target=Math.Max(1,(int)condition.value);
                        int? count=null;
                        if(status==2 && q.ProgressCheckers is {} checks &&
                            checks.TryGetValue(condition,out var checker) && checker!=null)
                        {
                            var current=checker.CurrentValue;
                            if(double.IsFinite(current) && current>=0)count=(int)current;
                        }
                        goals[goal.Id]=new(complete,count,target);
                        if(status==2 && !complete && condition.TryCast<ConditionHandoverItem>() is {} handover &&
                           controller!.CanHandoverItems(q,handover,true,false))
                            goals[goal.Id]=new(false,count,target,true);
                    }
                    catch(Exception ex){Warn(ex);}
                }
            }
            catch(Exception e){Warn(e);}
        }
        var known=new HashSet<string>();
        foreach(var trader in cards.Values.Select(c=>c.Trader).Where(id=>id.Length==24).Distinct())
        {
            try
            {
                if(profile.TradersInfo.TryGetValue(new MongoID(trader),out var info) && info.Unlocked)known.Add(trader);
            }
            catch(Exception e){Warn(e);}
        }
        var language=LocalizationManager.Instance?.Culture;
        return RadioModel.Journal(cards.Values.ToArray(),states,known,
            language?.StartsWith("ru",StringComparison.OrdinalIgnoreCase)==true?"Неизвестный контакт":RadioModel.Unknown);
    }
}
