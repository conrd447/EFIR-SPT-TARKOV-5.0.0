using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UI;
using UObject=UnityEngine.Object;

namespace Efir.Client;

// All Unity work happens on the main thread. The window owns only its own objects.
internal sealed class RadioPanel : IDisposable
{
    private static readonly Color Surface=new(.075f,.135f,.20f,1),
        Focus=new(.13f,.285f,.435f,1), Ice=new(.70f,.85f,.97f,1);
    private readonly GameObject root,window,launcher;
    private readonly Canvas canvas;
    private readonly Font font;
    private readonly List<UnityEngine.Events.UnityAction> actions=[];
    private Entry[] entries=[];
    private bool open;
    private float refresh;
    private IntPtr profileKey;
    private QuestActions requests=new();
    private EFT.Quests.QuestController? controller;
    private string notice="Select an active task to hand over items";

    private readonly Queue<Entry> batch=new();
    private AcceptanceBatch? operation;
    private string? inFlight;

    private void EndBatch(string? error=null)
    {
        if(operation==null)return;
        notice=operation.Summary+(error==null?"":" · "+error);
        Plugin.Logger.LogInfo("Efir: "+notice);
        RadioFeedback.Finish(operation);
        operation=null;inFlight=null;
        refresh=0;
    }
    private WebPanel? web;
    private int retries;
    private string payload="null",lastLog="";

    private void Request(Entry row)
    {
        try { notice=requests.Submit(controller,row); if(!requests.Busy)refresh=0; }
        catch(Exception e)
        {
            batch.Clear();
            Plugin.Logger.LogWarning("Efir request: "+e.Message);
            notice="Request denied. Check the Tasks tab";
        }
        refresh=0;
    }

    private EFT.UI.QuestObjectiveView? objective;
    private Il2CppSystem.Threading.Tasks.Task? handing;
    private CanvasGroup? handoverGroup;

