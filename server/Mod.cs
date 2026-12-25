using SPTarkov.Server.Core.Models.Spt.Config;
using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace Efir;

public class Metadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.konjak.efir";
    public string Name { get; init; } = "Efir";
    public string Author { get; init; } = "Efir project";
    public List<string>? Contributors { get; init; } = [];
    public SemanticVersioning.Version Version { get; init; } = new("1.0.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("5.0.0");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; } = [];
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; } = [];
    public string? Url { get; init; } = "";
    public string License { get; init; } = "All rights reserved";
}

public record Contract(string Id,string Icon,string? Brief,string? Note,string? NoteFrom=null);
public record Change(string Quest,string Condition,string Kind,int From,int To);
public record Campaign(Dictionary<string,string> Maps,string Chapter,Contract[] Contracts,Change[] Changes,ProgressRule[] Rules)
{
    public static Campaign Read(string path) =>
        JsonSerializer.Deserialize<Campaign>(File.ReadAllText(path), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException("Empty campaign");

    public int Apply(IReadOnlyDictionary<MongoId,Quest> quests)
    {
        var edits = new List<(QuestCondition target,int value)>();
        var seen = new HashSet<string>();
        foreach(var rule in Changes)
        {
            var contract = Contracts.Single(c => c.Id == rule.Quest);
            if(contract.Note != null || !seen.Add(rule.Condition) || rule.To < 1 || rule.To >= rule.From)
                throw new InvalidDataException($"Forbidden change: {rule.Condition}");
            var quest = quests[new MongoId(rule.Quest)];
            var target = quest.Conditions!.AvailableForFinish!.Single(c => c.Id.ToString() == rule.Condition);
            if(quest.Id.ToString() != rule.Quest || target.ConditionType != rule.Kind ||
               (target.Value != rule.From && target.Value != rule.To) ||
               !(rule.Kind == "CounterCreator" && target.Type == "Elimination" ||
                 rule.Kind == "HandoverItem" && target.OnlyFoundInRaid == true))
                throw new InvalidDataException($"Unexpected SPT condition: {rule.Condition}");
            if(target.Value != rule.To) edits.Add((target,rule.To));
        }
        foreach(var edit in edits) edit.target.Value = edit.value;
        return edits.Count;
    }
}

[Injectable(InjectionType.Singleton, OnLoadOrder.Preload + 1)]
public class RadioMod(TemplateTable tables, ISptLogger<RadioMod> logger, QuestConfig config) : IOnLoad
{
    private Campaign? loaded;

    public RadioProgress ReadProgress(SPTarkov.Server.Core.Models.Eft.Common.PmcData pmc) =>
        RadioProgress.Capture(pmc, loaded ?? throw new InvalidOperationException("Efir not loaded"), tables.Quests!);

    public Task OnLoadAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        loaded = null;
        try
        {
            var file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(RadioMod).Assembly.Location)!, "campaign.json");
            var campaign = Campaign.Read(file);
            var count = campaign.Apply(tables.Quests!);
            var released=0;
            foreach(var key in new[]{"5936d90786f7742b1420ba5b","657315df034d76585f032e01"})
            {
                var id=new MongoId(key);
                if(!campaign.Contracts.Any(c=>c.Id==key&&c.Note==null) ||
                   tables.Quests![id].Conditions!.AvailableForStart!.Count!=0 ||
                   !config.HiddenVariableGates!.TryGetValue(id,out var gate))continue;
                // Do not touch the trader, global flag, other quests or profile data.
                if(gate.Target?.ToString()=="691dd30b70f5b6b0de266a14" && gate.Value==1 &&
                   gate==new HiddenVariableGate{Target=gate.Target,Value=1})
                {
                    config.HiddenVariableGates.Remove(id);
                    released++;
                }
            }
            logger.Info($"Efir: {released} initial radio offers released");
            loaded = campaign;
            var extra=System.IO.Path.ChangeExtension(file,"expansion.json");
            if(File.Exists(extra))
            {
                var policy=Expansion.Read(extra);
                policy.Apply(tables.Quests!);
                logger.Info($"Efir: {policy.Openings.Length} early offers, {policy.Counts.Length} extra objective reductions");
            }
            logger.Info($"Efir: {count} objective counts changed in memory");
        }
        catch(Exception ex) { logger.Error("Efir: campaign validation failed", ex); }
        return Task.CompletedTask;
    }
}


