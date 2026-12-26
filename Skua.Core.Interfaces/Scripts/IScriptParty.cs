using Skua.Core.Models.Combat;

namespace Skua.Core.Interfaces;

/// <summary>
/// Gives information about the party you are in.
/// </summary>
public interface IScriptParty
{
    /// <summary>
    /// The other players in the party with their current state, without you. Empty if you are not in a party.
    /// </summary>
    /// <remarks>This asks the game every time, so keep the result in a variable while you work with it.</remarks>
    List<PartyMember> Members { get; }

    /// <summary>
    /// The name of the party leader, empty if you are not in a party.
    /// </summary>
    string Leader { get; }

    /// <summary>
    /// Whether you lead the party.
    /// </summary>
    bool IsLeader { get; }

    /// <summary>
    /// Whether you are in a party.
    /// </summary>
    bool InParty { get; }

    /// <summary>
    /// Gets the living member in your cell with the lowest HP in percent, for example to decide on a heal.
    /// </summary>
    PartyMember? GetWeakest()
    {
        return Members.Where(m => m.InSameCell && m.State!.Alive).MinBy(m => m.State!.HPPercent);
    }
}
