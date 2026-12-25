using EFT.Quests;
using EFT.UI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace Efir.Client;

// Only intercept quest presentation while the EFIR window owns a request.
// QuestController, rewards and the journal continue to receive every event.
internal static class RadioFeedback
{
    private static readonly Harmony Hooks=new("local.efir.radio.feedback");
    private static AcceptanceBatch? batch;
    private static bool inRadio;
    private const float Gain=.70f;
    private static GUISounds? gui;

    internal static void Install()
    {
        try{
            Hooks.Patch(AccessTools.Method(typeof(QuestNotificationManager),"DisplayCommonQuestNotification"),
                prefix:new HarmonyMethod(typeof(RadioFeedback),nameof(BeforeCard)));
            Hooks.Patch(AccessTools.Method(typeof(GUISounds),"PlayUISound"),
                prefix:new HarmonyMethod(typeof(RadioFeedback),nameof(BeforeSound)));
            Plugin.Logger.LogInfo("Efir: quest presentation hooks ready");
        }catch(Exception e){
            Hooks.UnpatchSelf();
            Plugin.Logger.LogWarning("Efir: quest presentation hooks unavailable: "+e.Message);
        }
    }

    internal static void Remove(){Leave();Hooks.UnpatchSelf();}
    internal static void Enter()=>inRadio=true;
    internal static void Leave(){batch=null;gui=null;inRadio=false;}
    internal static void Begin(AcceptanceBatch operation)=>batch=operation;

    private static bool BeforeCard(Quest __0)
    {
        if(batch==null||__0==null)return true;
        return !batch.Suppress(__0.Id,(int)__0.QuestStatus);
    }

    private static bool BeforeSound(GUISounds __instance,EUISoundType __0)
    {
        if(!inRadio||__0 is not (EUISoundType.QuestStarted or EUISoundType.QuestFinished or
            EUISoundType.QuestCompleted or EUISoundType.QuestSubTrackComplete))return true;
        gui=__instance;
        if(batch!=null&&__0==EUISoundType.QuestStarted)return false;
        return !Play(__instance,__0);
    }

    private static bool Play(GUISounds source,EUISoundType type)
    {
        try{
            var clip=source._UISounds?.GetUIClip(type);
            if(!clip)return false;
            source.PlaySound(clip,false,true,Gain);
            return true;
        }catch(Exception e){Plugin.Logger.LogWarning("Efir: quest sound: "+e.Message);return false;}
    }

    internal static void Finish(AcceptanceBatch operation)
    {
        if(batch!=operation)return;
        batch=null;
        if(operation.Accepted==0||!inRadio)return;
        try{
            if(!gui)gui=UnityEngine.Object.FindFirstObjectByType(Il2CppType.Of<GUISounds>())?.TryCast<GUISounds>();
            if(gui)gui!.PlayUISound(EUISoundType.QuestStarted);
            else Plugin.Logger.LogWarning("Efir: GUI sound player not found");
        }catch(Exception e){Plugin.Logger.LogWarning("Efir: batch sound: "+e.Message);}
    }
}
