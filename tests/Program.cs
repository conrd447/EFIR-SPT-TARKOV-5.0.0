using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;

using Efir;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using Path = System.IO.Path;

var root = Path.GetFullPath("../SPT_Runtime");
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    var file = Path.Combine(root,name.Name+".dll");
    return File.Exists(file) ? Assembly.LoadFrom(file) : null;
};
Directory.CreateDirectory("out");
try
{
    if(args is ["--profile-copy"])
    {
        CharacterChecks.Run(root);
    }
    else if(args is ["--client"])
    {
        ClientChecks.Run();
        File.WriteAllText("out/status.log","PASS");
    }
    else
    {
        Check(root);
        File.WriteAllText("out/status.log","CLIENT_PENDING");
    }
}
catch(Exception e)
{
    File.WriteAllText("out/status.log",e.ToString());
    Console.Error.WriteLine(e);
    Environment.ExitCode = 1;
}

static void Check(string root)
{
    var campaign = Campaign.Read("config/campaign.json");
    var db = root+"/SPT_Data/database/";
    JsonNode Load(string path) => JsonNode.Parse(File.ReadAllText(db+path+".json"))!;
    var data = Load("templates/quests");
    var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(root+"/SPT.Server.exe").ProductVersion!;
    Console.WriteLine(version);
    void Assert(bool ok,string label)
    {
        if(!ok) throw new InvalidDataException(label);
        Console.WriteLine("PASS  "+label);
    }
    var metadata = new Metadata();
    Assert(metadata.ModGuid=="com.konjak.efir" && metadata.Version.ToString()=="1.0.0","Forge server ID and version");
    Assert(metadata.SptVersion.IsSatisfied(new SemanticVersioning.Version(version.Split('-', '+')[0])) &&
           !metadata.SptVersion.IsSatisfied(new SemanticVersioning.Version("5.1.0")), "SPT version");
    var json = new SPTarkov.Server.Core.Utils.JsonUtil([new SPTarkov.Server.Core.Utils.Json.SptJsonConverterRegistrator()]);
    var quests = campaign.Contracts.Select(c=>json.Deserialize<Quest>(data[c.Id]!.ToJsonString())!)
        .ToDictionary(q=>q.Id);
    string Snapshot() => json.Serialize(quests.Values.ToArray())!;
    string before = Snapshot();
    var last = campaign.Changes.Last();
    foreach(var bad in new[]{last with { From = 999 }, last with { To = 0 },
        last with { Kind = "FindItem" }, last with { Quest = campaign.Contracts[0].Id }})
    {
        try
        {
            (campaign with { Changes = [campaign.Changes[0],bad] }).Apply(quests);
            throw new Exception("Invalid rule accepted");
        }
        catch(InvalidDataException) { Assert(Snapshot()==before, "atomic rejection "+bad.Kind+" / "+bad.To); }
    }

    var expected = JsonNode.Parse(before)!.AsArray();
    foreach(var change in campaign.Changes)
    {
        var q = expected.Single(q=>q!["_id"]!.ToString()==change.Quest)!;
        var condition = q["conditions"]!["AvailableForFinish"]!.AsArray()
            .Single(c=>c!["id"]!.ToString()==change.Condition)!;
        Assert(condition["value"]!.GetValue<double>() == change.From, "baseline "+change.Condition);
        condition["value"]=change.To;
    }
    var table = Activator.CreateInstance<SPTarkov.Server.Core.Models.Spt.Tables.TemplateTable>(); table.GetType().GetProperty("Quests")!.SetValue(table,quests);
    var logger = DispatchProxy.Create<SPTarkov.Common.Models.Logging.ISptLogger<RadioMod>, TestLog>();
    var config=json.Deserialize<SPTarkov.Server.Core.Models.Spt.Config.QuestConfig>(
        File.ReadAllText(root+"/SPT_Data/configs/quest.json"))!;
    table.GetType().GetProperty("VariableGroups")!.SetValue(table,json.Deserialize<List<SPTarkov.Server.Core.Models.Eft.Quests.VariableGroupData>>(File.ReadAllText(db+"templates/variableGroups.json")));
    var helper=new SPTarkov.Server.Core.Helpers.Quest.MainStoryChapterHelper(table,new SPTarkov.Server.Core.Utils.TimeUtil(),config);
    var testPmc=new SPTarkov.Server.Core.Models.Eft.Common.PmcData{Variables=[],Quests=[]};
    var offers=new[]{"5936d90786f7742b1420ba5b","657315df034d76585f032e01"}.Select(id=>new MongoId(id)).ToArray();
    var other=new MongoId("5fd9fad9c1ce6b1a3b486d00");
    var gates=config.HiddenVariableGates!.Count;
    Assert(offers.All(id=>!helper.HiddenGateMet(id,testPmc)),"SPT hides both before radio");
    var mod = new RadioMod(table,logger,config);
    mod.OnLoadAsync(default).GetAwaiter().GetResult();
    Assert(offers.All(id=>helper.HiddenGateMet(id,testPmc)),"SPT exposes both radio quests without trader flag");
    Assert(config.HiddenVariableGates.Count==gates-2 && !helper.HiddenGateMet(other,testPmc) &&
        testPmc.Variables.Count==0 && testPmc.Quests.Count==0,"other gates and profile untouched");
    Assert(JsonNode.DeepEquals(expected, JsonNode.Parse(Snapshot())), "IOnLoad changed only configured counts");
    Assert(campaign.Apply(quests)==0 && JsonNode.DeepEquals(expected,JsonNode.Parse(Snapshot())), "idempotence");

    ProgressTests.Run(mod,Assert,json);
    foreach (var kind in new[]{"quest","boss"})
    {
        var scenario = campaign with { Rules = [new(kind,"sample","Sandbox",["first","second"])] };
        var completed = new HashSet<string>{"first"};
        Assert(!scenario.Allows(true,kind,"sample","Sandbox",completed), kind+" locked");
        completed.Add("second");
        Assert(scenario.Allows(true,kind,"sample","Sandbox",completed) &&
               !scenario.Allows(false,kind,"sample","Sandbox",completed), kind+" respects SPT");
    }

    var en=Load("locales/global/en");
    var chapter=data[campaign.Chapter]!;
    Assert(Load("templates/mainQuests")["chapters"]![0]!["ChapterId"]!.ToString()==campaign.Chapter,
           "first chapter");
    var steps=chapter["conditions"]!["AvailableForFinish"]!.AsArray();
    var intro=steps[0]!["target"]!.ToString();

    const string interchangeId=Interchange.Id;
    var follow=data[interchangeId]!;
    string[] Prerequisites(JsonArray starts) => starts
        .Where(c=>c!["conditionType"]!.ToString()=="Quest")
        .Select(c=>c!["status"]!.AsArray().Single()!.GetValue<int>()==4 &&
                   (c["availableAfter"]?.GetValue<int>()??0)==0
            ? c["target"]!.ToString() : throw new InvalidDataException("Unsupported quest gate"))
        .ToArray();
    var followStarts=follow["conditions"]!["AvailableForStart"]!.AsArray();
    var nextStage=new {
        id=interchangeId,
        places=new[]{en[follow["location"]+" Name"]!.ToString()},
        after=Prerequisites(followStarts)
    };
    Assert(steps.Any(s=>s!["target"]!.ToString()==interchangeId) &&
           nextStage.places.Single()==campaign.Maps["Interchange"] &&
           followStarts.Count==1 && nextStage.after.Single()==intro,"Interchange requires completed Ground Zero");
    var cards=new List<object>();
    foreach(var spec in campaign.Contracts)
    {
        string id=spec.Id;
        var q=data[id]!;
        var loc=q["localization"]!["en"]!;
        var conditions=q["conditions"]!;
        var starts=conditions["AvailableForStart"]!.AsArray();
        bool story=spec.Note!=null;
        var after=id==intro ? Array.Empty<string>() : Prerequisites(starts);
        Assert(conditions["Fail"]!.AsArray().Count==0 && (id==intro
            ? story && starts.Single()!["conditionType"]!.ToString()=="Quest"
              && starts.Single()!["target"]!.ToString()==campaign.Chapter
              && starts.Single()!["status"]!.AsArray().Single()!.GetValue<int>()==2
            : starts.All(c=>c!["conditionType"]!.ToString()=="Quest" ||
              c["conditionType"]!.ToString()=="GlobalVariableValue" && c["compareMethod"]!.ToString()==">=")),
            "gates "+id);
        var title=loc[id+" name"]!.ToString();
        var places=new HashSet<string>();
        var goals=new List<object>();
        if(id==interchangeId)
        {
            goals.AddRange(Interchange.Goals(data,intro));
            Assert(goals.Count==3 && spec.NoteFrom==intro && story,"Interchange dialogue and alternative exits");
        }
        else foreach(var c in conditions["AvailableForFinish"] !.AsArray().OfType<JsonObject>())
        {
            var cid=c["id"]!.ToString();
            var value=quests[new MongoId(id)].Conditions!.AvailableForFinish!.Single(x=>x.Id.ToString()==cid).Value!.Value;
            var nested=c["counter"]?["conditions"]?.AsArray()??[];
            var maps=nested.Where(x=>x!["conditionType"]!.ToString()=="Location")
                .SelectMany(x=>x!["target"]!.AsArray()).Select(x=>x!.ToString()).ToArray();
            foreach(var map in maps)places.Add(campaign.Maps[map]);
            var kill=nested.SingleOrDefault(x=>x!["conditionType"]!.ToString()=="Kills");
            bool common=kill!=null && maps.Contains("Sandbox") &&
                (kill["target"]!.ToString()=="Any" || kill["target"]!.ToString()=="Savage" &&
                 kill["savageRole"]!.AsArray().Any(x=>x!.ToString()=="assault"));
            var requires=c["visibilityConditions"]!.AsArray().Select(x=>
                x!["conditionType"]!.ToString()=="CompleteCondition"?x["target"]!.ToString():
                throw new InvalidDataException("Unknown visibility condition")).ToArray();
            goals.Add(new {id=cid,text=loc[cid]!.ToString(),value,common,requires,old=c["value"]!.GetValue<int>()});
        }
        if(story) title = chapter["localization"]!["en"]![campaign.Chapter+" name"]+" · "+loc[conditions["AvailableForFinish"]![0]!["id"]!.ToString()];
        // A broad exit counter can include the very map awarded for this step.
        // For story steps, prefer the assigned quest location in the radio.
        if((story || places.Count==0) && q["location"]!.ToString()!="any")
        {
            places.Clear();
            var home=en[q["location"]+" Name"]!.ToString();
            places.Add(home);
        }
        var rewards=new List<string>();
        var unlocks=new List<string>();
        var contacts=new List<string>();
        foreach(var reward in q["rewards"]!["Success"]!.AsArray().OfType<JsonObject>())
        {
            if(reward["isHidden"]?.GetValue<bool>()==true)continue;
            var target=reward["target"]?.ToString();
            var amount=reward["value"]?.ToString();
            switch(reward["type"]!.ToString())
            {
                case "Experience": rewards.Add("EXP +"+amount);break;
                case "Item": rewards.Add(en[reward["items"]![0]!["_tpl"]+" Name"]+" × "+amount);break;
                case "TraderStanding": rewards.Add("Reputation +"+amount);break;
                case "TraderUnlock": contacts.Add(target!); break;
                case "TraderDialogueUnlock": break;
                case "LocationUnlock":
                    var location=en[target+" Name"]!.ToString();
                    unlocks.Add(location);
                    rewards.Add("Access · "+location);
                    break;
                default: throw new InvalidDataException("Unknown reward");
            }
        }
        if(contacts.Count>0)rewards.Add("Contacts and dialogue × "+contacts.Count);
        var trader=q["traderId"]!.ToString();
        var people=contacts.Select(key=>new {key,name=en[key+" Nickname"]!.ToString()});
        var noteSource=data[spec.NoteFrom??id]!["localization"]!["en"]!;
        var brief=story?noteSource[spec.Note!]!.ToString():loc[q["description"]!.ToString()]!.ToString();
        Assert(!string.IsNullOrWhiteSpace(brief) && (story
            ? brief==data[spec.NoteFrom??id]!["localization"]!["en"]![spec.Note!]!.ToString()
            : brief==loc[id+" description"]!.ToString() && title==loc[id+" name"]!.ToString()),"original English text "+id);
        if(id==interchangeId)
        {
            title=chapter["localization"]!["en"]![campaign.Chapter+" name"]+" · "+places.Single();

            Assert(unlocks.SequenceEqual([campaign.Maps["bigmap"]]) && contacts.Count==1 &&
                en[contacts.Single()+" Nickname"]!.ToString()=="Skier","Interchange rewards");
        }
        if(id==intro) Assert(places.SetEquals([campaign.Maps["Sandbox"]]) &&
            unlocks.SequenceEqual(nextStage.places),"Ground Zero awards Interchange only on turn-in");
        cards.Add(new {id,title,story,brief,spec.Icon,places,goals,rewards,trader,people,unlocks,after,
            gated=starts.Any(c=>c!["conditionType"]!.ToString()=="GlobalVariableValue")});
        Console.WriteLine($"{title} | {string.Join(", ",places)} | {string.Join(", ",rewards)}");
    }
    var output=JsonSerializer.Serialize(cards,JsonSerializerOptions.Web);
    File.WriteAllText("out/Radio.json",output);
    Catalog.Build(data.AsObject(),en,Load("templates/mainQuests"),Load("templates/variableGroups"),
        JsonNode.Parse(File.ReadAllText(root+"/SPT_Data/configs/quest.json"))!,campaign,json,Assert);
    var local=new Efir.Client.LocalResources(root+"/SPT_Data");
    local.Load();
    File.WriteAllText("out/Compact.json",local.Pack(File.ReadAllText("out/Catalog.json")));
    var portraits=new Dictionary<string,string>();
    foreach(var dir in Directory.GetDirectories(root+"/SPT_Data/database/traders"))
    {
        var path=Path.Combine(dir,"base.json");
        if(!File.Exists(path))continue;
        var avatar=JsonNode.Parse(File.ReadAllText(path))?["avatar"]?.ToString();
        var png=root+"/SPT_Data/images/trader/avatar/"+Path.GetFileNameWithoutExtension(avatar)+".png";
        if(File.Exists(png))portraits[Path.GetFileName(dir)]="data:image/png;base64,"+Convert.ToBase64String(File.ReadAllBytes(png));
    }
    portraits["unknown"]="data:image/png;base64,"+Convert.ToBase64String(File.ReadAllBytes("client/unknown-icon.png"));
    var shell=File.ReadAllText("client/index.html").Replace("/*STYLE*/",File.ReadAllText("client/style.css")).Replace("/*DATA*/",output)
        .Replace("/*PORTRAITS*/",JsonSerializer.Serialize(portraits));
    var shared=File.ReadAllText("client/modes.js").Split("function snapshot()")[0];
    var liveScript=File.ReadAllText("client/live.js")+"\nif(window.efirDisplay){\nconst balance="+
        File.ReadAllText("config/progression.json")+";\n"+shared+File.ReadAllText("client/live-modes.js")+"\n}";
    string Render(string template)=>template.Replace("/*SCRIPT*/",liveScript).Replace("Offline demo · Progress lasts until reload","EFIR · SPT").Replace("Reset demo","Back to Tasks")
        .Replace("</body>",File.ReadAllText("client/terminal.html")+"</body>");
    File.WriteAllText("out/Live.html",Render(shell));
    foreach(var dir in Directory.GetDirectories(root+"/SPT_Data/database/traders")){
        var path=Path.Combine(dir,"base.json");
        if(!File.Exists(path))continue;
        var avatar=JsonNode.Parse(File.ReadAllText(path))?["avatar"]?.ToString();
        if(portraits.ContainsKey(Path.GetFileName(dir))) portraits[Path.GetFileName(dir)]="data:image/png;base64,@@img"+Path.GetFileNameWithoutExtension(avatar)+"@@";
    }
    var compact=File.ReadAllText("client/index.html").Replace("/*STYLE*/",File.ReadAllText("client/style.css")).Replace("/*DATA*/",local.Pack(output)).Replace("/*PORTRAITS*/",JsonSerializer.Serialize(portraits));
    File.WriteAllText("out/Compact.html",Render(compact));
    var demo="const balance="+File.ReadAllText("config/progression.json")+";\nconst plans="+
        File.ReadAllText("out/targets.json")+";\n"+File.ReadAllText("client/modes.js")+"\n"+File.ReadAllText("client/radio.js");
    var html=shell.Replace("/*SCRIPT*/",demo)
        .Replace("</body>",File.ReadAllText("client/terminal.html")+"</body>");
    File.WriteAllText("out/Efir.html", html);
    var test = File.ReadAllText("tests/radio.test.js");
    File.WriteAllText("out/test.html",html.Replace("<script>const cards=", "<script>window.testSlot=crypto.randomUUID();const cards=")
        .Replace("</body>","<script>"+test+"</script></body>"));
    Console.WriteLine("OK  out/Efir.html");
}

public class TestLog : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method,object?[]? args)
    {
        if(method?.Name=="Error")throw new Exception(args?[0]?.ToString(),args?[1] as Exception);
        Console.WriteLine(args?[0]);
        return null;
    }
}
