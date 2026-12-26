using CommunityToolkit.Mvvm.Messaging;
using Newtonsoft.Json;
using Skua.Core.Flash;
using Skua.Core.Interfaces;
using Skua.Core.Messaging;
using Skua.Core.Models.Combat;
using Skua.Core.Models.Monsters;
using Skua.Core.Utils;

namespace Skua.Core.Scripts;

public partial class ScriptCombat : IScriptCombat
{
    public ScriptCombat(
        Lazy<IFlashUtil> flash,
        Lazy<IScriptOption> options,
        Lazy<IScriptWait> wait,
        Lazy<IScriptPlayer> player,
        Lazy<IScriptMap> map)
    {
        _lazyFlash = flash;
        _lazyOptions = options;
        _lazyWait = wait;
        _lazyPlayer = player;
        _lazyMap = map;
        _messenger = StrongReferenceMessenger.Default;

        _messenger.Register<ScriptCombat, CounterAttackMessage, int>(this, (int)MessageChannels.GameEvents, CounterAttack);
        _messenger.Register<ScriptCombat, PlayerDeathMessage, int>(this, (int)MessageChannels.GameEvents, PlayerDead);
        _messenger.Register<ScriptCombat, ScriptStoppedMessage, int>(this, (int)MessageChannels.ScriptStatus, ScriptStopped);
        _messenger.Register<ScriptCombat, ScriptStartedMessage, int>(this, (int)MessageChannels.ScriptStatus, ScriptStarted);
        _messenger.Register<ScriptCombat, CombatHitMessage, int>(this, (int)MessageChannels.GameEvents, (r, m) => Remember(r._recentHits, m.Hit));
        _messenger.Register<ScriptCombat, CombatTextMessage, int>(this, (int)MessageChannels.GameEvents, (r, m) => Remember(r._recentTexts, m.Text));
    }

    private const int _historySize = 100;
    private readonly Queue<CombatHit> _recentHits = new();
    private readonly Queue<CombatText> _recentTexts = new();

    public IReadOnlyList<CombatHit> RecentHits => Copy(_recentHits);

    public IReadOnlyList<CombatText> RecentTexts => Copy(_recentTexts);

    private static void Remember<T>(Queue<T> history, T item)
    {
        lock (history)
        {
            if (history.Count == _historySize)
                history.Dequeue();
            history.Enqueue(item);
        }
    }

    private static T[] Copy<T>(Queue<T> history)
    {
        lock (history)
            return history.ToArray();
    }

    private void ScriptStarted(ScriptCombat recipient, ScriptStartedMessage message)
    {
        lock (recipient._recentHits)
            recipient._recentHits.Clear();
        lock (recipient._recentTexts)
            recipient._recentTexts.Clear();
    }

    public UnitState? Self => GetPlayerState(Player.Username);

    public UnitState? GetMonsterState(int mapId) => Read<UnitState>(Flash.Call("getGameObjectKey", "world.monTree", mapId.ToString()));

    public List<UnitState> GetMonsterStates() =>
        Read<Dictionary<string, UnitState?>>(Flash.GetGameObject("world.monTree"))?.Values.OfType<UnitState>().ToList() ?? new();

    public UnitState? GetPlayerState(string name) =>
        string.IsNullOrEmpty(name) ? null : Read<UnitState>(Flash.Call("getGameObjectKey", "world.uoTree", name.ToLower()));

    public List<UnitState> GetPlayerStates() => Map.PlayerNames?.Select(GetPlayerState).OfType<UnitState>().ToList() ?? new();

    private static T? Read<T>(string? json) where T : class
    {
        try
        {
            return string.IsNullOrEmpty(json) ? null : JsonConvert.DeserializeObject<T>(json, CombatPacketParser.LenientSettings);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private readonly Lazy<IFlashUtil> _lazyFlash;
    private readonly Lazy<IScriptOption> _lazyOptions;
    private readonly Lazy<IScriptWait> _lazyWait;
    private readonly Lazy<IScriptPlayer> _lazyPlayer;
    private readonly Lazy<IScriptMap> _lazyMap;
    private readonly IMessenger _messenger;

    private IFlashUtil Flash => _lazyFlash.Value;
    private IScriptOption Options => _lazyOptions.Value;
    private IScriptWait Wait => _lazyWait.Value;
    private IScriptPlayer Player => _lazyPlayer.Value;
    private IScriptMap Map => _lazyMap.Value;

    public bool EnableCounterHandler { get; set; } = false;

    public bool StopAttacking { get; set; }

    [MethodCallBinding("world.approachTarget", GameFunction = true)]
    private void _approachTarget()
    { }

    [MethodCallBinding("untargetSelf")]
    private void _untargetSelf()
    { }

    [MethodCallBinding("world.cancelTarget", RunMethodPost = true, GameFunction = true)]
    private void _cancelTarget()
    {
    }

    [MethodCallBinding("world.cancelAutoAttack", GameFunction = true)]
    private void _cancelAutoAttack()
    { }

    public void Exit()
    {
        if (Player.State == 1)
            return;
        CancelAutoAttack();
        CancelTarget();
        Map.Jump(Player.Cell, Player.Pad);
        Thread.Sleep(300);
        Map.Jump(Player.Cell, Player.Pad);
        Wait.ForCombatExit();
    }

    public bool Attack(string name)
    {
        if (StopAttacking)
        {
            CancelTarget();
            return false;
        }

        return Flash.Call<bool>("attackMonsterName", name);
    }

    public bool Attack(int id)
    {
        if (StopAttacking)
        {
            CancelTarget();
            return false;
        }

        return Flash.Call<bool>("attackMonsterID", id);
    }

    public bool AttackPlayer(string name)
    {
        return Flash.Call<bool>("attackPlayer", name);
    }

    private void PlayerDead(ScriptCombat recipient, PlayerDeathMessage message)
    {
        recipient.StopAttacking = false;
    }

    private void ScriptStopped(ScriptCombat recipient, ScriptStoppedMessage message)
    {
        recipient.StopAttacking = false;
    }

    private Monster? _target;

    private void CounterAttack(ScriptCombat recipient, CounterAttackMessage message)
    {
        if (EnableCounterHandler)
        {
            if (message.Faded)
            {
                recipient.StopAttacking = false;
                if (recipient._target is not null)
                    recipient.Attack(recipient._target.MapID);
                recipient._target = null;
                return;
            }
            recipient.StopAttacking = true;
            recipient._target = recipient.Player.Target;
            recipient.CancelAutoAttack();
            recipient.CancelTarget();
        }
    }
}