using System.Collections.Concurrent;
using UnityEngine;
using Vuplex.WebView;
using NativeTask=Il2CppSystem.Threading.Tasks.Task;
using Script=Il2CppSystem.Threading.Tasks.Task<string>;
using Handler=System.Action<Il2CppSystem.Object,Vuplex.WebView.EventArgs<string>>;

namespace Efir.Client;

// Everything comes from the embedded page. No web server or session token.
internal sealed class WebPanel : IDisposable
{
    private readonly CanvasWebViewPrefab view;
    private readonly ConnectionSound sound=new();
    private readonly GameObject shade;
    private float showAt;
    private int showFrame;
    private bool revealed;
    private readonly DifficultyClient difficulty=new();
    private readonly NativeTask init;
    private readonly ConcurrentQueue<string> messages=new();
    private Handler? handler;
    private Script? poll;
    private float next;
    private bool loaded,ready,native,disposed;
    private readonly long start=Environment.TickCount64;
    private string? sent;
    private static readonly string DisplayFile=Path.Combine(BepInEx.Paths.ConfigPath,"Efir-display-v2.txt");
    private static readonly string Shots=Path.Combine(BepInEx.Paths.GameRootPath,"Efir","out","GameScreens","VHS");
    private int shot=-1;
    private bool journalVisible;
    private float captureAt;
    private static int opens;
    private readonly int opening=++opens;
    private static readonly string run=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
    private string Prefix=>Path.Combine(Shots,run+"-"+opening+"-");
    private static int display=RadioSettings.Read(DisplayFile,60,80);

    // A user-requested local capture is restricted to this radio window.
    private void CaptureFrame()
    {
        if(shot<0||Time.unscaledTime<captureAt)return;
        try{
            ScreenCapture.CaptureScreenshot(Prefix+shot.ToString("D2")+".png");
            if(shot++==0){captureAt=Time.unscaledTime+.55f;return;}
            if(shot==2){captureAt=Time.unscaledTime+.4f;return;}
            if(shot>24){
                File.Move(Path.Combine(Shots,"capture.once"),Path.Combine(Shots,run+"-capture.done"),true);
                shot=-1;
            }else captureAt=Time.unscaledTime+.18f;
        }catch(Exception e){shot=-1;Plugin.Logger.LogWarning("Efir capture: "+e.Message);}
    }

    public WebPanel(Transform parent)
    {
        view=CanvasWebViewPrefab.Instantiate();
        shade=new GameObject("Efir.Warmup",new[]{Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>()});
        try
        {
            var rect=view.transform.Cast<RectTransform>();
            rect.SetParent(parent,false);
            rect.anchorMin=Vector2.zero;
            rect.anchorMax=Vector2.one;
            rect.offsetMin=rect.offsetMax=Vector2.zero;
            rect.localScale=Vector3.one;
            shade.layer=parent.gameObject.layer;
            var cover=shade.transform.Cast<RectTransform>();
            cover.SetParent(parent,false);
            cover.anchorMin=Vector2.zero;cover.anchorMax=Vector2.one;
            cover.offsetMin=cover.offsetMax=Vector2.zero;
            shade.AddComponent<UnityEngine.UI.Image>().color=new Color(.025f,.055f,.09f,1);
            if(File.Exists(Path.Combine(Shots,"capture.once"))){
                shot=0;
                CaptureFrame();
            }
            sound.Begin();
            difficulty.Begin(-1);
            view.Resolution=1;
            view.InitialUrl="";
            view.KeyboardEnabled=false;
            view.HoveringEnabled=true;
            view.ScrollingEnabled=true;
            view.ScrollingSensitivity*=4;
            view.DragMode=DragMode.DragWithinPage;
            view.ClickingEnabled=true;
            init=view.WaitUntilInitialized();
        }
        catch { Dispose(); throw; }
    }

    private void OnMessage(Il2CppSystem.Object sender,Vuplex.WebView.EventArgs<string> args)
    {
        var message=args.Value;
        if(!disposed && message is {Length: <= 32768} && message.StartsWith("EFIR:"))
            messages.Enqueue(message[5..]);
    }

