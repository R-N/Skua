/*
name: Smart Battle
description: Fights by looking at auras, incoming damage, battle messages and the party. Made for Cryomancer; other classes use their Skua preset.
tags: battle, combat, cryomancer, boss, smart
*/
using Skua.Core.Interfaces;
using Skua.Core.Models.Combat;
using Skua.Core.Models.Skills;
using Skua.Core.Options;
using System;
using System.Collections.Generic;
using System.Linq;

public class SmartBattle
{
    private IScriptInterface Bot => IScriptInterface.Instance;

    public string OptionsStorage = "SmartBattle";
    public bool DontPreconfigure = true;
    public List<IOption> Options = new()
    {
        new Option<string>("map", "Map", "Map to fight in. Empty stays in the current one.", ""),
        new Option<string>("monster", "Monster", "Name of the monster. * fights everything in the cell you start in.", "*"),
        new Option<int>("kills", "Kills", "Stop after this many kills. 0 never stops.", 0),
        new Option<int>("defendBelow", "Defend below HP %", "Below this, Polar Vortex goes to Frozen Defense instead of Ice Age.", 50),
        new Option<string>("stopOn", "Stop attacking on", "Parts of battle messages, separated by |, that pause attacks for 4 seconds. Counter attacks are always handled.", ""),
        new Option<bool>("explain", "Explain", "Log every skill with the reason for it.", false),
    };

    private const int Freeze = 1, Shatter = 2, FrozenTears = 3, FlashFreeze = 4;

    private CombatUnit _me;
    private int _defendBelow;
    private bool _explain;
    private DateTime? _stoppedAt;
    private volatile bool _stoppedByText;
    private volatile int _killed;
    private DateTime _lastFlashFreeze;
    // Monsters that resisted Frozen: waiting for it before using Shatter would be pointless.
    private readonly HashSet<CombatUnit> _immuneToFrozen = new();

