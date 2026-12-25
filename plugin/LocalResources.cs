using System.Text.Json;
using System.Text.RegularExpressions;

namespace Efir.Client;

internal sealed class LocalResources(string root)
{
    private readonly Dictionary<string,string> values=new();
    private readonly Dictionary<string,string> keys=new();
    internal void Load()
    {
        using var quests=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"database/templates/quests.json")));
        foreach(var q in quests.RootElement.EnumerateObject())
        {
            if(!q.Value.TryGetProperty("localization",out var loc)||loc.ValueKind!=JsonValueKind.Object||
               !loc.TryGetProperty("en",out var en)||en.ValueKind!=JsonValueKind.Object)continue;
            foreach(var pair in en.EnumerateObject()){
                if(pair.Value.ValueKind!=JsonValueKind.String)continue;
                var text=pair.Value.GetString()!;
                if(text.Length<4)continue;
                var key="@@q"+q.Name+"|"+pair.Name+"@@";
                values[key]=text;
                keys.TryAdd(text,key);
            }
        }
    }
    internal string Pack(string input)=>Regex.Replace(input,@"(?<=""(?:brief|title|text)"":)""(?:[^""\\]|\\.)*""",m=>{
        var value=JsonSerializer.Deserialize<string>(m.Value)!;
        if(keys.TryGetValue(value,out var key))return JsonSerializer.Serialize(key);
        return JsonSerializer.Serialize(string.Join(" · ",value.Split(" · ").Select(v=>keys.GetValueOrDefault(v,v))));
    });
    internal string Expand(string input)=>Regex.Replace(input,@"@@q[0-9a-f]{24}\|[^@]+@@|@@img[0-9a-f]+@@",m=>{
        var key=m.Value;
        if(key.StartsWith("@@img")){
            var path=Path.Combine(root,"images/trader/avatar",key[5..^2]+".png");
            return File.Exists(path)?JsonSerializer.Serialize(Convert.ToBase64String(File.ReadAllBytes(path)))[1..^1]:"";
        }
        if(!values.TryGetValue(key,out var text))throw new InvalidDataException("Missing SPT quest localization: "+key);
        return JsonSerializer.Serialize(text)[1..^1];
    });
}
