using Efir.Client;
using EFT.UI;

// Run the production listener against a minimal UI with no scene-search API.
// This is a deterministic lifecycle test, not a Unity frame-rate benchmark.
internal static class ListenerChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var listener=new TasksListener(IntPtr.Zero);
        listener.Step(0); // Client startup before the common UI exists.
        var ui=CommonUI.Instance=new CommonUI();
        var inventory=ui.InventoryScreen;
        var tasks=inventory._tasksScreen;
        var label=inventory._tabDictionary[EInventoryTab.Quests].LocalizedText;

        for(int frame=0;frame<7200;frame++)listener.Step(150+frame*1000/120);
        check(CommonUI.Probes is >0 and <=401 && RadioPanel.Mounts==0,
            "60s at 120 Hz with inventory closed: bounded UI probes and no panel");

        inventory.isActiveAndEnabled=true;
        inventory.ScreenController.InRaid=true;
        tasks.isActiveAndEnabled=true;
        listener.Step(60200);
        inventory.ScreenController.InRaid=false;
        tasks.IsInRaid=true;
        listener.Step(60400);
        check(RadioPanel.Mounts==0 && label.Writes==0 && tasks.Reads==0,"raid inventory and raid journal ignored");

        tasks.IsInRaid=false;
        tasks.isActiveAndEnabled=false;
        listener.Step(60600);
        listener.Step(60800);
        check(label.Writes==1 && RadioPanel.Mounts==0,"label set once without opening journal");
        tasks.isActiveAndEnabled=true;
        listener.Step(61000);
        listener.Step(61008);
        check(RadioPanel.Mounts==1 && RadioPanel.Ticks==2,"open panel ticks each frame");
        tasks.isActiveAndEnabled=false;
        listener.Step(61016);
        check(RadioPanel.Closes==1 && RadioPanel.Ticks==2,"immediate disposal on tab change");

        tasks.isActiveAndEnabled=true;
        listener.Step(61200);
        tasks.IsInRaid=true;
        listener.Step(61208);
        check(RadioPanel.Closes==2 && label.Restores==1,"raid transition releases browser owner and restores tab");
        tasks.IsInRaid=false;
        listener.Step(61400);
        inventory._tasksScreen=new TasksScreen {isActiveAndEnabled=true};
        listener.Step(61600);
        check(RadioPanel.Mounts==4 && RadioPanel.Closes==3,"rebind when EFT replaces the journal");
        CommonUI.Instance=null;
        listener.Step(61800);
        listener.OnDisable();
        listener.OnDestroy();
        check(RadioPanel.Closes==4 && label.Restores==2,"scene teardown is idempotent");
    }
}

namespace UnityEngine
{
    public class MonoBehaviour
    {
        public MonoBehaviour(IntPtr pointer=default) {}
        public bool isActiveAndEnabled {get;set;}
        public static implicit operator bool(MonoBehaviour? value)=>value is not null;
    }
}

namespace EFT.UI
{
    internal class CommonUI : UnityEngine.MonoBehaviour
    {
        public static int Probes;
        public static CommonUI? Instance {get;set;}
        public static bool Instantiated {get{Probes++;return Instance!=null;}}
        public InventoryScreen InventoryScreen {get;}=new();
    }
    internal class InventoryScreen : UnityEngine.MonoBehaviour
    {
        public Controller ScreenController {get;}=new();
        public TasksScreen _tasksScreen {get;set;}=new();
        public Dictionary<EInventoryTab,Tab> _tabDictionary {get;}=new(){{EInventoryTab.Quests,new()}};
    }
    internal enum EInventoryTab { Quests }
    internal class Tab : UnityEngine.MonoBehaviour { public LocalizedText LocalizedText {get;}=new(); }
    internal class LocalizedText : UnityEngine.MonoBehaviour
    {
        public int Writes,Restores;
        public void SetLabelText(string text)=>Writes++;
        public void UpdateLocale()=>Restores++;
    }
    internal class Controller { public bool InRaid {get;set;} public object Profile {get;}=new(); }
    internal class TasksScreen : UnityEngine.MonoBehaviour
    {
        public bool IsInRaid {get;set;}
        public int Reads;
        private readonly Controller journal=new();
        public Controller _questController {get{Reads++;return journal;}}
    }
}

namespace Efir.Client
{
    internal static class QuestActions { public static void PollDetached(){} }
    internal static class Plugin { public static Log Logger {get;}=new(); }
    internal class Log
    {
        public void LogInfo(string message){}
        public void LogWarning(string message)=>throw new Exception(message);
        public void LogError(string message)=>throw new Exception(message);
    }
    internal sealed class RadioPanel : IDisposable
    {
        public static int Mounts,Closes,Ticks;
        public RadioPanel(TasksScreen screen)=>Mounts++;
        public void Tick(object profile,Controller? journal)=>Ticks++;
        public void Dispose()=>Closes++;
    }
}
