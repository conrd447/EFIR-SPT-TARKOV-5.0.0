using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using UObject=UnityEngine.Object;

namespace Efir.Client;

[BepInPlugin("com.konjak.efir","EFIR","1.0.2")]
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
