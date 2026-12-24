using Trainer.Core.Memory;

namespace Trainer.Core.Game;

/// <param name="Valid">A game world is loaded.</param>
/// <param name="Creatures">Active enemies and wild animals the cheat applies to.</param>
/// <param name="Aware">Those that perceive Link right now, through any sense.</param>
/// <param name="Untouched">Active bosses and imposed fights, left as they are (mounts and domestic animals are not counted).</param>
public readonly record struct PerceptionState(bool Valid, int Creatures, int Aware, int Untouched);

/// <summary>Read-only view of what active creatures perceive (Awareness components, game 1.9.0). Lets the trainer check the
/// effect in the game itself instead of assuming it.</summary>
public sealed class Perception
{
    const ulong Manager = 0x1E39BA8;
    readonly ProcessMemory _m;
    readonly ulong _base;
    public Perception(ProcessMemory m, ulong guestBase) { _m = m; _base = guestBase; }

    static bool Guest(ulong p) => p >> 36 == 7;

    public PerceptionState Read()
    {
        ulong mgr = _m.Ptr(_base + Manager);
        if (!Guest(mgr)) return default;
        ulong arr = _m.Ptr(mgr + 0x30);
        int n = _m.Read<int>(mgr + 0x38);
        if (!Guest(arr) || n is < 0 or > 4096) return default;
        int creatures = 0, aware = 0, untouched = 0;
        for (int i = 0; i < n; i++)
        {
            ulong a = _m.Ptr(arr + (ulong)i * 8);
            if (!Guest(a)) continue;
            var name = ActorName(_m.Ptr(a + 0x2E0));
            if (!DetectionHook.IsCreature(name)) continue;
            if (DetectionHook.IsExcluded(name)) { if (name[0] == 'E') untouched++; continue; }
            creatures++;
            if (PerceivesLink(a)) aware++;
        }
        return new(true, creatures, aware, untouched);
    }

    string ActorName(ulong actor)
    {
        if (!Guest(actor)) return "";
        ulong p = _m.Ptr(actor + 0x10);
        return Guest(p) ? _m.ReadAnsi(p, 48) : "";
    }

    bool PerceivesLink(ulong a)
    {
        if (HasLink(a + 8)) return true;                     // base proximity
        for (ulong c = 0; c < 4; c++)                        // sight, hearing, terror, worry
        {
            ulong s = _m.Ptr(a + 0x260 + c * 8);
            if (Guest(s) && HasLink(s + 8)) return true;
        }
        return false;
    }

    bool HasLink(ulong list)
    {
        int n = Math.Min(_m.Read<int>(list), 64);
        ulong arr = _m.Ptr(list + 8);
        if (!Guest(arr)) return false;
        for (int i = 0; i < n; i++)
        {
            ulong e = _m.Ptr(arr + (ulong)i * 8);
            if (!Guest(e)) continue;
            ulong unit = _m.Ptr(e + 8);
            int id = _m.Read<int>(e + 16);
            if (Guest(unit) && id != -1 && _m.Read<int>(unit + 0x40) == id && ActorName(_m.Ptr(unit + 0x48)) == "GameROMPlayer") return true;
        }
        return false;
    }
}