    // Let EFT draw its picker above the journal without disabling the WebView.
    private void BehindPicker()
    {
        var host=screen.GetComponentInParent<Canvas>().rootCanvas;
        var bounds=host.transform.Cast<RectTransform>().rect;
        var rect=window.transform.Cast<RectTransform>();
        handoverGroup=window.GetComponent<CanvasGroup>()??window.AddComponent<CanvasGroup>();
        handoverGroup.blocksRaycasts=false;
        rect.SetParent(screen.transform,false);
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);
        rect.position=host.transform.TransformPoint(bounds.center);
        rect.sizeDelta=canvas.transform.Cast<RectTransform>().rect.size;
        rect.localScale=Vector3.one*(bounds.width/rect.sizeDelta.x*
            host.transform.lossyScale.x/screen.transform.lossyScale.x);
    }

    private void ReleaseObjective()
    {
        handing=null;
        if(handoverGroup && window && root)
        {
            var rect=window.transform.Cast<RectTransform>();
            rect.SetParent(root.transform,false);
            rect.localScale=Vector3.one;
            rect.anchorMin=Vector2.zero;
            rect.anchorMax=Vector2.one;
            rect.offsetMin=rect.offsetMax=Vector2.zero;
            handoverGroup!.blocksRaycasts=true;
        }
        handoverGroup=null;
        if(objective)
        {
            try { objective!.Close(); }
            finally { UObject.Destroy(objective!.gameObject);objective=null; }
        }
    }

    private void Give(string[] parts)
    {
        refresh=0;
        notice="Check eligible items at the trader";
        if(controller==null || parts.Length!=3 || !entries.Any(e=>e.Card.Id==parts[1] &&
            e.NativeStatus==2 && e.Progress.GetValueOrDefault(parts[2])?.CanGive==true))return;
        try
        {
            var q=QuestActions.Visible(controller,parts[1]).GetValueOrDefault(parts[1]);
            if(q==null || (int)q.QuestStatus!=2)return;
            var condition=q.GetCondition(new EFT.MongoID(parts[2]))?.TryCast<EFT.Quests.ConditionHandoverItem>();
            if(condition==null || !controller.CanHandoverItems(q,condition,true,false))return;
            var block=screen.GetComponentInChildren<EFT.UI.QuestObjectivesView>(true);
            var prefab=block?block._objectivePrefab:null;
            if(!prefab)
            {
                foreach(var obj in Resources.FindObjectsOfTypeAll(Il2CppType.Of<EFT.UI.QuestObjectivesView>()))
                {
                    prefab=obj.TryCast<EFT.UI.QuestObjectivesView>()?._objectivePrefab;
                    if(prefab)break;
                }
            }
            if(!prefab)return;
            // Keep a private objective alive while EFT owns the picker and transaction.
            objective=UObject.Instantiate(prefab!,root.transform,false);
            objective.transform.localPosition=new Vector3(-20000,-20000,0);
            objective.Show(q,condition,controller,controller.InventoryController,null,false,"");
            handing=objective.QuestHandover(q)??throw new InvalidOperationException("No handover dialog");
            if(!handing.IsCompleted)BehindPicker();
        }
        catch(Exception ex)
        {
            Plugin.Logger.LogWarning("Efir handover: "+ex.Message);
            ReleaseObjective();
        }
    }

    private void Receive(string command)
    {
        if(command=="close")
        {
            SetOpen(false);
            return;
        }
        if(command.StartsWith("journal:") && open)
        {
            var target=command switch {
                "journal:main"=>screen._mainQuestToggleSpawner,
                "journal:side"=>screen._defaultQuestsToggleSpawner,
                "journal:daily"=>screen._dailyQuestsToggleSpawner,
                "journal:notes"=>screen._notesToggleSpawner,
                "journal:items"=>screen._questItemsToggleSpawner,
                _=>null
            };
            var toggle=target && target!.gameObject.activeInHierarchy?target.SpawnedObject:null;
            if(toggle && toggle!.IsInteractable())
            {
                SetOpen(false);
                toggle.isOn=true;
            }
            else if(command=="journal:all")SetOpen(false);
            else {notice="This section is unavailable in the journal";refresh=0;}
            return;
        }
        if(!open || requests.Busy || batch.Count>0)return;
        if(command.StartsWith("give:")){Give(command.Split(':'));return;}
        var items=LiveState.Parse(command,entries);
        if(items.Length==0){notice="Refreshing tasks";refresh=0;return;}
        if(command.StartsWith("bulk:")||items.Length>1){
            operation=new AcceptanceBatch(items.Select(e=>e.Card.Id));
            RadioFeedback.Begin(operation);
        }
        foreach(var item in items)batch.Enqueue(item);
        refresh=0;
    }

    private readonly EFT.UI.TasksScreen screen;
    private float nextLayout;

    // Position relative to EFT's actual tab row, without modifying its toggle group.
    private void LayoutRadio()
    {
        var host=screen.transform.Cast<RectTransform>();
        var bounds=host.rect;
        var rect=launcher.transform.Cast<RectTransform>();
        const float width=126, height=36;
        float x=12, y=Math.Max(0,bounds.height-height-10), scale=1;
        var daily=screen._dailyQuestsToggleSpawner;
        if(daily && daily.gameObject.activeInHierarchy)
        {
            var tab=daily.transform.Cast<RectTransform>();
            var edge=host.InverseTransformPoint(tab.TransformPoint(tab.rect.xMax,tab.rect.center.y,0));
            float start=edge.x+8, limit=bounds.xMax-8;
            foreach(var sibling in new[]{screen._notesToggleSpawner,screen._questItemsToggleSpawner})
            {
                if(!sibling || !sibling.gameObject.activeInHierarchy)continue;
                var other=sibling.transform.Cast<RectTransform>();
                var left=host.InverseTransformPoint(other.TransformPoint(other.rect.xMin,other.rect.center.y,0));
                if(Math.Abs(left.y-edge.y)<height && left.x>=edge.x-1)limit=Math.Min(limit,left.x-6);
            }
            if(start+80<=limit && start>=bounds.xMin && edge.y<=bounds.yMax && edge.y>=bounds.yMin)
            {
                scale=Math.Min(1,(limit-start)/width);
                x=start-bounds.xMin;
                y=Math.Max(0,bounds.yMax-edge.y-height*scale/2);
            }
        }
        rect.localScale=Vector3.one*scale;
        rect.anchoredPosition=new Vector2(x,-y);
    }

    internal RadioPanel(EFT.UI.TasksScreen tasks)
    {
        screen=tasks;
        root=new GameObject("Efir.Radio",new[]{Il2CppType.Of<RectTransform>()});
        try
        {
            canvas=root.AddComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=31000;
            root.AddComponent<GraphicRaycaster>();
            font=Resources.GetBuiltinResource(Il2CppType.Of<Font>(),"LegacyRuntime.ttf").Cast<Font>();
            if(!font)throw new InvalidOperationException("Unity UI font unavailable");
            var launch=ButtonAt(tasks.gameObject,"EFIR",12,0,126,36,()=>SetOpen(true));
            launcher=launch.Background.gameObject;
            launch.Label.alignment=TextAnchor.MiddleCenter;
            launcher.name="EFIR.Tab";
            launch.Background.color=Focus;
            var accent=Node(launcher,"Underline",0,34,126,2).gameObject.AddComponent<Image>();
            accent.color=Ice;
            accent.raycastTarget=false;
            launcher.AddComponent<LayoutElement>().ignoreLayout=true;
            LayoutRadio();
            var shade=Node(root,"Modal",0,0,0,0);
            shade.anchorMin=Vector2.zero;
            shade.anchorMax=Vector2.one;
            shade.offsetMin=shade.offsetMax=Vector2.zero;
            window=shade.gameObject;
            window.AddComponent<Image>().color=new Color(.02f,.045f,.075f,1);
            window.SetActive(false);
            root.SetActive(false);
        }
        catch { Dispose(); throw; }
    }

    private static RectTransform Node(GameObject parent,string name,float x,float y,float width,float height)
    {
        var obj=new GameObject(name,new[]{Il2CppType.Of<RectTransform>()});
        obj.layer=parent.layer;
        var rect=obj.transform.Cast<RectTransform>();
        rect.SetParent(parent.transform,false);
        rect.anchorMax=rect.anchorMin=rect.pivot=new Vector2(0,1);
        rect.sizeDelta=new Vector2(width,height);
        rect.anchoredPosition=new Vector2(x,-y);
        return rect;
    }

    private Text Label(GameObject parent,string text,int x,int y,int w,int h,int size,Color color)
    {
        var label=Node(parent,"Label",x,y,w,h).gameObject.AddComponent<Text>();
        label.raycastTarget=false;
        label.font=font;
        label.fontSize=size;
        label.color=color;
        label.supportRichText=false;
        label.alignment=TextAnchor.UpperLeft;
        label.resizeTextForBestFit=true;
        label.resizeTextMinSize=14;
        label.resizeTextMaxSize=size;
        label.text=text;
        return label;
    }

    private (Text Label,Image Background) ButtonAt(GameObject parent,string caption,int x,int y,int w,int h,Action click)
    {
        var obj=Node(parent,"Control",x,y,w,h).gameObject;
        var image=obj.AddComponent<Image>();
        image.color=Surface;
        var button=obj.AddComponent<Button>();
        button.targetGraphic=image;
        UnityEngine.Events.UnityAction handler=click;
        actions.Add(handler);
        button.onClick.AddListener(handler);
        var label=Label(obj,caption,12,0,w-24,h,19,Ice);
        label.alignment=TextAnchor.MiddleLeft;
        return (label,image);
    }

    private void SetOpen(bool value)
    {
        if(open==value)return;
        open=value;
        retries=0;
        refresh=0;
        launcher.SetActive(!open);
        root.SetActive(open);
        if(open)RadioFeedback.Enter();
        else {RadioFeedback.Leave();operation=null;inFlight=null;}
        if(!open)
        {
            batch.Clear();
            web?.Dispose();
            web=null;
            payload="null";
        }
        window.SetActive(open);
    }

    internal void Tick(EFT.Profile profile,EFT.Quests.QuestController? live)
    {
        if(profileKey!=profile.Pointer)
        {
            if(open)SetOpen(false);
            profileKey=profile.Pointer;
            ReleaseObjective();
            requests.Detach();
            requests=new();
            notice="Select an active task to hand over items";
            entries=[];
        }
        if(open)canvas.scaleFactor=Math.Max(.1f,Math.Min(Screen.width/1440f,Screen.height/900f));
        controller=live;
        if(!open && Time.unscaledTime>=nextLayout){nextLayout=Time.unscaledTime+.5f;LayoutRadio();}
        if(requests.Poll() is {} result)
        {
            if(!requests.LastConfirmed)batch.Clear(); // Never repeat a transaction after an unconfirmed response.
            notice=result;
            if(operation!=null&&inFlight!=null){
                operation.Record(inFlight,requests.LastConfirmed);
                inFlight=null;
                if(batch.Count==0)EndBatch(requests.LastConfirmed?null:result);
            }
            refresh=0;
        }
        if(handing!=null)
        {
            if(!handing.IsCompleted)return;
            notice=handing.IsCompletedSuccessfully?"Journal refreshed":"Check handover at the trader";
            ReleaseObjective();
            window.SetActive(open);
            refresh=0;
        }
        if(!open)return;
        if(!requests.Busy && batch.TryDequeue(out var next)){
            if(operation!=null)inFlight=next.Card.Id;
            Request(next);
            if(operation!=null&&!requests.Busy){
                inFlight=null;
                if(batch.Count==0)EndBatch(notice);
            }
        }
        if(operation==null&&Time.unscaledTime>=refresh)
        {
            refresh=Time.unscaledTime+2;
            entries=ProfileReader.Read(profile,controller);
            var report=$"journal {entries.Length} cards, {entries.Count(e=>e.NativeStatus==1&&e.Actionable)} offers, {entries.Count(e=>e.NativeStatus==2)} active, {entries.Count(e=>e.NativeStatus==3)} ready";
            if(report!=lastLog){Plugin.Logger.LogInfo("Efir: "+report);lastLog=report;}
            payload=LiveState.Serialize(entries,controller!=null,requests.Busy||batch.Count>0,notice);
        }
        try
        {
            web??=new WebPanel(window.transform);
            if(web.Tick(payload,controller,operation!=null) is {} command)Receive(command);
        }
        catch(Exception e)
        {
            Plugin.Logger.LogWarning("Efir: radio view error: "+e);
            web?.Dispose();
            web=null;
            // Retry the same embedded page once. Leave the stock journal accessible on failure.
            if(++retries>1)SetOpen(false);
        }
    }

    public void Dispose()
    {
        RadioFeedback.Leave();
        requests.Detach();
        batch.Clear();
        // A picker may already have been destroyed by EFT on a scene transition.
        // Still release the browser and the overlay in that case.
        try { ReleaseObjective(); }
        catch(Exception e){Plugin.Logger.LogWarning("Efir: closing handover: "+e.Message);}
        try { web?.Dispose(); }
        catch(Exception e){Plugin.Logger.LogWarning("Efir: closing web view: "+e.Message);}
        web=null;
        if(launcher){launcher.SetActive(false); UObject.Destroy(launcher);}
        if(root){ root.SetActive(false); UObject.Destroy(root); }
        actions.Clear();
    }
}
