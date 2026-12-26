using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Skua.Core.Models.Auras;
using Skua.Core.Models.Combat;

namespace Skua.Core.Utils;

/// <summary>
/// Turns the combat packets of the game into <see cref="CombatHit"/>, <see cref="CombatText"/> and <see cref="AuraChange"/> objects.
/// </summary>
public static class CombatPacketParser
{
    /// <summary>
    /// The game is loose with its types (nulls, numbers as text), so values that don't fit are skipped.
    /// </summary>
    public static readonly JsonSerializerSettings LenientSettings = new()
    {
        NullValueHandling = NullValueHandling.Ignore,
        Error = (_, e) => e.ErrorContext.Handled = true
    };

    private static readonly JsonSerializer _serializer = JsonSerializer.Create(LenientSettings);

    /// <param name="data">The "dataObj" of an extension packet.</param>
    /// <param name="getMonsterName">Gets the name of a monster by its map ID, only called for messages that contain it.</param>
    /// <returns>The events in the order the game handles them. Empty for packets that aren't about combat.</returns>
    public static List<object> Parse(JObject data, Func<int, string?> getMonsterName)
    {
        List<object> events = new();
        DateTime now = DateTime.Now;
        string cmd = Text(data["cmd"]);
        switch (cmd)
        {
            case "ct":
            case "sar":
                foreach (JObject aura in Objects(data["a"]))
                    AddAuras(aura);
                foreach (JObject result in Objects(data["sara"]).Concat(Objects(data["sarsa"])))
                    AddHits(result);
                foreach (JObject anim in Objects(data["anims"]))
                    AddAnimationText(anim);
                break;

            case "sars":
            case "showAuraResult":
                AddHits(data);
                break;

            default:
                if (cmd.StartsWith("aura"))
                    AddAuras(data);
                break;
        }
        return events;

        void AddHits(JObject result)
        {
            if (Text(result["iRes"]) != "1")
                return;
            CombatUnit? source = CombatUnit.Parse(Text(result["cInf"]));
            if (result["actionResult"] is JObject single)
                AddHit(single, source);
            foreach (JObject hit in Objects(result["a"]))
                AddHit(hit, source);
        }

        void AddHit(JObject hit, CombatUnit? source)
        {
            if (CombatUnit.Parse(Text(hit["tInf"])) is not CombatUnit target)
                return;
            _ = double.TryParse(Text(hit["hp"]), System.Globalization.CultureInfo.InvariantCulture, out double damage);
            events.Add(new CombatHit(
                CombatUnit.Parse(Text(hit["cInf"])) ?? source, target, Text(hit["type"]), (int)damage, Text(hit["typ"]) == "d", now));
        }

        void AddAnimationText(JObject anim)
        {
            string text = Text(anim["msg"]);
            if (text.Length == 0)
                return;
            CombatUnit? source = CombatUnit.Parse(Text(anim["cInf"]));
            if (source is { IsMonster: true } monster && text.Contains("<mon>"))
                text = text.Replace("<mon>", getMonsterName(monster.ID) ?? "The monster");
            CombatUnit? target = CombatUnit.Parse(Text(anim["tInf"]).Split(',')[0]);
            events.Add(new CombatText(text, source, target, Text(anim["animStr"]), false, now));
        }

        void AddAuras(JObject change)
        {
            AuraChangeType? type = Text(change["cmd"]) switch
            {
                "aura+" or "aura++" or "aura+p" => AuraChangeType.Added,
                "aura-" or "aura--" => AuraChangeType.Removed,
                "aura=" => AuraChangeType.StacksChanged,
                "aura*" => AuraChangeType.Immune,
                _ => null
            };
            if (type is null || CombatUnit.Parse(Text(change["tInf"])) is not CombatUnit target)
                return;

            CombatUnit? source = CombatUnit.Parse(Text(change["cInf"]));
            IEnumerable<JObject> auras = change["auras"] is JArray list
                ? Objects(list)
                : change["aura"] is JObject one ? new[] { one } : Enumerable.Empty<JObject>();
            if (type == AuraChangeType.Immune && !auras.Any())
                events.Add(new AuraChange(AuraChangeType.Immune, new Aura(), source, target, now));
            foreach (JObject json in auras)
            {
                Aura? aura = json.ToObject<Aura>(_serializer);
                if (string.IsNullOrEmpty(aura?.Name))
                    continue;
                // Losing some of the stacks is sent as a removal too.
                AuraChangeType actual = type == AuraChangeType.Removed && aura.Stacks > 0 ? AuraChangeType.StacksChanged : type.Value;
                events.Add(new AuraChange(actual, aura, source, target, now));

                string? text = actual switch
                {
                    AuraChangeType.Added => aura.MsgOn,
                    AuraChangeType.Removed => aura.MsgOff,
                    _ => null
                };
                if (string.IsNullOrEmpty(text))
                    continue;
                bool onlyForTarget = text[0] == '@';
                events.Add(new CombatText(onlyForTarget ? text[1..] : text, source, target, string.Empty, onlyForTarget, now));
            }
        }
    }

    private static string Text(JToken? token) => token is JValue { Value: not null } value ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;

    private static IEnumerable<JObject> Objects(JToken? token) => token switch
    {
        JArray array => array.OfType<JObject>(),
        // Flash arrays can arrive as objects with the indexes as keys.
        JObject obj => obj.Properties().Select(p => p.Value).OfType<JObject>(),
        _ => Enumerable.Empty<JObject>()
    };
}
