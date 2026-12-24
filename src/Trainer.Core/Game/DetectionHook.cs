using System.Text;
using Trainer.Core.Memory;

namespace Trainer.Core.Game;

/// <summary>
/// Makes Link imperceptible to enemies and wild animals, at the point every sense goes through.
///
/// Each creature of the game has an "Awareness" component: sight, hearing, terror, worry and base proximity. Before a source is
/// handed to ANY of them, the game asks one function (1.9.0: main+0x10E0A00) "is this source myself?" and ignores the source
/// when the answer is yes. It is called from two functions only, twice each: sight/proximity/terror/worry, and hearing.
/// Those 4 calls are sent to a small routine that also answers yes when the observer is an enemy or a wild animal (actors "Enemy_*", "Animal_*") and the
/// source is Link ("GameROMPlayer"). Everything else goes to the game's function unchanged.
///
/// Only the memory of the running process is changed; the calls are put back when the cheat is turned off.
/// </summary>
public sealed class DetectionHook
{
    const ulong IsSelf = 0x10E0A00, SensesUpdate = 0x10E02E0, HearingUpdate = 0x10E0B4C;
    const int Data = 0x800, CaveSize = 0x1000;
    const ulong Magic = 0x3130_4B48_5754_4F42;   // "BOTWHK01"

    /// <summary>Creatures left untouched: bosses and fights the game imposes, which might not start or not go on without perception,
    /// and mounts and domestic animals.
    /// Prefixes of the actor name; '\u0001' = the name must end there. (The DLC's final monk is not an "Enemy_" actor.)</summary>
    static readonly string[] Excluded =
    {
        "Enemy_SiteBoss",               // the four Blights (also the castle's and the DLC's)
        "Enemy_Ganon\u0001", "Enemy_Ganon_", "Enemy_GanonBeast", "Enemy_GanonGhost",
        "Enemy_Guardian_Mini",          // shrine combat trials
        "Enemy_Assassin_Senior",        // Master Kohga
        "Enemy_Assassin_Middle_Quest",  // quest duel
        "Enemy_SandwormR",              // Molduking (Champions' Ballad)
        "Enemy_Golem_Fire_R",           // Igneo Talus Titan (Champions' Ballad)
        "Animal_Horse", "Animal_Donkey", "Animal_Sunazarashi",   // mounts (the last one: sand seals)
        "Animal_Dog", "Animal_Cow", "Animal_Sheep", "Animal_Goat", "Animal_Kokko",   // domestic (wild goats are Animal_WildGoat)
    };

    public static bool IsCreature(string name) => name.StartsWith("Enemy_", StringComparison.Ordinal) || name.StartsWith("Animal_", StringComparison.Ordinal);
    public static bool IsExcluded(string name) =>
        Excluded.Any(e => e[^1] == '\u0001' ? name == e[..^1] : name.StartsWith(e, StringComparison.Ordinal));

    readonly ProcessMemory _m;
    readonly ulong _target, _nearBase;
    readonly int _nearSize;
    ulong _cave;                        // the routine, written when the cheat is first turned on
    readonly ulong[] _sites;

    DetectionHook(ProcessMemory m, GameLibrary lib, ulong target, ulong[] sites) { _m = m; _nearBase = lib.Base; _nearSize = lib.Size; _target = target; _sites = sites; }

    /// <summary>Checks that the game code is the expected one. Nothing in the game is changed, except that
    /// calls still diverted by a trainer that did not close normally are put back.</summary>
    public static DetectionHook Prepare(ProcessMemory m, GameLibrary lib, Action<string> log)
    {
        if (lib.GameVersion != GameLibrary.SupportedGame)
            throw new NotSupportedException($"le jeu chargé est en version {lib.GameVersion} ; seule la {GameLibrary.SupportedGame} est prise en charge");
        if (lib.GuestBase >> 36 != 7) throw new NotSupportedException("emplacement mémoire du jeu inattendu");
        ulong target = lib.Native(IsSelf), senses = lib.Native(SensesUpdate), hearing = lib.Native(HearingUpdate);
        if (target == 0 || senses == 0 || hearing == 0) throw new NotSupportedException("fonctions de perception introuvables dans cette version de Savage Wind");

        bool OwnRoutine(ulong a) => (a & 0xFFFF) == 0 && m.Read<ulong>(a + Data + 24) == Magic;
        var left = lib.Calls(m, senses, OwnRoutine).Concat(lib.Calls(m, hearing, OwnRoutine)).ToList();
        if (left.Count > 0)
        {
            m.WriteCode(left.Select(s => (s + 1, Rel(s, target))).ToList());
            log("Modification laissée par une session précédente du trainer retirée : code d'origine du jeu rétabli");
        }

        var a = lib.Calls(m, senses, t => t == target);
        var b = lib.Calls(m, hearing, t => t == target);
        if (a.Count != 2 || b.Count != 2)
            throw new NotSupportedException($"le code de perception de cette version n'a pas la forme attendue ({a.Count}+{b.Count} appels au lieu de 2+2)");

        return new DetectionHook(m, lib, target, a.Concat(b).ToArray());
    }

