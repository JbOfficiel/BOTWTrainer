using Trainer.Core.Game;

namespace Trainer.Core.Cheats;

public enum CheatState { Off, Active, Waiting, Unsupported, Error }

/// <summary>Everything a cheat works with during one tick.</summary>
public sealed class CheatContext
{
    /// <summary>Null when the game code is not the expected one (see <see cref="Problem"/>).</summary>
    public DetectionHook? Detection { get; init; }
    public string Problem { get; init; } = "";
    public PerceptionState Perception { get; init; }
}

public abstract class Cheat
{
    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }
    public abstract string Category { get; }
    /// <summary>Game mechanism actually used (shown in the UI).</summary>
    public abstract string Mechanism { get; }

    volatile bool _enabled;
    public bool Enabled { get => _enabled; set => _enabled = value; }
    public CheatState State { get; private set; } = CheatState.Off;
    public string Status { get; private set; } = "";

    /// <summary>Called every trainer tick while enabled. Must check its effect in the game and set State/Status accordingly.</summary>
    public abstract void Tick(CheatContext c);
    /// <summary>Gives the game its own behaviour back. False: could not be verified.</summary>
    public abstract bool Restore(CheatContext c);
    public virtual void Reset() { }

    public void SetState(CheatState s, string status) { State = s; Status = status; }
}

public static class CheatCatalog
{
    public static List<Cheat> Create() => new() { new NoEnemyDetection() };

    /// <summary>Default keys (modifiers, virtual key). The numeric keypad, because Savage Wind has its own F keys.</summary>
    public static readonly Dictionary<string, (uint mods, uint vk)> DefaultKeys = new() { ["nodetection"] = (0, 0x61) };   // Num 1
}
