using Skua.Core.Models.Auras;

namespace Skua.Core.Models.Combat;

/// <summary>
/// Identifies a player or a monster in combat events.
/// </summary>
/// <param name="IsMonster">Whether this is a monster. Otherwise it is a player.</param>
/// <param name="ID">The map ID of the monster, or the entity ID of the player.</param>
public readonly record struct CombatUnit(bool IsMonster, int ID)
{
    /// <summary>
    /// Parses the game's notation: "m:3" for a monster, "p:1234" for a player.
    /// </summary>
    public static CombatUnit? Parse(string? info)
    {
        if (info is null || info.Length < 3 || info[1] != ':' || info[0] is not ('m' or 'p'))
            return null;
        return int.TryParse(info.AsSpan(2), out int id) ? new CombatUnit(info[0] == 'm', id) : null;
    }

    public override string ToString() => $"{(IsMonster ? "m" : "p")}:{ID}";
}

/// <summary>
/// One result of an attack, a heal or a damage over time tick on one target.
/// </summary>
/// <param name="Source">Who caused it, if the game says so.</param>
/// <param name="Target">Who received it.</param>
/// <param name="Type">The result as sent by the game, e.g. "hit", "crit", "miss", "dodge" or "none".</param>
/// <param name="Damage">The damage done. Negative values are heals.</param>
/// <param name="IsOverTime">Whether it came from an aura instead of a direct attack.</param>
/// <param name="Time">When it was received.</param>
public sealed record CombatHit(CombatUnit? Source, CombatUnit Target, string Type, int Damage, bool IsOverTime, DateTime Time)
{
    public bool IsCrit => Type == "crit";

    public bool IsHeal => Damage < 0;
}

/// <summary>
/// A battle message, like the warning a boss gives before a special attack.
/// </summary>
/// <param name="Text">The message, with the name of the monster filled in.</param>
/// <param name="Source">Who caused it, if the game says so.</param>
/// <param name="Target">The (first) target, if any.</param>
/// <param name="Animation">The animations that came with the message, separated by commas. Empty for aura messages.</param>
/// <param name="OnlyForTarget">Whether the game shows the message only to <paramref name="Target"/>.</param>
/// <param name="Time">When it was received.</param>
public sealed record CombatText(string Text, CombatUnit? Source, CombatUnit? Target, string Animation, bool OnlyForTarget, DateTime Time);

public enum AuraChangeType
{
    /// <summary>The aura was applied or refreshed, see <see cref="Aura.IsNew"/>.</summary>
    Added,

    /// <summary>Only the stacks changed, see <see cref="Aura.Stacks"/>.</summary>
    StacksChanged,

    /// <summary>The aura is gone.</summary>
    Removed,

    /// <summary>The target was immune. The game may not say to which aura, its name is empty then.</summary>
    Immune
}

/// <summary>
/// An aura applied to, changed on or removed from a player or monster.
/// </summary>
public sealed record AuraChange(AuraChangeType Type, Aura Aura, CombatUnit? Source, CombatUnit Target, DateTime Time);