    void WriteRoutine()
    {
        ulong cave = _m.AllocNear(_nearBase, _nearSize, CaveSize);
        var code = Routine(cave, _target);
        if (code.Length > Data || !_m.WriteBytes(cave, code) || !_m.ReadBytes(cave, code.Length).AsSpan().SequenceEqual(code) || !_m.Write(cave + Data + 24, Magic))
            throw new InvalidOperationException("Écriture de la routine impossible.");
        _cave = cave;
    }

    static byte[] Rel(ulong site, ulong to) => BitConverter.GetBytes(checked((int)((long)to - (long)(site + 5))));
    static uint Text4(string s) => BitConverter.ToUInt32(Encoding.ASCII.GetBytes(s));

    static byte[] Routine(ulong cave, ulong target)
    {
        // Windows x64 convention: rcx = Cpu* (x0 at +0, x1 at +8). Volatile registers only; rcx is kept for the game's function.
        // Data: +0 enabled, +8 calls, +16 times Link was hidden, +24 magic.
        // Pointers of the game are all in 0x70_0000_0000..0x7F_FFFF_FFFF: with anything else, the game's function decides.
        const byte E = 4, NE = 5;
        var x = new Asm(cave);
        void CheckRdx() => x.B(0x49, 0x89, 0xD0, 0x49, 0xC1, 0xE8, 0x24, 0x41, 0x83, 0xF8, 0x07).Jcc(NE, "game");  // (rdx >> 36) == 7
        void CheckR9() => x.B(0x4D, 0x89, 0xC8, 0x49, 0xC1, 0xE8, 0x24, 0x41, 0x83, 0xF8, 0x07).Jcc(NE, "game");   // (r9 >> 36) == 7

        x.MovRaxImm(cave + Data);
        x.B(0xF0, 0x48, 0xFF, 0x40, 0x08);                                  // lock inc qword [rax+8]
        x.B(0x83, 0x38, 0x00).Jcc(E, "game");                               // cmp dword [rax],0

        // --- the source: is it Link?
        x.B(0x4C, 0x8B, 0x49, 0x08); CheckR9();                             // r9 = x1, the source
        x.B(0x45, 0x8B, 0x51, 0x10);                                        // r10d = id of its link to an actor
        x.B(0x41, 0x83, 0xFA, 0xFF).Jcc(E, "game");                         // -1: none
        x.B(0x4D, 0x8B, 0x49, 0x08); CheckR9();                             // r9 = unit
        x.B(0x45, 0x39, 0x51, 0x40).Jcc(NE, "game");                        // [r9+40h] == r10d: link still valid
        x.B(0x4D, 0x8B, 0x49, 0x48); CheckR9();                             // r9 = actor
        x.B(0x4D, 0x8B, 0x49, 0x10); CheckR9();                             // r9 = its name
        x.B(0x41, 0x81, 0x39).D(Text4("Game")).Jcc(NE, "game");
        x.B(0x41, 0x81, 0x79, 0x04).D(Text4("ROMP")).Jcc(NE, "game");
        x.B(0x41, 0x81, 0x79, 0x08).D(Text4("laye")).Jcc(NE, "game");

        // --- the observer: is it an enemy or an animal?
        x.B(0x48, 0x8B, 0x11); CheckRdx();                                  // rdx = x0, the Awareness
        x.B(0x48, 0x8B, 0x92).D(0x2E0); CheckRdx();                         // rdx = its actor
        x.B(0x48, 0x8B, 0x52, 0x10); CheckRdx();                            // rdx = its name
        x.B(0x81, 0x3A).D(Text4("Enem")).Jcc(NE, "animal");
        x.B(0x66, 0x81, 0x7A, 0x04, (byte)'y', (byte)'_').Jcc(NE, "game").Jmp("search");
        x.Label("animal");
        x.B(0x81, 0x3A).D(Text4("Anim")).Jcc(NE, "game");
        x.B(0x66, 0x81, 0x7A, 0x04, (byte)'a', (byte)'l').Jcc(NE, "game");
        x.B(0x80, 0x7A, 0x06, (byte)'_').Jcc(NE, "game");

        // --- one of those left untouched?  r8 = position in the list, r9 = position in the name
        x.Label("search");
        x.RipLabel(new byte[] { 0x4C, 0x8D, 0x05 }, "list");                // lea r8,[list]
        x.Label("entry");
        x.B(0x41, 0x80, 0x38, 0x00).Jcc(E, "hide");                         // end of the list
        x.B(0x49, 0x89, 0xD1);                                              // r9 = rdx
        x.Label("char");
        x.B(0x45, 0x8A, 0x10);                                              // r10b = [r8]
        x.B(0x45, 0x84, 0xD2).Jcc(E, "game");                               // whole prefix matched: leave this one alone
        x.B(0x41, 0x80, 0xFA, 0x01).Jcc(E, "exact");
        x.B(0x45, 0x3A, 0x11).Jcc(NE, "skip");                              // r10b == [r9] ?
        x.B(0x49, 0xFF, 0xC0, 0x49, 0xFF, 0xC1).Jmp("char");                // inc r8, r9
        x.Label("exact");
        x.B(0x41, 0x80, 0x39, 0x00).Jcc(E, "game");                         // the name ends here: matched
        x.Label("skip");                                                    // to the next entry
        x.B(0x45, 0x8A, 0x10, 0x49, 0xFF, 0xC0);                            // r10b = [r8] ; inc r8
        x.B(0x45, 0x84, 0xD2).Jcc(NE, "skip");
        x.Jmp("entry");

        // --- no: same answer as for the creature's own body, the source is ignored
        x.Label("hide");
        x.B(0xF0, 0x48, 0xFF, 0x40, 0x10);                                  // lock inc qword [rax+16]
        x.B(0x48, 0xC7, 0x01, 0x01, 0x00, 0x00, 0x00, 0xC3);                // x0 = 1 ; ret
        x.Label("game").MovRaxImm(target).B(0xFF, 0xE0);                    // jmp to the game's function

        x.Align(16).Label("list");
        foreach (var e in Excluded) x.B(Encoding.ASCII.GetBytes(e)).B(0);
        x.B(0);
        return x.Build();
    }