    private bool Settings(string message)
    {
        if(message=="journal-visible"){journalVisible=true;return true;}
        if(message.StartsWith("volume:")&&int.TryParse(message[7..],out var level)){sound.Set(level);return true;}
        if(message.StartsWith("mode:")&&int.TryParse(message[5..],out var mode)){difficulty.Begin(mode);return true;}
        if(!message.StartsWith("crt:")||!int.TryParse(message[4..],out var n)||n is <-100 or >100 or 0)return false;
        display=n;
        try{File.WriteAllText(DisplayFile,n.ToString());}
        catch(Exception e){Plugin.Logger.LogWarning("Efir display: "+e.Message);}
        return true;
    }
    public string? Tick(string payload,EFT.Quests.QuestController? controller,bool holdJournal)
    {
        if(!ready && Environment.TickCount64-start>18000)throw new TimeoutException("Page did not acknowledge input bridge");
        if(!init.IsCompleted)return null;
        if(!init.IsCompletedSuccessfully)throw new InvalidOperationException("Vuplex initialization failed");
        var web=view.WebView;
        if(!loaded)
        {
            try
            {
                handler=(Action<Il2CppSystem.Object,Vuplex.WebView.EventArgs<string>>)OnMessage;
                web.MessageEmitted+=handler;
            }
            catch(Exception e)
            {
                handler=null;
                Plugin.Logger.LogWarning("Efir: using JS polling: "+e.Message);
            }
            
            
            // Render actual data on the first frame even if the bridge starts later.
            var html=Plugin.Page.Replace("<script>const cards=",
                "<script>window.efirDisplay={volume:"+sound.Volume+",strength:"+Math.Abs(display)+",enabled:"+(display>0?"true":"false")+"};const cards=");
            web.LoadHtml(LiveState.InitialPage(html,payload));
            loaded=true;
            sent=payload;
            next=Time.unscaledTime+0.5f;
            Plugin.Logger.LogInfo("Efir: page submitted with initial quest data");
            return null;
        }

        while(messages.TryDequeue(out var command))
        {
            if(Settings(command))continue;
            if(command=="ready")
            {
                ready=native=true;
                sent=null;
                Plugin.Logger.LogInfo("Efir: live radio HTML ready (Vuplex)");
                web.PostMessage("EFIR:connected");
            }
            else if(native){sent=null;return command;}
        }

        if(poll!=null && poll.IsCompleted)
        {
            var result=poll.IsCompletedSuccessfully?LiveState.PollResult(poll.Result):null;
            poll=null;
            if(result!=null)
            {
                if(!ready)Plugin.Logger.LogInfo("Efir: live radio HTML ready (JS)");
                ready=true;
                if(result!="ready"&&!Settings(result)){sent=null;return result;}
            }
        }
        if(ready){
            if(difficulty.Poll(controller) is {} response){
                if(native)web.PostMessage("EFIR:mode:"+response);
                else web.ExecuteJavaScript("window.efirModeResult("+response+")");
            }
            // Vuplex can emit messages while ExecuteJavaScript's Task never completes.
            // Ready is emitted after DOMContentLoaded. Keep the opaque cover for two
            // more frames and a short compositor delay, independent of JS return values.
            if(!revealed){
                if(showAt==0){showAt=Time.unscaledTime+.20f;showFrame=Time.frameCount+2;}
                if(Time.unscaledTime>=showAt&&Time.frameCount>=showFrame){
                    shade.SetActive(false);revealed=true;
                    Plugin.Logger.LogInfo("Efir: showing full radio (DOM ready)");
                }
            }
            if(revealed&&shot>=0&&(shot==1||journalVisible))CaptureFrame();
        }
        if(holdJournal&&ready)return null;
        if(native)
        {
            if(payload!=sent){web.PostMessage("EFIR:"+payload);sent=payload;}
        }
        else if(poll==null && Time.unscaledTime>=next)
        {
            next=Time.unscaledTime+.15f;
            poll=web.ExecuteJavaScript("window.efirPoll && window.efirPoll("+(payload==sent?"null":payload)+")");
            if(ready)sent=payload;
        }
        return null;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        sound.Dispose();
        if(shade)UnityEngine.Object.Destroy(shade);
        if(!view)return;
        view.gameObject.SetActive(false);
        try { if(handler!=null)view.WebView.MessageEmitted-=handler; }catch{}
        try { view.Destroy(); }
        catch { UnityEngine.Object.Destroy(view.gameObject); }
    }
}
