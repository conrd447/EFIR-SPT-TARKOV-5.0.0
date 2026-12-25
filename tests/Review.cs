using Efir;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Catalog
{
    // Review data flows only to the standalone report. Never feed these numbers into the game.
    static void Review(JsonObject data,JsonNode en,JsonNode prices,Func<JsonNode,string[]> places,
        HashSet<string> story,HashSet<string> excluded,HashSet<string> shown,TargetPlan[] previous,
        List<TargetPlan> plans,Dictionary<string,Individual> approvals)
    {
        const string installed="../SPT_Runtime/user/mods/Efir/";
        if(!File.Exists(installed+"campaign.json")||!File.Exists(installed+"campaign.expansion.json"))return;
        var expansion=Expansion.Read(installed+"campaign.expansion.json");
        var current=Campaign.Read(installed+"campaign.json").Changes.Concat(expansion.Counts).ToDictionary(x=>(x.Quest,x.Condition));
        var review=JsonNode.Parse(File.ReadAllText("tests/review.json"))!.AsObject();
        var rows=new List<JsonObject>();
        var all=data.Select(p=>p.Value!).ToArray();
        string Name(string id)=>T(data[id]?["localization"]?["en"]?[id+" name"]) is {Length:>0} name?name:id;
        string Ref(string id)=>Name(id)==id?id:Name(id)+" ("+id+")";
        var fails=all.SelectMany(q=>Goals(q,"Fail").Select(g=>(target:T(g["target"]),source:Key(q)))).ToLookup(x=>x.target,x=>x.source);
        foreach(var q in all)
        {
            string id=Key(q);
            if(Yes(q["isStoryQuest"])||story.Contains(id))continue;
            var loc=q["localization"]?["en"];
            string title=Name(id);
            var trader=T(en[T(q["traderId"])+" Nickname"]);
            if(T(q["traderId"])=="67f7af56c117b6140af2a607")trader="Player (служебные)";
            var maps=places(q);
            var draft=review[id];
            if(draft!=null&&T(draft["name"])!=title)throw new InvalidDataException("Stale review "+id);
            string Rule(JsonNode g){
                string target=T(g["target"]),kind=T(g["conditionType"]);
                if(kind=="Quest")target=Ref(target);
                if(kind=="TraderLoyalty")target=T(en[target+" Nickname"]);
                return string.Join(" ",new[]{kind,target,T(g["compareMethod"]),T(g["value"]),T(g["status"])}.Where(s=>s!=""));
            }
            var start=Goals(q,"AvailableForStart").Select(Rule).ToList();
            var opening=expansion.Openings.FirstOrDefault(o=>o.Quest==id);
            if(opening!=null)start.Add("ЭФИР · "+(opening.After==null?"ранний доступ":"после "+Ref(opening.After)));
            if(Efir.Client.LiveState.InitialOffer(id))start.Add("ЭФИР · стартовое предложение");
            var risk=Goals(q,"Fail").Select(Rule).Concat(fails[id].Select(x=>"Влияет на провал "+Ref(x))).ToList();
            if(excluded.Contains(id))risk.Add("Особые правила доступа SPT");
            if(Yes(q["instantComplete"]))risk.Add("Автозавершение");
            var goals=new JsonArray();
            var notes=new List<string>();
            var types=new HashSet<string>();
            foreach(var g in Goals(q))
            {
                string key=T(g["id"]),kind=T(g["conditionType"]),text=T(loc?[key]);
                types.Add(kind);
                var children=Items(g["counter"]?["conditions"]);
                foreach(var child in children)types.Add(T(child["conditionType"]));
                if(Yes(g["oneSessionOnly"])||text.Contains("one raid",StringComparison.OrdinalIgnoreCase))types.Add("Raid");
                string original=T(g["value"]) is {Length:>0} val?val:"—";
                var old=previous.SingleOrDefault(p=>p.Quest==id&&p.Condition==key);
                var now=plans.SingleOrDefault(p=>p.Quest==id&&p.Condition==key);
                var suggestion=draft?["goals"]?[key];
                var approved=approvals.GetValueOrDefault(id)?.Objectives.ContainsKey(key)==true;
                string st=approved?now!.Values[1].ToString():suggestion?[0]?.ToString()??original;
                var fixedSpeed=approvals.GetValueOrDefault(id)?.Objectives.GetValueOrDefault(key)?.Speedrun;
                string sp=now?.Pool!=null?"3 всего":fixedSpeed?.ToString()??suggestion?[1]?.ToString()??original;
                string live=current.TryGetValue((id,key),out var change)?change.To.ToString():original;
                var targets=(g["target"] as JsonArray)?.Select(x=>T(x)).ToArray()??[];
                var names=targets.Select(x=>T(en[x+" ShortName"]) is {Length:>0} n?n:x).ToArray();
                var details=kind is "HandoverItem" or "FindItem" ?string.Join(", ",names):"";
                if(targets.Any(t=>decimal.TryParse(T(prices[t]),out var v)&&v>=100000))types.Add("Valuable");
                if(suggestion!=null&&(int.Parse(st)>int.Parse(original)||now?.Pool==null&&int.Parse(sp)>int.Parse(original)))
                    throw new InvalidDataException("Increase "+key);
                goals.Add(new JsonObject{["id"]=key,["kind"]=kind,["text"]=text==""?Rule(g):text,["items"]=details,
                    ["original"]=original,["live"]=live,["before"]=old==null?original:old.Values[1]+" / "+old.Values[2],
                    ["story"]=st,["speed"]=sp,["approved"]=approved,["speedApproved"]=fixedSpeed!=null||now?.Pool!=null,["pool"]=now?.Pool,
                    ["actual"]=now==null?original:now.Values[1]+" / "+(now.Pool==null?now.Values[2].ToString():"3 всего"),
                    ["source"]=g.DeepClone()});
            }
            if(draft!=null)notes.Add(T(draft["reason"]));
            else if(!shown.Contains(id))notes.Add("Служебная или скрытая запись. Не открывать и не менять без проверки сценария.");
            else if(types.Contains("WeaponAssembly"))notes.Add("Сохранить параметры сборки. Количество деталей и характеристики определяют правильность оружия.");
            else if(title.Contains("Gunsmith"))notes.Add("Требуется конкретная сборка. Сокращение параметров изменит проверяемую конфигурацию.");
            else if(types.Contains("Kills"))notes.Add("Сохранить состав целей и ограничения встречи. Проверить условия провала перед сокращением серии.");
            else if(types.Contains("ArenaGameMode"))notes.Add("Результат матча Arena нельзя заменить прогрессом в обычных рейдах.");
            else if(types.Contains("VisitPlace"))notes.Add("Сохранить точки маршрута ("+Goals(q).Count(g=>Items(g["counter"]?["conditions"]).Any(c=>T(c["conditionType"])=="VisitPlace"))+" целей посещения). Повтор одного места не заменяет разведку другого.");
            else if(types.Contains("ExitName"))notes.Add("Проверяется конкретный выход. Сохранить привязку к маршруту эвакуации.");
            else if(types.Contains("HealthEffect"))notes.Add("Сохранить проверку состояния персонажа и её длительность.");
            else if(types.Contains("ExitStatus"))notes.Add("Сохранить требуемый статус эвакуации и место выхода.");
            else if(types.Overlaps(["LeaveItemAtLocation","PlaceBeacon","VisitPlace","Explore","Quest","FindQuestItem","HandoverQuestItem"]))
                notes.Add("Сохранить все этапы и места взаимодействия. Пропуск этапа нарушит маршрут.");
            else if(types.Overlaps(["Skill","Level","TraderLoyalty","TraderStanding"]))notes.Add("Порог развития персонажа или доступа к торговцу. Не переводить в количество повторений.");
            else if(types.Overlaps(["FindItem","HandoverItem"]))notes.Add("Сохранить набор и условия передачи. Не менять единичные предметы, плату и связанные этапы поиска.");
            else notes.Add("Оставить исходные условия. Для этой цели не подтверждена безопасная замена повторений.");
            if(types.Contains("Valuable"))notes.Add("Есть дорогие предметы. Цена не доказывает редкость.");
            if(types.Contains("Raid"))notes.Add("Есть проверка за один рейд.");
            if(maps.Length>1)notes.Add("Карт в описании: "+maps.Length+". Альтернативы не суммировать.");
            if(risk.Count>0)notes.Add("Учитывать особые условия и связи ниже.");
            if(id=="63a9b36cc31b00242d28a99f")notes.Add("Original и Story требуют минимум шесть посещений разных карт. В Speedrun возможно за один рейд.");
            if(id=="5b47891f86f7744d1b23c571")notes.Add("Original — 12 предметов. Story и Speedrun — по одному каждого вида, всего 6.");
            if(id=="63a9b36cc31b00242d28a99f")notes.Add("Суммарно 60 → 6 → 3. Завод только днём.");
            else if(approvals.ContainsKey(id)){
                var hand=goals.Where(g=>T(g!["kind"])=="HandoverItem").ToList();
                var speedNote=hand.All(g=>Yes(g!["speedApproved"]))
                    ? $"Speedrun {hand.Sum(g=>Number(g!["speed"]))}. Для поиска и передачи сохранено Found in Raid."
                    : "Speedrun вынесен на согласование.";
                notes.Add($"Передача предметов: SPT {hand.Sum(g=>Number(g!["original"]))}, установлено {hand.Sum(g=>Number(g!["live"]))}, Story {hand.Sum(g=>Number(g!["story"]))}. "+speedNote);
            }
            var row=new JsonObject{
                ["id"]=id,["title"]=title,["trader"]=trader.Length==0?T(q["traderId"]):trader,
                ["maps"]=JsonSerializer.SerializeToNode(maps.Length==0?new[]{"Без явной привязки"}:maps),
                ["status"]=approvals.ContainsKey(id)?"Есть правки":!shown.Contains(id)?"Вне каталога":draft!=null?"Предложение":"Сохранить",
                ["notes"]=string.Join(" ",notes),["start"]=JsonSerializer.SerializeToNode(start),["risk"]=JsonSerializer.SerializeToNode(risk),
                ["goals"]=goals,["dependencies"]=q["conditions"]?["AvailableForStart"]?.DeepClone(),
                ["fail"]=q["conditions"]?["Fail"]?.DeepClone(),["brief"]=T(loc?[id+" description"])};
            rows.Add(row);
        }
        var sorted=rows.OrderBy(r=>T(r["trader"])).ThenBy(r=>T(r["title"])).ToArray();
        if(review.Any(p=>!rows.Any(r=>T(r["id"])==p.Key)))throw new InvalidDataException("Orphan review");
        var json=JsonSerializer.Serialize(sorted);
        File.WriteAllText("out/Balance.json",json);
        File.WriteAllText("out/Balance.html",File.ReadAllText("tests/review.html").Replace("/*ROWS*/",json));
        Console.WriteLine($"REVIEW {rows.Count} records, {rows.Sum(r=>r["goals"]!.AsArray().Count)} conditions, {rows.Count(r=>!shown.Contains(T(r["id"])))} outside catalog");
    }
}
