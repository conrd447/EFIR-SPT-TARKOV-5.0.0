using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace Efir;

public record GoalProgress(string Id, bool Completed, int? Count);
public record ContractProgress(string Id, QuestStatusEnum? Status, GoalProgress[] Goals);
public record RadioProgress(ContractProgress[] Contracts, string[] Locations, string[] Contacts)
{
    // Detached data for a future client adapter. No profile reference is cached.
    // Absence from Quests is not evidence that SPT allows a quest to start.
    internal static RadioProgress Capture(PmcData pmc, Campaign campaign,
        IReadOnlyDictionary<MongoId, Quest> templates)
    {
        var ids = campaign.Contracts.Select(c=>new MongoId(c.Id)).ToHashSet();
        var states = (pmc.Quests ?? []).Where(q=>ids.Contains(q.QId)).ToDictionary(q=>q.QId);
        var contacts = new HashSet<string>();
        var contracts = new List<ContractProgress>();
        foreach (var spec in campaign.Contracts)
        {
            var id = new MongoId(spec.Id);
            var quest = templates[id];
            states.TryGetValue(id, out var state);
            if (spec.Note != null && state?.Status == QuestStatusEnum.Success)
            {
                foreach (var reward in quest.Rewards?.GetValueOrDefault("Success") ?? [])
                {
                    if (reward.Type == RewardType.TraderUnlock && reward.Target is { } trader &&
                        pmc.TradersInfo?.GetValueOrDefault(new MongoId(trader)) is { Unlocked:true, Disabled:not true })
                        contacts.Add(trader);
                }
            }
            var goals = new List<GoalProgress>();
            foreach (var goal in quest.Conditions!.AvailableForFinish!)
            {
                var key = goal.Id.ToString();
                bool completed = state?.CompletedConditions?.Contains(key) == true;
                int? count = null;
                if (state != null && pmc.TaskConditionCounters is { } counters)
                {
                    var counterId = goal.Counter?.Id;
                    var keys = string.IsNullOrEmpty(counterId) ? new[]{goal.Id} :
                        new[]{new MongoId(counterId),goal.Id};
                    foreach (var lookup in keys)
                    {
                        if (counters.TryGetValue(lookup,out var entry) &&
                            (entry.SourceId is null || entry.SourceId.Value.Equals(id)) &&
                            entry.Value is >= 0)
                        {
                            count=entry.Value;
                            break;
                        }
                    }
                }
                goals.Add(new(key,completed,count));
            }
            contracts.Add(new(spec.Id,state?.Status,goals.ToArray()));
        }
        // Keep native location tokens unchanged. An unlocked map alone does not grant a quest.
        return new(contracts.ToArray(),pmc.UnlockedLocations?.Distinct().ToArray() ?? [],contacts.ToArray());
    }
}

