namespace helengine.demake.doomscript;

/// <summary>A declaration does not establish which receiver implements an event
/// or whether a state request replaces the active execution context.</summary>
public sealed record EventComparison(string Key, string Status, EventDeclaration? Declaration, EventSignature Binding);

public static class EventContracts
{
    /// <summary>Compare only the argument and result types. Keep sys and entity
    /// rows separate even when both adapters share a scriptEvent name.</summary>
    public static EventComparison[] Compare(ScriptInventory header, ScriptProfile profile)
    {
        Conversion.ValidateEvents(profile);
        var events = header.EventDeclarations.ToDictionary(e => e.Name, StringComparer.Ordinal);
        var rows = new List<EventComparison>();
        foreach (var (key, binding) in profile.Events.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            string name = key.StartsWith("sys.", StringComparison.Ordinal) ? key[4..] :
                key.StartsWith("entity.", StringComparison.Ordinal) ? key[7..] : key;
            string status = !events.TryGetValue(name, out var declaration) ? "undeclared" :
                declaration.Result == binding.Result && declaration.Parameters.SequenceEqual(binding.Parameters)
                    ? "match" : "different";
            rows.Add(new(key, status, declaration, binding));
        }
        return rows.ToArray();
    }
}
