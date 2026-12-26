using Newtonsoft.Json;

namespace Skua.Core.Models.Players;

public class PlayerStats
{
    [JsonProperty("$tha")]
    public float Haste { get; set; }

    [JsonProperty("$STR")]
    public int Strength { get; set; }

    [JsonProperty("$WIS")]
    public int Wisdom { get; set; }

    [JsonProperty("$DEX")]
    public int Dexterity { get; set; }

    [JsonProperty("$END")]
    public int Endurance { get; set; }

    [JsonProperty("$INT")]
    public int Intellect { get; set; }

    [JsonProperty("$LCK")]
    public int Luck { get; set; }

    [JsonProperty("$ap")]
    public int AttackPower { get; set; }

    [JsonProperty("$sp")]
    public int SpellPower { get; set; }

    [JsonProperty("$tcr")]
    public float CriticalChance { get; set; }

    [JsonProperty("$scm")]
    public float CriticalMultiplier { get; set; }

    [JsonProperty("$tdo")]
    public float EvasionChance { get; set; }

    [JsonProperty("$thi")]
    public float HitChance { get; set; }

    /// <summary>
    /// Multiplier of all damage done, 1 is normal.
    /// </summary>
    [JsonProperty("$cao")]
    public float DamageMultiplier { get; set; } = 1;

    /// <summary>
    /// Multiplier of all damage taken, 1 is normal and lower is better.
    /// </summary>
    [JsonProperty("$cai")]
    public float DamageTakenMultiplier { get; set; } = 1;

    [JsonProperty("$cpo")]
    public float PhysicalDamageMultiplier { get; set; } = 1;

    [JsonProperty("$cpi")]
    public float PhysicalDamageTakenMultiplier { get; set; } = 1;

    [JsonProperty("$cmo")]
    public float MagicalDamageMultiplier { get; set; } = 1;

    [JsonProperty("$cmi")]
    public float MagicalDamageTakenMultiplier { get; set; } = 1;

    [JsonProperty("$cdo")]
    public float DamageOverTimeMultiplier { get; set; } = 1;

    [JsonProperty("$cdi")]
    public float DamageOverTimeTakenMultiplier { get; set; } = 1;

    [JsonProperty("$cho")]
    public float HealingMultiplier { get; set; } = 1;

    [JsonProperty("$chi")]
    public float HealingTakenMultiplier { get; set; } = 1;

    [JsonProperty("$cmc")]
    public float ManaCostMultiplier { get; set; } = 1;
}