    bool SitesGoTo(ulong to) => _sites.All(s => _m.Read<byte>(s) == 0xE8 && _m.Read<int>(s + 1) == BitConverter.ToInt32(Rel(s, to)));

    public bool IsInPlace => _cave != 0 && _m.Read<int>(_cave + Data) == 1 && SitesGoTo(_cave);
    public ulong Calls => _m.Read<ulong>(_cave + Data + 8);
    public ulong Hidden => _m.Read<ulong>(_cave + Data + 16);

    public bool Enable()
    {
        if (_cave == 0) WriteRoutine();
        if (!SitesGoTo(_cave))
        {
            if (!SitesGoTo(_target)) return false;      // changed by something else: never overwrite blindly
            _m.WriteCode(_sites.Select(s => (s + 1, Rel(s, _cave))).ToList());
        }
        _m.Write(_cave + Data, 1);
        return IsInPlace;
    }

    /// <summary>Immediate: the routine passes everything on from its next call, then the game's own calls are put back.
    /// Its memory stays allocated (4 KB), because a thread of the game may still be running it.</summary>
    public bool Disable()
    {
        if (_cave == 0) return true;
        _m.Write(_cave + Data, 0);
        if (SitesGoTo(_cave)) _m.WriteCode(_sites.Select(s => (s + 1, Rel(s, _target))).ToList());
        return SitesGoTo(_target);
    }
}
