using System.Text.Json.Nodes;

namespace Efir;

// Translate the SPT helper quest into two mutually sufficient demo outcomes.
// Its "Fail" conditions deliberately satisfy the parent quest's status 5 gate.
internal static class Interchange
{
    internal const string Id = "6895bf0872e2151e9e0a59fa";

    static string Field(JsonNode node, string key) =>
        node[key]?.ToString() ?? throw new InvalidDataException("Missing " + key);

    static void Require(bool matches, string field)
    {
        if (!matches) throw new InvalidDataException("Unexpected Interchange " + field);
    }

    internal static object[] Goals(JsonNode data, string intro)
    {
        var quest = data[Id]!;
        var loc = quest["localization"]!["en"]!;
        var conditions = quest["conditions"]!["AvailableForFinish"]!.AsArray().OfType<JsonObject>().ToArray();
        var route = conditions.Single(c=>Field(c,"conditionType")=="Quest");
        var visits = conditions.Single(c=>Field(c,"parentId")==Field(route,"id"));
        var talk = conditions.Single(c=>Field(c,"conditionType")=="GlobalVariableValue" && Field(c,"compareMethod")==">=");
        var report = conditions.Single(c=>Field(c,"conditionType")=="GlobalVariableValue" && Field(c,"compareMethod")=="==");
        Require(conditions.Length==4 && Field(talk,"target")==Field(report,"target") &&
            Field(talk,"value")=="1" && Field(report,"value")=="3", "dialogue");
        Require(route["status"]!.AsArray().Single()!.GetValue<int>()==5, "helper status");

        string[] Requires(JsonObject node) => node["visibilityConditions"]!.AsArray().OfType<JsonObject>()
            .Select(c=>Field(c,"conditionType")=="CompleteCondition" ? Field(c,"target") :
                throw new InvalidDataException("Unsupported visibility condition")).ToArray();
        Require(Requires(talk).Length==0 && Requires(route).Single()==Field(talk,"id") &&
            Requires(report).Single()==Field(route,"id") && Requires(visits).Single()==Field(talk,"id"),"order");

        var helper = data[Field(route,"target")]!["conditions"]!;
        string Previous(JsonNode conditions)
        {
            var gate=conditions["AvailableForStart"]!.AsArray().Single()!;
            Require(Field(gate,"conditionType")=="Quest" && gate["status"]!.AsArray().Single()!.GetValue<int>()==4,"helper prerequisite");
            return Field(gate,"target");
        }
        var prerequisite = data[Previous(helper)]!["conditions"]!;
        var flag = prerequisite["AvailableForFinish"]!.AsArray().Single()!;
        Require(Previous(prerequisite)==intro && Field(flag,"target")==Field(talk,"target") &&
            Field(flag,"value")=="1" && Field(flag,"compareMethod")==">=","helper dialogue");

        var alternatives = helper["Fail"]!.AsArray().OfType<JsonObject>().Select(counter=>{
            var parts=counter["counter"]!["conditions"]!.AsArray().OfType<JsonObject>().ToArray();
            var map=parts.Single(n=>Field(n,"conditionType")=="Location");
            Require(parts.Length==2 && map["target"]!.AsArray().Single()!.ToString()=="Interchange","map");
            var exit=parts.Single(n=>Field(n,"conditionType")=="ExitStatus");
            var statuses=exit["status"]!.AsArray().Select(s=>s!.ToString()).ToHashSet();
            return new {statuses,limit=counter["value"]!.GetValue<int>()};
        }).ToArray();
        var success=alternatives.Single(a=>a.statuses.SetEquals(["Survived","Runner","Transit"]));
        var retry=alternatives.Single(a=>a.statuses.SetEquals(["Killed","MissingInAction"]));
        Require(alternatives.Length==2 && success.limit==1 && retry.limit==visits["value"]!.GetValue<int>() &&
                retry.limit==3,"alternative thresholds");

        object Goal(JsonObject c) => new {
            id=Field(c,"id"), text=Field(loc,Field(c,"id")), requires=Requires(c),
            // Talk and report are single dialogue actions, not numeric item counts.
            value=1, old=1, common=false,
            outcomes=c==route ? new[]{success,retry} : null
        };
        return [Goal(talk),Goal(route),Goal(report)];
    }
}

