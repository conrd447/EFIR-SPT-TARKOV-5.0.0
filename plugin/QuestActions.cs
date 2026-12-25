using EFT.Quests;
using System.Text.Json;
using SPTushonka.Common.Http;
using Preparation=Il2CppSystem.Threading.Tasks.Task<Diz.LanguageExtensions.OperationResult<EFT.InventoryLogic.QuestAcceptResult>>;
using Transaction=Il2CppSystem.Threading.Tasks.Task<Comfort.Common.IResult>;

namespace Efir.Client;

// All requests originate from the selected contract's button on Unity's main thread.
internal sealed class QuestActions
{
    private Preparation? preparation;
    private Transaction? transaction;
    private EFT.InventoryLogic.InventoryController? inventory;
    private static readonly List<QuestActions> detached=new();
    internal void Detach()
    {
        if(Busy&&!detached.Contains(this))detached.Add(this);
    }
    internal static void PollDetached()
    {
        for(int i=detached.Count-1;i>=0;i--)
            if(detached[i].Poll()!=null)detached.RemoveAt(i);
    }
    private Quest? submitted;
    private int prior;
    private float submittedAt;
    internal bool LastConfirmed {get;private set;}
    private Task<int>? verification;
    internal bool Busy=>preparation!=null||transaction!=null||verification!=null;

    private static async Task<int> Verify(string id,int prior)
    {
        // A missing transaction result is ambiguous. Never resubmit the operation.
        var body=JsonSerializer.Serialize(new{quest=id});
        int current=-1;
        foreach(int delay in new[]{150,450,1000,1600})
        {
            await Task.Delay(delay).ConfigureAwait(false);
            var result=await RequestHandler.PostJsonAsync("/efir/quest-status",body)
                .WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            using var doc=JsonDocument.Parse(result);
            var entry=doc.RootElement;
            if(entry.TryGetProperty("data",out var inner))entry=inner;
            if(!entry.TryGetProperty("quest",out var key)||key.GetString()!=id)return -1;
            current=entry.GetProperty("status").GetInt32();
            if(RadioModel.Confirmed(prior,current,true))break;
        }
        return current;
    }

    private static bool warned;
    internal static Dictionary<string,Quest> Visible(QuestController? controller,string? only=null)
    {
        var result=new Dictionary<string,Quest>();
        var book=controller?.Quests;
        if(book==null)return result;
        var count=book.Count;
        for(int i=0;i<count;i++)
        {
            try
            {
                var q=book[i];
                if(q==null || (int)q.QuestStatus is not (1 or 2 or 3 or 6))continue;
                var id=q.Id;
                if(id==null || only!=null && id!=only)continue;
                var template=q.Template;
                if(template==null || template.IsInvisible || template.IsMainQuest)continue;
                var card=Plugin.ById.GetValueOrDefault(id);
                if(card?.Story==true || !controller!.ValidateSide(q))continue;
                if(card?.Early!=true && !(q.IsVisible && book.IsVisibleToCurrentProfile(q)))continue;
                result[id]=q;
                if(only!=null)break;
            }
            catch(Exception e)
            {
                if(!warned)Plugin.Logger.LogWarning("Efir: cannot read one journal entry: "+e.Message);
                warned=true;
            }
        }
        return result;
    }

    internal string Submit(QuestController? controller,Entry item)
    {
        if(Busy)return "Waiting for the game";
        var q=Visible(controller,item.Card.Id).GetValueOrDefault(item.Card.Id);
        if(q==null || controller==null || q.Template==null ||
           !controller.Quests.CanAcceptanceOrFinishing(q.Template))
        {
            Plugin.Logger.LogWarning("Efir: native quest not available "+item.Card.Id);
            return "This task is not available in the journal";
        }
        prior=(int)q.QuestStatus;
        if(!RadioModel.CanAct(item.Card,item.NativeStatus,prior))return "Task status changed";
        Plugin.Logger.LogInfo($"Efir: user request {item.Card.Id}, native status {prior}");
        submitted=q;
        submittedAt=UnityEngine.Time.unscaledTime;
        if(prior==(int)EQuestStatus.AvailableForStart)
        {
            inventory=controller.InventoryController;
            if(inventory==null)return "Inventory controller unavailable";
            preparation=controller.AcceptQuest(q,false);
        }
        else transaction=controller.TryFinishQuestAsync(q);
        return Busy?"Waiting for SPT confirmation":"Request not confirmed";
    }

    internal string? Poll()
    {
        if(!Busy)return null;
        try
        {
            if(verification!=null){
                if(!verification.IsCompleted)return null;
                int authoritative=verification.GetAwaiter().GetResult();
                return End(authoritative>=0,authoritative);
            }
            if(preparation!=null)
            {
                if(!preparation.IsCompleted)return null;
                if(!preparation.IsCompletedSuccessfully || preparation.Result.Failed)
                    return End(false);
                // AcceptQuest only prepares the local operation. Submit its result exactly once.
                Diz.LanguageExtensions.OperationResult operation=preparation.Result;
                preparation=null;
                transaction=inventory!.TryRunNetworkTransaction(operation,null);
                Plugin.Logger.LogInfo("Efir: submitted inventory transaction "+submitted!.Id);
            }
            if(transaction==null)return CheckServer();
            if(!transaction.IsCompleted)return null;
            var result=transaction.IsCompletedSuccessfully?transaction.Result:null;
            if(result==null||result.Failed){
                Plugin.Logger.LogInfo("Efir: checking server journal, result="+(result==null?"absent":"failed"));
                return CheckServer();
            }
            var status=(int)submitted!.QuestStatus;
            if(RadioModel.Confirmed(prior,status,true))return End(true,status);
            if(UnityEngine.Time.unscaledTime-submittedAt<2)return null;
            return CheckServer();
        }
        catch(Exception e)
        {
            Plugin.Logger.LogWarning("Efir: journal transaction failed: "+e.Message);
            return End(false);
        }
    }

    private string? CheckServer()
    {
        transaction=null;
        verification=Verify(submitted!.Id,prior);
        return null;
    }

    private string End(bool ok,int status=-1)
    {
        preparation=null;
        transaction=null;
        inventory=null;
        verification=null;
        LastConfirmed=RadioModel.Confirmed(prior,status,ok);
        Plugin.Logger.LogInfo($"Efir: request {submitted?.Id} finished, server result={ok}, status={status}");
        submitted=null;
        return LastConfirmed ? prior==1?"Task accepted":"Task turned in" : ok?"SPT journal has not recorded the change.":"Unable to verify the SPT journal. No retry sent.";
    }
}
