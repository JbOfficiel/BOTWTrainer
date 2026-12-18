using System.Diagnostics;
using Trainer.Core.Memory;

namespace Trainer.Core.Game;

/// <summary>The game code as Savage Wind loads it (swgame.dll). It is compiled on the player's PC, so its layout differs from one
/// build to the next: functions are found through the table the library itself exports (runtime/gamelib.h, swgame_tables),
/// from their address in the original game. No address of swgame.dll is ever hard-coded.</summary>
public sealed class GameLibrary
{
    public const string ModuleName = "swgame.dll";
    public const uint SupportedAbi = 4;
    public const string SupportedGame = "1.9.0";

    public ulong Base { get; }
    public int Size { get; }
    public string GameVersion { get; }
    /// <summary>Where the game's main module is in memory (Savage Wind keeps guest addresses as they are).</summary>
    public ulong GuestBase { get; }
    readonly ulong[] _addrs, _fns, _sortedFns;

    public GameLibrary(ProcessMemory m, ProcessModule module)
    {
        Base = (ulong)module.BaseAddress; Size = module.ModuleMemorySize;
        ulong t = TablesAddress(m, Export(m, "swgame_tables"));
        uint abi = m.Read<uint>(t);
        if (abi != SupportedAbi) throw new NotSupportedException($"format de {ModuleName} non pris en charge (ABI {abi}, attendu {SupportedAbi})");
        GameVersion = m.ReadAnsi(m.Ptr(t + 32), 16);
        ulong mod = m.Ptr(t + 16);
        if (m.ReadAnsi(m.Ptr(mod), 8) != "main") throw new NotSupportedException("table des modules du jeu inattendue");
        GuestBase = m.Ptr(mod + 8);
        ulong n = m.Ptr(m.Ptr(mod + 48));
        if (n is < 1000 or > 1_000_000) throw new NotSupportedException("table des fonctions du jeu inattendue");
        _addrs = ReadTable(m, m.Ptr(mod + 32), (int)n);
        _fns = ReadTable(m, m.Ptr(mod + 40), (int)n);
        _sortedFns = _fns.Distinct().ToArray();
        Array.Sort(_sortedFns);
    }

    static ulong[] ReadTable(ProcessMemory m, ulong a, int n)
    {
        var b = new byte[n * 8];
        if (!m.TryRead(a, b)) throw new InvalidOperationException("table des fonctions du jeu illisible");
        var r = new ulong[n];
        Buffer.BlockCopy(b, 0, r, 0, b.Length);
        return r;
    }

    ulong Export(ProcessMemory m, string name)
    {
        ulong nt = Base + m.Read<uint>(Base + 0x3C), dir = Base + m.Read<uint>(nt + 0x88);
        int n = m.Read<int>(dir + 24);
        ulong fns = Base + m.Read<uint>(dir + 28), names = Base + m.Read<uint>(dir + 32), ords = Base + m.Read<uint>(dir + 36);
        for (int i = 0; i < n && i < 4096; i++)
            if (m.ReadAnsi(Base + m.Read<uint>(names + (ulong)i * 4), 64) == name)
                return Base + m.Read<uint>(fns + m.Read<ushort>(ords + (ulong)i * 2) * 4UL);
        throw new NotSupportedException($"{ModuleName} n'exporte pas {name}");
    }

    static ulong Add(ulong a, int rel) => (ulong)((long)a + rel);

    /// <summary>swgame_tables() only returns the address of a constant (lea rax,[rip+x]): its operand is read, nothing is executed.</summary>
    static ulong TablesAddress(ProcessMemory m, ulong f)
    {
        var c = m.ReadBytes(f, 32);
        for (int i = 0; i + 7 <= c.Length; i++)
            if (c[i] == 0x48 && c[i + 1] == 0x8D && c[i + 2] == 0x05) return Add(f + (ulong)(i + 7), BitConverter.ToInt32(c, i + 3));
        throw new NotSupportedException($"point d'entrée de {ModuleName} inattendu");
    }

    /// <summary>Native function compiled from the game function at this offset of the main module (0 if there is none).</summary>
    public ulong Native(ulong guestOffset)
    {
        int i = Array.BinarySearch(_addrs, GuestBase + guestOffset);
        return i < 0 ? 0 : _fns[i];
    }

    /// <summary>Addresses of the direct calls (E8 rel32) inside a native function whose destination is accepted by <paramref name="target"/>.</summary>
    public List<ulong> Calls(ProcessMemory m, ulong function, Func<ulong, bool> target)
    {
        int i = Array.BinarySearch(_sortedFns, function);
        ulong end = i >= 0 && i + 1 < _sortedFns.Length ? _sortedFns[i + 1] : function + 0x1000;
        var b = m.ReadBytes(function, (int)Math.Min(end - function, 0x10000));
        var r = new List<ulong>();
        for (int p = 0; p + 5 <= b.Length; p++)
            if (b[p] == 0xE8 && target(Add(function + (ulong)(p + 5), BitConverter.ToInt32(b, p + 1)))) r.Add(function + (ulong)p);
        return r;
    }
}
