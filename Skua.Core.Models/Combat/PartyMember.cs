namespace Skua.Core.Models.Combat;

/// <summary>
/// Another player in your party.
/// </summary>
/// <param name="Name">The name of the player, in lower case.</param>
/// <param name="IsLeader">Whether this player leads the party.</param>
/// <param name="InSameCell">Whether this player is in the same map and cell as you.</param>
/// <param name="State">HP, MP, auras, targets and more. The game only sends these for players in your map, for others it is <see langword="null"/>.</param>
public sealed record PartyMember(string Name, bool IsLeader, bool InSameCell, UnitState? State)
{
    public bool InSameMap => State is not null;
}
