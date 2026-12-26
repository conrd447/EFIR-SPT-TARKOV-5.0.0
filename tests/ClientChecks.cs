using Efir.Client;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

internal static class ClientChecks
{
    internal static void Run()
    {
        static void Check(bool ok,string name)
        {
            if(!ok)throw new InvalidDataException(name);
            Console.WriteLine("PASS  client "+name);
        }
        // Read metadata without loading any Unity or game assemblies in the test host.
        const string output="plugin/bin/Release/net10.0";
        using var file=File.OpenRead(output+"/Efir.Client.dll");
        using var pe=new PEReader(file);
        var md=pe.GetMetadataReader();
        var refs=md.AssemblyReferences.Select(r=>md.GetString(md.GetAssemblyReference(r).Name)).ToHashSet();
        Check(new[]{"BepInEx.Unity.IL2CPP","BepInEx.Core","UnityEngine.UI","Il2CppInterop.Runtime","Assembly-CSharp"}.All(refs.Contains),"native API references");
        Check(!refs.Any(n=>n.StartsWith("SPTarkov") || n=="Efir" || n.StartsWith("Microsoft.AspNetCore")),"no server references");
        Check(Directory.GetFiles(output,"*.dll").Length==1,"no bundled third-party DLLs");
        var types=md.TypeDefinitions.Select(t=>md.GetTypeDefinition(t)).ToArray();
        var methods=md.MemberReferences.Select(h=>md.GetString(md.GetMemberReference(h).Name)).ToHashSet();
        Check(methods.Contains("AcceptQuest")&&methods.Contains("TryRunNetworkTransaction")&&methods.Contains("TryFinishQuestAsync"),"quest transactions");
        Check(!RadioModel.Confirmed(1,2,false)&&!RadioModel.Confirmed(1,1,true)&&RadioModel.Confirmed(1,2,true)
            && !RadioModel.Confirmed(3,3,true)&&RadioModel.Confirmed(3,4,true),"require transaction result and matching status");
        var external=md.TypeReferences.Select(t=>md.GetString(md.GetTypeReference(t).Name)).ToHashSet();
        Check(external.Contains("TasksScreen") && types.Any(t=>md.GetString(t.Name)=="TasksListener")
            && !external.Any(name=>name.Contains("Hideout") || name=="KeyCode"),"Tasks screen only");
        Check(md.GetAssemblyDefinition().Version==new Version(1,0,2,0),"client version");
        Check(external.Contains("CommonUI") && methods.Contains("get_InventoryScreen") &&
            methods.Contains("get__tasksScreen"),"use EFT inventory UI references");
        ListenerChecks.Run(Check);
        var plugin=types.Single(t=>md.GetString(t.Name)=="Plugin");
        Check(md.GetString(md.GetTypeReference((TypeReferenceHandle)plugin.BaseType).Name)=="BasePlugin" &&
            plugin.GetCustomAttributes().Any(h=>{
                var ctor=md.GetCustomAttribute(h).Constructor;
                if(ctor.Kind!=HandleKind.MemberReference)return false;
                var blob=md.GetBlobReader(md.GetCustomAttribute(h).Value);
                if(blob.ReadUInt16()!=1 || blob.ReadSerializedString()!="com.konjak.efir" || blob.ReadSerializedString()!="EFIR" || blob.ReadSerializedString()!="1.0.2")return false;
                var parent=md.GetMemberReference((MemberReferenceHandle)ctor).Parent;
                return parent.Kind==HandleKind.TypeReference &&
                    md.GetString(md.GetTypeReference((TypeReferenceHandle)parent).Name)=="BepInPlugin";
            }),"BepInEx entry point");
        var resource=md.ManifestResources.Select(h=>md.GetManifestResource(h))
            .Single(r=>md.GetString(r.Name)=="Efir.Radio.json");
        var directory=pe.PEHeaders.CorHeader!.ResourcesDirectory;
        var reader=pe.GetSectionData(directory.RelativeVirtualAddress+(int)resource.Offset).GetReader();
        var raw=reader.ReadBytes(reader.ReadInt32());
        var local=new LocalResources("../SPT_Runtime/SPT_Data");
        local.Load();
        raw=System.Text.Encoding.UTF8.GetBytes(local.Expand(System.Text.Encoding.UTF8.GetString(raw)));
        Check(raw.SequenceEqual(File.ReadAllBytes("out/Catalog.json")),"catalog matches current build");
        using var stream=new MemoryStream(raw);
        var catalog=RadioModel.Read(stream);
        var cards=catalog.Where(c=>!c.NativeOnly).ToArray();
        var water=catalog.Single(c=>c.Title=="Operation Aquarius");
        var plans=catalog.Single(c=>c.Title=="Supply Plans");
        var cans=catalog.Single(c=>c.Title=="Shooting Cans");
        var supply=new Dictionary<string,State>{
            [cards[0].Id]=new(4,new()),[water.Id]=new(2,new()),[plans.Id]=new(1,new()),
            [cans.Id]=new(1,new()),[cards[7].Id]=new(2,new())};
        var live=RadioModel.Journal(catalog,supply,[water.Trader]);
        Check(live.Single(e=>e.Card==water) is {Sender:"Therapist",NativeStatus:2} &&
            live.Single(e=>e.Card==plans) is {Sender:"Therapist",NativeStatus:1},"Therapist active and available tasks");
        Check(live.Length==5 && live.Any(e=>e.Card==cans && e.Sender==RadioModel.Unknown),"no phantom offers or locked trader name");
        Check(LiveState.Parse("accept:"+plans.Id,live).Length==1 &&
            LiveState.Parse("accept:"+plans.Id+","+cans.Id,live).Length==0,"individual branch only");
        Check(RadioModel.Filter(live,0,3,"Customs").Any(e=>e.Card==water) &&
            RadioModel.Filter(live,0,3,"Woods").Any(e=>e.Card==plans),"native trader cards even outside the current route");
        var every=catalog.Where(c=>!c.Story).ToDictionary(c=>c.Id,c=>new State(1,new()));
        var all=RadioModel.Journal(catalog,every,[]);
        Check(all.Length==every.Count && all.Select(e=>e.Card.Trader).Distinct().Count()>=9,"all static trader tasks represented");
        var hidden=RadioModel.Journal(catalog,new Dictionary<string,State>{{water.Id,new(2,new())}},[water.Trader]).Single();
        Check(hidden.Sender==RadioModel.Unknown && hidden.Card.Rewards.All(r=>!r.Contains("Therapist")) &&
            !LiveState.Serialize([hidden],true,false,"").Contains(water.Trader),"until Tour introduction, suppress portrait, standing and name");
        var disclosures=new List<string>{"Quest ID\tIssuer\tTitle\tField\tOriginal English string"};
        foreach(var card in catalog.Where(c=>!string.IsNullOrWhiteSpace(c.TraderName))){
            var fields=card.Goals.Select(g=>(g.Id,g.Text)).Append(("title",card.Title)).Append(("brief",card.Brief));
            foreach(var (field,value) in fields)
                if(System.Text.RegularExpressions.Regex.IsMatch(value,@"\b"+System.Text.RegularExpressions.Regex.Escape(card.TraderName!)+@"\b",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    disclosures.Add(string.Join("\t",card.Id,card.TraderName,card.Title,field,value.ReplaceLineEndings(" ").Replace('\t',' ')));
        }
        File.WriteAllLines("out/Contact-disclosures.tsv",disclosures);
        var many=all.Where(e=>!e.Card.SingleOnly).Take(45).ToArray();
        Check(LiveState.Parse("accept:"+string.Join(",",many.Select(e=>e.Card.Id)),all).Length==45,"large batch");
        Check(RadioModel.Journal(catalog,new Dictionary<string,State>(),[]).Length==0,"no offers without journal");
        Check(LiveState.Parse("bulk:"+plans.Id,live).Length==0&&LiveState.Parse("bulk:"+cans.Id,live).Length==1,"bulk button with one offer still respects conflicts");
        var operation=new AcceptanceBatch(many.Select(e=>e.Card.Id));
        Check(operation.Suppress(many[0].Card.Id,2)&&!operation.Suppress(many[0].Card.Id,3)&&!operation.Suppress("other",2),"limit suppression to starting batch IDs");
        operation.Record("other",true);
        operation.Record(many[0].Card.Id,true);
        operation.Record(many[0].Card.Id,true);
        operation.Record(many[1].Card.Id,false);
        Check(operation.Accepted==1&&operation.Summary=="Accepted 1 of 45 tasks","no duplicate or unconfirmed credit");
        Check(RadioSettings.Reduce(60,80)==48&&RadioSettings.Reduce(40,70)==28&&RadioSettings.Reduce(-50,70)==-35,"relative strengths and mute retention");
        var tmpDir=Directory.CreateTempSubdirectory("efir-preferences-");
        try{
            var oldPath=Path.Combine(tmpDir.FullName,"Efir-display.txt");
            var newPath=Path.Combine(tmpDir.FullName,"Efir-display-v2.txt");
            File.WriteAllText(oldPath,"-60");
            Check(RadioSettings.Read(newPath,60,80)==-48,"off state and previous intensity");
            File.WriteAllText(newPath,"64");
            Check(RadioSettings.Read(newPath,60,80)==64,"do not reduce saved preference twice");
        }finally{tmpDir.Delete(true);}
        var sampleExtra=LiveState.Serialize(live,true,false,"Journal connected");
        var page=md.ManifestResources.Select(h=>md.GetManifestResource(h))
            .Single(r=>md.GetString(r.Name)=="Efir.Live.html");
        var htmlReader=pe.GetSectionData(directory.RelativeVirtualAddress+(int)page.Offset).GetReader();
        var html=System.Text.Encoding.UTF8.GetString(htmlReader.ReadBytes(htmlReader.ReadInt32()));
        Check(html.Contains("@@img") && html.Contains("@@q"),"local assets");
        html=local.Expand(html);
        Check(html==File.ReadAllText("out/Live.html") && refs.Contains("Vuplex.WebView"),"embedded live web view");
        Check(html.Contains(File.ReadAllText("client/style.css")) && !html.Contains("Preview all tasks"),"browser theme without demo controls");
        var previewRows=catalog.Select(c=>new Entry(c,"Catalog",c.TraderName is {Length:>0}?c.TraderName:"Story",
            c.Places,[],false,null,new(),false)).ToArray();
        var preview=LiveState.InitialPage(html.Replace("<script>const cards=", "<script>window.efirPreview=true;const cards="),
            LiveState.Serialize(previewRows,false,false,"Offline catalog · All templates · No profile connected"));
        File.WriteAllText("out/Catalog.html",preview.Replace("Back to Tasks","Reset filters"));
        var ragman=catalog.Where(c=>c.TraderName=="Ragman"&&!c.Story).Take(14).Append(catalog.Single(c=>c.Title=="Dressed to Kill")).Distinct().ToList();
        var viewStates=ragman.ToDictionary(c=>c.Id,c=>new State(2,new()));
        viewStates[cards[0].Id]=new(4,new());
        viewStates[cans.Id]=new(2,new());
        var restore=LiveState.Serialize(RadioModel.Journal(catalog,viewStates,[]),true,false,"UI test");
        var harness=html.Replace("<script>const cards=","<script>"+File.ReadAllText("tests/restore-bridge.js")+"\nconst cards=");
        File.WriteAllText("out/restore-bridge.html",LiveState.InitialPage(harness,restore));
        Check(!methods.Contains("GetAudioClip")&&html.Contains("DOMContentLoaded")&&!html.Contains("efirPainted"),"DOM-ready bridge and no stripped Unity audio calls");
        Check(html.Contains("Back to Tasks") && !methods.Contains("ShowTab"),"close returns to current Tasks page");
        var captured=LiveState.InitialPage(html,sampleExtra);
        var game=captured.Replace("<script>const cards=", "<script>window.efirDisplay={volume:28,strength:48,enabled:true};const cards=");
        File.WriteAllText("out/in-game-test.html",game.Replace("</body>","<script>"+File.ReadAllText("tests/in-game.test.js")+"</script></body>"));
        File.WriteAllText("out/therapist-test.html",captured.Replace("</body>","<script>"+
            File.ReadAllText("tests/therapist.test.js")+"</script></body>"));
        Check(cards.Length==8,"eight contracts");
        var states=new Dictionary<string,State>();
        var intro=cards.Single(c=>c.Story && c.After.Length==0);
        var follow=cards.Single(c=>c.Id==Efir.Interchange.Id);
        var rows=RadioModel.Project(cards,states);
        Check(rows.Length==7 && rows.All(e=>e.Status=="Not offered"),"no invented progress");
        Check(rows.SelectMany(e=>e.Places).All(m=>m=="Ground Zero"),"initial location");
        Check(RadioModel.Filter(rows,1,0,"").Single().Card==intro && RadioModel.Filter(rows,2,0,"").Length==6,"type filters");
        Check(RadioModel.Filter(rows,0,1,"").Length==1 && RadioModel.Filter(rows,0,2,"").Length==0,"map categories");
        states[follow.Id]=new(4,new());
        rows=RadioModel.Project(cards,states);
        Check(rows.All(e=>e.Card.Id!=follow.Id && !e.Places.Contains("Customs")),"ignore out-of-order progress");
        states[intro.Id]=new(3,new());
        states[follow.Id]=new(1,new());
        Check(!RadioModel.Project(cards,states).Any(e=>e.Card==follow),"ready is not success");
        states[intro.Id]=new(4,new());
        rows=RadioModel.Project(cards,states);
        Check(RadioModel.Filter(rows,3,0,"").Single().Card==intro,"archive");
        var next=rows.Single(e=>e.Card==follow);
        Check(next.Status=="Available" && next.Sender=="Ragman" && next.Goals.Length==1,"Interchange contact and first dialogue");
        Check(RadioModel.Filter(rows,0,3,"Interchange").Length==2,"Interchange filter");
        states[follow.Id]=new(2,new(){[follow.Goals[0].Id]=new(true)});
        Check(RadioModel.Project(cards,states).Single(e=>e.Card==follow).Goals.Length==2,"objective visibility");
        var side=cards.First(c=>!c.Story);
        Check(RadioModel.CanAct(side,1,1)&&RadioModel.CanAct(side,3,3),"native offer and hand-in");
        Check(!RadioModel.CanAct(intro,1,1)&&!RadioModel.CanAct(follow,3,3),"no manual story actions");
        Check(!RadioModel.CanAct(side,1,3)&&!RadioModel.CanAct(side,null,null)&&!RadioModel.CanAct(side,2,2),"block stale or unavailable actions");
        var multi=cards.Single(c=>c.Places.Length>1);
        states[multi.Id]=new(2,new(){[multi.Goals.Single().Id]=new(false,1,5)});
        var partial=RadioModel.Project(cards,states).Single(e=>e.Card==multi);
        var snapshot=LiveState.Serialize([partial],true,false,"");
        Check(snapshot.Contains("\"percent\":20") && snapshot.Contains("\"canGive\":false"),"partial progress and no handover by default");
        Check(RadioModel.Project(cards,states).Single(e=>e.Card==multi).Goals.Single().EndsWith("1/5"),"native threshold overrides demo");
        states[follow.Id]=new(4,new());
        rows=RadioModel.Project(cards.Reverse().ToArray(),states);
        Check(rows.Any(e=>e.Places.Contains("Customs")) && rows.All(e=>!e.Places.Contains("Woods")),"independent catalog order");
        var offers=cards.Where(c=>LiveState.InitialOffer(c.Id)).ToArray();
        var current=offers.ToDictionary(c=>c.Id,c=>new State(1,new()));
        current[intro.Id]=new State(2,new());
        rows=RadioModel.Project(cards,current);
        var both="accept:"+string.Join(",",offers.Select(c=>c.Id));
        Check(LiveState.Parse(both,rows).Length==2,"accept two radio offers");
        Check(LiveState.Parse("accept:"+intro.Id,rows).Length==0 && LiveState.Parse("finish:"+offers[0].Id,rows).Length==0,"reject wrong action or story");
        Check(LiveState.Parse(both+","+offers[0].Id,rows).Length==0 && LiveState.Parse("accept:unknown",rows).Length==0,"reject duplicate or unknown");
        var liveTest=File.ReadAllText("tests/live.test.js") .Replace("/*EXTRA*/",sampleExtra).Replace("/*SAMPLE*/",LiveState.Serialize(rows,true,false,"Journal connected"));
        var initial=LiveState.InitialPage(html,LiveState.Serialize(rows,true,false,"Journal connected"));
        Check(!initial.Contains("/*SAMPLE*/") && initial.Contains("<script>window.efirTick({"),"initial page contains profile state without polling");
        Check(LiveState.PollResult("EFIR:ready:END")=="ready" && LiveState.PollResult("\"EFIR:close:END\"")=="close" &&
            LiveState.PollResult("undefined")==null,"bridge framing");
        File.WriteAllText("out/live-test.html",initial.Replace("</body>","<script>"+liveTest+"</script></body>"));
        Check(RadioModel.Project(cards,new Dictionary<string,State>()).All(e=>!e.Archived),"profile isolation");
    }
}
