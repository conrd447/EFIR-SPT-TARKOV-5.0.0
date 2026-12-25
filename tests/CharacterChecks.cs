using System.Text.Json;
using System.Text.Json.Nodes;
using Efir;

static class CharacterChecks
{
    public static void Run(string root)
    {
        var plans=JsonSerializer.Deserialize<TargetPlan[]>(File.ReadAllText("out/targets.json"),JsonSerializerOptions.Web)!;
        var templates=JsonNode.Parse(File.ReadAllText(root+"/SPT_Data/database/templates/quests.json"))!.AsObject();
        var source=Directory.GetFiles(root+"/user/profiles","*.json").Single();
        var bytes=File.ReadAllBytes(source);
        var original=JsonNode.Parse(bytes)!;
        var quests=original["characters"]!["pmc"]!["Quests"]!.AsArray();
        void Check(bool ok,string msg){if(!ok)throw new InvalidDataException(msg);Console.WriteLine("PASS "+msg);}
        Check(CharacterModes.Selected(original)==null,"existing character needs choice");
        // Only export known demo objective IDs, never the profile, character ID or inventory.
        var pmc=original["characters"]!["pmc"]!;
        var demo=JsonNode.Parse(File.ReadAllText("out/Radio.json"))!.AsArray();
        var seed=new JsonObject();
        foreach(var c in demo.OfType<JsonNode>())
        {
            string id=c["id"]!.ToString();
            var q=quests.FirstOrDefault(q=>q!["qid"]!.ToString()==id);
            if(q==null)continue;
            var counts=new JsonObject();
            var completed=new JsonArray();
            foreach(var goal in c["goals"]!.AsArray().OfType<JsonNode>())
            {
                var key=goal["id"]!.ToString();
                if(q["completedConditions"]!.AsArray().Any(k=>k!.ToString()==key))completed.Add(key);
                var counter=pmc["TaskConditionCounters"]?[key];
                if(counter?["sourceId"]?.ToString()==id)counts[key]=counter["value"]!.GetValue<int>();
            }
            seed[id]=new JsonObject{["status"]=q["status"]!.GetValue<int>(),["completed"]=completed,["counts"]=counts};
        }
        var snapshot=JsonSerializer.Serialize(new{slot=Guid.NewGuid(),quests=seed});
        var html=File.ReadAllText("out/Efir.html").Replace("<script>const cards=","<script>window.efirSnapshot="+snapshot+";const cards=");
        File.WriteAllText("out/Existing.html",html);
        File.WriteAllText("out/terminal-test.html",html
            .Replace("window.efirSnapshot=","window.testSlot=crypto.randomUUID();window.efirSnapshot=")
            .Replace("</body>","<script>"+File.ReadAllText("tests/terminal.test.js")+"</script></body>"));
        File.WriteAllText("out/existing-test.html",html.Replace("</body>","<script>"+File.ReadAllText("tests/existing.test.js")+"</script></body>"));
        var fresh=JsonNode.Parse("""{"characters":{"pmc":{"_id":"0123456789abcdef01234567","Quests":[]}}}""")!;
        Check(CharacterModes.Selected(fresh)==null&&CharacterModes.Selected(CharacterModes.Change(fresh,QuestMode.Story,false,()=>{}))==QuestMode.Story,"new character");
        try{CharacterModes.Change(original,QuestMode.Story,true,()=>{});throw new Exception("Raid accepted");}
        catch(InvalidOperationException){Check(true,"in-raid switch blocked");}
        try{CharacterModes.Change(original,QuestMode.Story,false,()=>throw new IOException());throw new Exception("Missing backup");}
        catch(IOException){Check(CharacterModes.Selected(original)==null,"failed backup blocks change");}
        var temp=Directory.CreateTempSubdirectory("Efir-mode-");
        try
        {
            var file=Path.Combine(temp.FullName,"copy.json");
            File.WriteAllBytes(file,bytes);
            int i=0;
            foreach(var mode in new[]{QuestMode.Original,QuestMode.Story,QuestMode.Speedrun,QuestMode.Original,
                QuestMode.Speedrun,QuestMode.Story,QuestMode.Original})
            {
                var before=File.ReadAllBytes(file);
                var folder=new DirectoryInfo(Path.Combine(temp.FullName,(++i).ToString()));
                var next=CharacterModes.Prepare(before,mode,false,folder);
                var backup=folder.GetFiles("*.bak").Single().FullName;
                File.WriteAllText(file+".new",next.ToJsonString());
                File.Move(file+".new",file,true);
                var saved=JsonNode.Parse(File.ReadAllBytes(file))!;
                var views=CharacterModes.Active(saved,plans).ToArray();
                var projected=CharacterModes.Project(templates,saved,plans);
                bool matches=views.All(v=>projected[v.Quest]!["conditions"]!["AvailableForFinish"]!.AsArray()
                    .Single(g=>g!["id"]!.ToString()==v.Condition)!["value"]!.GetValue<int>()==v.Target);
                Check(matches&&views.Length>0&&CharacterModes.Selected(saved)==mode&&before.SequenceEqual(File.ReadAllBytes(backup)),
                    $"{mode} backup, reload, {views.Length} active targets");
                saved["spt"]!.AsObject().Remove(CharacterModes.Key);
                Check(JsonNode.DeepEquals(original,saved),"all original fields preserved");
            }
            Check(bytes.SequenceEqual(File.ReadAllBytes(source)),"source unchanged, "+quests.Count+" quest records");
        }
        finally{temp.Delete(true);}
    }
}
