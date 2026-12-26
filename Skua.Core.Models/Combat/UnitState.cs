using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Skua.Core.Models.Auras;
using Skua.Core.Models.Players;

namespace Skua.Core.Models.Combat;

/// <summary>
/// The live combat state of a player or a monster.
/// </summary>
public class UnitState
{
    /// <summary>
    /// The map ID of the monster, 0 for players.
    /// </summary>
    [JsonProperty("MonMapID")]
    public int MapID { get; set; }

    /// <summary>
    /// The global ID of the monster, 0 for players.
    /// </summary>
    [JsonProperty("MonID")]
    public int MonsterID { get; set; }

    /// <summary>
    /// The entity ID of the player, 0 for monsters.
    /// </summary>
    [JsonProperty("entID")]
    public int EntID { get; set; }

    /// <summary>
    /// The name of the player, empty for monsters.
    /// </summary>
    [JsonProperty("uoName")]
    public string PlayerName { get; set; } = string.Empty;

    [JsonProperty("strFrame")]
    public string Cell { get; set; } = string.Empty;

    [JsonProperty("intHP")]
    public int HP { get; set; }

    [JsonProperty("intHPMax")]
    public int MaxHP { get; set; }

    [JsonProperty("intMP")]
    public int MP { get; set; }

    [JsonProperty("intMPMax")]
    public int MaxMP { get; set; }

    [JsonProperty("intSP")]
    public int SP { get; set; }

    [JsonProperty("intLevel")]
    public int Level { get; set; }

    /// <summary>
    /// 0 is dead, 1 is idle and 2 is in combat.
    /// </summary>
    [JsonProperty("intState")]
    public int State { get; set; }

    /// <summary>
    /// The stats, if the game sent them. This is usually only the case for your own character.
    /// </summary>
    [JsonProperty("sta")]
    public PlayerStats? Stats { get; set; }

    [JsonProperty("auras")]
    public List<Aura> Auras { get; set; } = new();

    [JsonProperty("targets")]
    private JToken? RawTargets { get; set; }

    /// <summary>
    /// Everyone this unit is fighting. For a monster these are the players that have its aggro.
    /// </summary>
    [JsonIgnore]
    public IEnumerable<CombatUnit> Targets => RawTargets is JObject targets
        ? targets.Properties().Select(p => CombatUnit.Parse($"{p.Value}:{p.Name}")).OfType<CombatUnit>()
        : Enumerable.Empty<CombatUnit>();

    [JsonIgnore]
    public CombatUnit Unit => MapID > 0 ? new(true, MapID) : new(false, EntID);

    [JsonIgnore]
    public bool Alive => HP > 0 && State > 0;

    [JsonIgnore]
    public bool InCombat => State == 2;

    /// <summary>
    /// The current HP in percent of the maximum.
    /// </summary>
    [JsonIgnore]
    public double HPPercent => MaxHP > 0 ? 100d * HP / MaxHP : 0;

    public Aura? GetAura(string name) => Auras.Find(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public bool HasAura(string name) => GetAura(name) is not null;
}
