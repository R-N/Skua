using Skua.Core.Interfaces;
using Skua.Core.Models.Combat;

namespace Skua.Core.Scripts;

public class ScriptParty : IScriptParty
{
    private readonly Lazy<IFlashUtil> _lazyFlash;
    private readonly Lazy<IScriptPlayer> _lazyPlayer;
    private readonly Lazy<IScriptCombat> _lazyCombat;
    private IFlashUtil Flash => _lazyFlash.Value;
    private IScriptPlayer Player => _lazyPlayer.Value;
    private IScriptCombat Combat => _lazyCombat.Value;

    public ScriptParty(Lazy<IFlashUtil> flash, Lazy<IScriptPlayer> player, Lazy<IScriptCombat> combat)
    {
        _lazyFlash = flash;
        _lazyPlayer = player;
        _lazyCombat = combat;
    }

    public List<PartyMember> Members
    {
        get
        {
            List<PartyMember> members = new();
            int count = Flash.GetGameObject<int>("world.partyMembers.length");
            if (count == 0)
                return members;

            string leader = Leader;
            string username = Player.Username ?? string.Empty;
            string cell = Player.Cell;
            for (int i = 0; i < count; i++)
            {
                string? name = Flash.GetArrayObject<string>("world.partyMembers", i);
                if (string.IsNullOrEmpty(name) || IsSame(name, username))
                    continue;
                UnitState? state = Combat.GetPlayerState(name);
                members.Add(new PartyMember(name, IsSame(name, leader), state is not null && state.Cell == cell, state));
            }
            return members;
        }
    }

    public string Leader => Flash.GetGameObject<string>("world.partyOwner") ?? string.Empty;

    public bool IsLeader => Leader is { Length: > 0 } leader && IsSame(leader, Player.Username);

    public bool InParty => Flash.GetGameObject<int>("world.partyMembers.length") > 0;

    private static bool IsSame(string a, string? b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
