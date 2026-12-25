namespace Efir;

// Additional per-profile constraints. The caller must first consult native SPT rules.
// A rule may narrow availability, never force a quest or boss into the raid.
public record ProgressRule(string Kind, string Target, string Map, string[] Completed);

public static class Progression
{
    public static bool Allows(this Campaign campaign, bool nativeAllowed, string kind,
        string target, string map, IReadOnlySet<string> completed)
    {
        if (!nativeAllowed || kind is not ("quest" or "boss")) return false;
        foreach (var rule in campaign.Rules)
        {
            if (rule.Kind != kind || rule.Target != target || rule.Map != map) continue;
            if (rule.Completed.Length == 0 || !rule.Completed.All(completed.Contains)) return false;
        }
        return true;
    }
}
