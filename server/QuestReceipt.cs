using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Models.Utils;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Efir;

public record ReceiptRequest([property:JsonPropertyName("quest")] string? Quest):IRequestData;

// Only inspect the requesting session's existing PMC record. No quest refresh,
// status changes, item events, saves or reward processing on this route.
[Injectable]
public sealed class ReceiptRouter(JsonUtil json,SaveServer saves):StaticRouter(json,[
    new RouteAction<ReceiptRequest>("/efir/quest-status",(_,req,id,_,_)=>{
        var key=req?.Quest;
        if(key is not {Length:24}||!key.All(Uri.IsHexDigit)||
           !saves.GetProfiles().TryGetValue(id,out var profile))return ValueTask.FromResult("{}");
        var entry=profile.CharacterData?.PmcData?.Quests?.FirstOrDefault(q=>q.QId.ToString()==key);
        return ValueTask.FromResult(JsonSerializer.Serialize(new{quest=key,status=entry==null?-1:(int)entry.Status}));
    })
]);
