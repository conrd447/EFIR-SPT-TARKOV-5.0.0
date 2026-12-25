using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using EFT.UI;
using Il2CppInterop.Runtime;
using UnityEngine;
using UObject=UnityEngine.Object;

namespace Efir.Client;

[BepInPlugin("com.konjak.efir","EFIR","1.0.0")]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource Logger=null!;
    internal static Card[] Cards=[];
    internal static Dictionary<string,Card> ById=new();
    private TasksListener? listener;

    internal static string Page="";
    public override void Load()
    {
        Logger=Log;
        using var stream=typeof(Plugin).Assembly.GetManifestResourceStream("Efir.Radio.json")
            ?? throw new InvalidDataException("Missing Efir.Radio.json");
        var local=new LocalResources(Path.Combine(BepInEx.Paths.GameRootPath,"SPT_Runtime","SPT_Data"));
        local.Load();
        using var reader=new StreamReader(stream);
        using var expanded=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(local.Expand(reader.ReadToEnd())));
        Cards=RadioModel.Read(expanded);
        using var page=new StreamReader(typeof(Plugin).Assembly.GetManifestResourceStream("Efir.Live.html")!);
        Page=local.Expand(page.ReadToEnd());
        ById=Cards.ToDictionary(c=>c.Id);
        RadioFeedback.Install();
        listener=AddComponent<TasksListener>();
        Log.LogInfo($"Efir: {Cards.Length} English contracts loaded, Character / EFIR");
    }

    public override bool Unload()
    {
        RadioFeedback.Remove();
        if(listener)UObject.Destroy(listener);
        return true;
    }
}

public sealed class TasksListener(IntPtr pointer) : MonoBehaviour(pointer)
{
    private TasksScreen? screen;
    private RadioPanel? panel;
    private float nextScan;

    private InventoryScreen? inventory;
    private LocalizedText? caption;
    private float nextCaption;
    private void UpdateCaption()
    {
        if(Time.unscaledTime<nextCaption)return;
        nextCaption=Time.unscaledTime+.35f;
        if(!inventory || !inventory!.isActiveAndEnabled)
            inventory=UObject.FindFirstObjectByType(Il2CppType.Of<InventoryScreen>())?.TryCast<InventoryScreen>();
        var label=inventory && inventory!._tasksScreen && !inventory._tasksScreen.IsInRaid &&
            inventory._tabDictionary!=null && inventory._tabDictionary.TryGetValue(EInventoryTab.Quests,out var tab)
            ?tab.LocalizedText:null;
        if(caption && caption!=label)caption!.UpdateLocale();
        caption=label;
        if(caption)caption!.SetLabelText("EFIR");
    }

    public void Update()
    {
        try
        {
            QuestActions.PollDetached();
            try { UpdateCaption(); }
            catch(Exception e){nextCaption=Time.unscaledTime+10;Plugin.Logger.LogWarning("Radio label: "+e.Message);}
            if(!screen)
            {
                Clear();
                if(Time.unscaledTime<nextScan)return;
                nextScan=Time.unscaledTime+.12f;
                screen=UObject.FindFirstObjectByType(Il2CppType.Of<TasksScreen>())?.TryCast<TasksScreen>();
            }
            if(screen is null || !screen.isActiveAndEnabled || !screen.gameObject.activeInHierarchy ||
               screen._questController==null || screen.IsInRaid)
            {
                Clear();
                screen=null;
                return;
            }
            var journal=screen._questController;
            var profile=journal?.Profile;
            if(profile is null){Clear();return;}
            if(panel==null)
            {
                panel=new RadioPanel(screen);
                Plugin.Logger.LogInfo("Efir: Radio mounted on TasksScreen");
            }
            panel.Tick(profile,journal);
        }
        catch(Exception e)
        {
            Plugin.Logger.LogError("Efir: Tasks UI error, retrying in 5s: "+e);
            screen=null;
            nextScan=Time.unscaledTime+5;
            Clear();
        }
    }

    private void Clear()
    {
        panel?.Dispose();
        panel=null;
    }
    public void OnDisable(){Clear();if(caption)caption!.UpdateLocale();caption=null;}
    public void OnDestroy()=>Clear();
}