    public void ScriptMain(IScriptInterface bot)
    {
        string map = (Bot.Config!.Get<string>("map") ?? "").Trim();
        string monster = (Bot.Config.Get<string>("monster") ?? "*").Trim();
        int kills = Bot.Config.Get<int>("kills");
        string[] stopOn = (Bot.Config.Get<string>("stopOn") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _defendBelow = Bot.Config.Get<int>("defendBelow");
        _explain = Bot.Config.Get<bool>("explain");
        // Right after logging in, the class and inventory take a while to arrive.
        for (int i = 0; i < 120 && !Bot.ShouldExit && Bot.Player.CurrentClass is null; i++)
            Bot.Sleep(500);
        if (Bot.Player.CurrentClass?.Name is not string className)
        {
            Bot.Log("Your character hasn't loaded. Log in, wait until you see your items, and start again.");
            return;
        }
        _me = new CombatUnit(false, Bot.Player.ID);
        bool cryomancer = className.Equals("Cryomancer", StringComparison.OrdinalIgnoreCase);
        bool counterHandler = Bot.Combat.EnableCounterHandler;
        Bot.Combat.EnableCounterHandler = true;
        Bot.Events.CombatText += text => OnText(text, stopOn);
        Bot.Events.AuraChanged += OnAura;
        // Monsters can be back at full health before we look again, so count what the game reports.
        Bot.Events.MonsterKilled += _ => _killed++;

        try
        {
            if (map != "" && !Bot.Map.Name.Equals(map.Split('-')[0], StringComparison.OrdinalIgnoreCase))
            {
                Bot.Map.Join(map);
                Bot.Wait.ForMapLoad(map.Split('-')[0]);
                if (!Bot.Map.Name.Equals(map.Split('-')[0], StringComparison.OrdinalIgnoreCase))
                {
                    Bot.Log($"Couldn't join {map}.");
                    return;
                }
            }
            if (!cryomancer)
            {
                Bot.Log($"No smart rotation for {className}, using its Skua preset.");
                Bot.Skills.StartAdvanced(className, false);
            }
            Fight(monster, kills, cryomancer);
        }
        finally
        {
            Bot.Combat.EnableCounterHandler = counterHandler;
            Bot.Combat.StopAttacking = false;
            Bot.Skills.Stop();
        }
        Bot.Combat.Exit();
    }

    private void Fight(string monster, int kills, bool cryomancer)
    {
        string home = Bot.Player.Cell;
        Dictionary<int, string> names = Bot.Monsters.MapMonsters.ToDictionary(m => m.MapID, m => m.Name);
        if (monster != "*" && !names.Values.Any(n => n.Equals(monster, StringComparison.OrdinalIgnoreCase)))
        {
            Bot.Log($"There is no '{monster}' in {Bot.Map.Name}. Here: {string.Join(", ", names.Values.Distinct())}");
            return;
        }

        while (!Bot.ShouldExit && (kills <= 0 || _killed < kills))
        {
            if (Bot.Combat.Self is not { Alive: true })
            {
                Bot.Sleep(500);
                continue;
            }
            UnitState? target = PickTarget(monster, home, names);
            if (target is null)
            {
                Bot.Sleep(500);
                continue;
            }
            DateTime start = DateTime.Now;
            if (Kill(target.MapID, cryomancer))
                Bot.Log($"Kill {_killed}: {names[target.MapID]}, {target.MaxHP} HP, {(DateTime.Now - start).TotalSeconds:0.0} s, {Bot.Combat.Self?.HPPercent:0}% HP left");
        }
    }

    /// <summary>
    /// Prefers what the party leader fights, then what already attacks us, then the weakest. Moves to another cell if needed.
    /// </summary>
    private UnitState? PickTarget(string monster, string home, Dictionary<int, string> names)
    {
        List<UnitState> alive = Bot.Combat.GetMonsterStates()
            .Where(m => m.Alive && names.TryGetValue(m.MapID, out string? name)
                && (monster == "*" ? m.Cell == home : name.Equals(monster, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (alive.Count == 0)
            return null;

        string cell = Bot.Player.Cell;
        if (alive.All(m => m.Cell != cell))
        {
            Bot.Map.Jump(alive[0].Cell, "Left");
            Bot.Sleep(1000);
            return null;
        }
        CombatUnit[] leaderTargets = Bot.Party.Members.Find(m => m.IsLeader)?.State?.Targets.ToArray() ?? Array.Empty<CombatUnit>();
        return alive.Where(m => m.Cell == cell)
            .OrderByDescending(m => leaderTargets.Contains(m.Unit))
            .ThenByDescending(m => m.Targets.Contains(_me))
            .ThenBy(m => m.HP)
            .First();
    }

    /// <returns>Whether we got a kill. Otherwise the monster is gone or we died.</returns>
    private bool Kill(int id, bool cryomancer)
    {
        int before = _killed;
        while (!Bot.ShouldExit)
        {
            if (_killed != before)
                return true;
            UnitState? self = Bot.Combat.Self;
            UnitState? foe = Bot.Combat.GetMonsterState(id);
            if (self is not { Alive: true } || foe is not { Alive: true } || foe.Cell != Bot.Player.Cell)
            {
                // The report of the kill can come a moment after the monster is gone.
                Bot.Sleep(300);
                return _killed != before;
            }

            if (!MayAttack())
            {
                Bot.Sleep(100);
                continue;
            }
            if (Bot.Player.Target?.MapID != id)
            {
                Bot.Combat.Attack(id);
                Bot.Combat.ApproachTarget();
            }
            if (cryomancer)
            {
                (int skill, string reason) = ChooseCryomancer(self, foe);
                if (skill > 0 && Bot.Skills.UseSkill(skill))
                {
                    // The game refuses skills that are out of range without telling: the cooldown doesn't start.
                    if (Bot.Skills.GetCooldown(skill) == 0)
                    {
                        Bot.Combat.ApproachTarget();
                        Bot.Sleep(400);
                        continue;
                    }
                    if (skill == FlashFreeze)
                        _lastFlashFreeze = DateTime.Now;
                    if (_explain)
                        Bot.Log($"{Names[skill]}: {reason} [me {self.HPPercent:0}% HP {self.MP} MP, foe {foe.HP} HP]");
                }
            }
            Bot.Sleep(100);
        }
        return false;
    }

    private static readonly string[] Names = { "", "Freeze", "Shatter", "Frozen Tears", "Flash Freeze" };

    /// <summary>
    /// Flash Freeze gives Polar Vortex, which the next Shatter turns into Ice Age (crit)
    /// or the next Frozen Tears into Frozen Defense (less damage). Shatter hits twice as hard on a Frozen target.
    /// </summary>
    private (int Skill, string Reason) ChooseCryomancer(UnitState self, UnitState foe)
    {
        SkillInfo[]? skills = Bot.Player.Skills;
        if (skills is null || skills.Length <= FlashFreeze)
            return (0, "");
        double manaCost = self.Stats?.ManaCostMultiplier ?? 1;
        bool Ready(int skill) => self.MP >= skills[skill].MP * manaCost && Bot.Skills.CanUseSkill(skill);

        DateTime now = DateTime.Now;
        IReadOnlyList<CombatHit> hits = Bot.Combat.RecentHits;
        double takenPerSecond = hits.Where(h => h.Target == _me && !h.IsHeal && h.Time > now.AddSeconds(-6)).Sum(h => h.Damage) / 6d;
        bool danger = self.HPPercent < _defendBelow || self.HP < takenPerSecond * 12;

        int[] myHits = hits.Where(h => h.Source == _me && !h.IsHeal && !h.IsOverTime && h.Damage > 0).TakeLast(6).Select(h => h.Damage).ToArray();
        if (myHits.Length >= 3 && foe.HP < myHits.Average() && Ready(Freeze))
            return (Freeze, "enough to finish it, saves the rest");

        bool frozen = foe.HasAura("Frozen");
        bool immune;
        lock (_immuneToFrozen)
            immune = _immuneToFrozen.Contains(foe.Unit);

        // The game reports the aura a moment after the skill.
        if (self.HasAura("Polar Vortex") || now - _lastFlashFreeze < TimeSpan.FromSeconds(1.5))
        {
            if (danger && !self.HasAura("Frozen Defense"))
            {
                if (Ready(FrozenTears))
                    return (FrozenTears, $"Polar Vortex to Frozen Defense, taking {takenPerSecond:0} damage/s");
                return Ready(Freeze) ? (Freeze, "keeps Polar Vortex for Frozen Tears") : (0, "");
            }
            if (!frozen && !immune && Ready(Freeze))
                return (Freeze, "sets up Shatter");
            return Ready(Shatter) ? (Shatter, "Polar Vortex to Ice Age" + (frozen ? ", double damage" : "")) : (0, "");
        }

        // Without mana left for the follow-up, Polar Vortex would be wasted. The stun can still save a party member.
        bool followUp = self.MP >= (skills[FlashFreeze].MP + skills[Shatter].MP) * manaCost;
        PartyMember? weakest = Bot.Party.InParty ? Bot.Party.GetWeakest() : null;
        bool savesMember = weakest?.State is { HPPercent: < 40 } && foe.Targets.Contains(weakest.State.Unit);
        if ((followUp || savesMember) && Ready(FlashFreeze))
            return (FlashFreeze, savesMember ? $"stun protects {weakest!.Name}" : "damage, stun and Polar Vortex");

        int untilFlashFreeze = Bot.Skills.GetCooldown(FlashFreeze);
        bool vortexSoon = followUp && untilFlashFreeze < 3000;
        if ((danger || self.HPPercent < 75) && !vortexSoon && !self.HasAura("Frozen Tears") && Ready(FrozenTears))
            return (FrozenTears, "heal");
        if ((frozen || immune) && !vortexSoon && Ready(Shatter))
            return (Shatter, frozen ? "double damage on Frozen" : "target is immune to Frozen");
        if (!Ready(Freeze))
            return (0, "");
        if (!frozen && !immune)
            return (Freeze, "sets up Shatter");
        // As a filler it must leave the mana for Flash Freeze, which does far more damage.
        double needed = (skills[Freeze].MP + skills[FlashFreeze].MP + skills[Shatter].MP) * manaCost;
        return self.MP >= needed || untilFlashFreeze > 10000 ? (Freeze, "damage") : (0, "");
    }

    /// <summary>
    /// Skua stops attacks for a counter attack, and <see cref="OnText"/> for the messages in the options.
    /// </summary>
    private bool MayAttack()
    {
        if (!Bot.Combat.StopAttacking)
        {
            _stoppedAt = null;
            return true;
        }
        _stoppedAt ??= DateTime.Now;
        // The end of a counter attack is announced, but don't wait forever if that message gets lost.
        if (DateTime.Now - _stoppedAt < TimeSpan.FromSeconds(_stoppedByText ? 4 : 15))
            return false;
        _stoppedByText = false;
        _stoppedAt = null;
        Bot.Combat.StopAttacking = false;
        return true;
    }

    private void OnText(CombatText text, string[] stopOn)
    {
        if (_explain)
            Bot.Log($"Message from {text.Source}: {text.Text}");
        if (text.Source is not { IsMonster: true } || !stopOn.Any(s => text.Text.Contains(s, StringComparison.OrdinalIgnoreCase)))
            return;
        _stoppedByText = true;
        Bot.Combat.StopAttacking = true;
        Bot.Combat.CancelAutoAttack();
        Bot.Combat.CancelTarget();
        Bot.Log($"Attacks paused: {text.Text}");
    }

    private void OnAura(AuraChange change)
    {
        if (change.Type != AuraChangeType.Immune || change.Source != _me || !change.Target.IsMonster || change.Aura.Name is not ("" or "Frozen"))
            return;
        lock (_immuneToFrozen)
            _immuneToFrozen.Add(change.Target);
    }
}
