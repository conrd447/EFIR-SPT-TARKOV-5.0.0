using EFT.UI;
using UnityEngine;

namespace Efir.Client;

public sealed class TasksListener(IntPtr pointer) : MonoBehaviour(pointer)
{
    private TasksScreen? screen;
    private RadioPanel? panel;
    private LocalizedText? caption;
    private long nextCheck;

    private void SetCaption(LocalizedText? label)
    {
        if(ReferenceEquals(caption,label) || caption==label)return;
        var previous=caption;
        caption=null;
        try
        {
            if(previous)previous!.UpdateLocale();
            if(label)label!.SetLabelText("EFIR");
        }
        catch(Exception e){Plugin.Logger.LogWarning("Efir: tab label unavailable: "+e.Message);}
        caption=label;
    }

    public void Update()=>Step(Environment.TickCount64);

    internal void Step(long now)
    {
        // The listener survives scene changes, including raids. Use the existing UI
        // hierarchy and a managed clock so sleeping frames never enter Unity.
        if(panel is null && now<nextCheck)return;
        try
        {
            QuestActions.PollDetached();
            if(now>=nextCheck)
            {
                nextCheck=now+150;
                var ui=CommonUI.Instantiated?CommonUI.Instance:null;
                var inventory=ui?ui!.InventoryScreen:null;
                if(!inventory || !inventory!.isActiveAndEnabled || inventory.ScreenController?.InRaid==true)
                {
                    Reset();
                    return;
                }
                var tasks=inventory._tasksScreen;
                if(!tasks || (tasks!.isActiveAndEnabled && tasks.IsInRaid))
                {
                    Reset();
                    return;
                }
                if(screen!=tasks)ClearPanel();
                screen=tasks;
                var tabs=inventory._tabDictionary;
                SetCaption(tabs!=null && tabs.TryGetValue(EInventoryTab.Quests,out var tab) && tab
                    ?tab.LocalizedText:null);
            }

            // While mounted, tear down on the very first frame the tab closes.
            if(!screen || !screen!.isActiveAndEnabled){ClearPanel();return;}
            if(screen.IsInRaid){Reset();return;}
            var journal=screen._questController;
            var profile=journal?.Profile;
            if(profile is null){ClearPanel();return;}
            if(panel==null)
            {
                panel=new RadioPanel(screen);
                Plugin.Logger.LogInfo("Efir: Radio mounted on TasksScreen");
            }
            panel.Tick(profile,journal);
        }
        catch(Exception e)
        {
            nextCheck=now+5000;
            Plugin.Logger.LogError("Efir: Tasks UI error, retrying in 5s: "+e);
            Reset();
        }
    }

    private void ClearPanel()
    {
        var old=panel;
        panel=null;
        screen=null;
        old?.Dispose();
    }

    private void Reset()
    {
        ClearPanel();
        SetCaption(null);
    }
    public void OnDisable()=>Reset();
    public void OnDestroy()=>Reset();
}
