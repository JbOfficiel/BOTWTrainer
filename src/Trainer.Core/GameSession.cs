using System.Diagnostics;
using System.Text.RegularExpressions;
using Trainer.Core.Cheats;
using Trainer.Core.Game;
using Trainer.Core.Memory;

namespace Trainer.Core;

public enum ConnectionState { NotRunning, Attaching, Connected, Error }

/// <param name="Channel">"Stable" or "Nightly".</param>
/// <param name="GameVersion">Version of the game code, known once it is loaded.</param>
public sealed record GameVersionInfo(string ExePath, string Version, string Channel, string GameVersion)
{
    /// <summary>Reads the version of an installation from its files (the game does not need to be running).</summary>
    public static GameVersionInfo? Detect(string exePath)
    {
        if (!File.Exists(exePath)) return null;
        var dir = Path.GetDirectoryName(exePath)!;
        var v = Find(Path.Combine(dir, "sw-manifest.txt"), @"^version\s+(\S+)") ?? Find(Path.Combine(dir, "savagewind.log"), @"Savage Wind (\d\S*)");
        return new(exePath, v ?? "inconnue", v == null ? "canal inconnu" : v.Contains("nightly", StringComparison.OrdinalIgnoreCase) ? "Nightly" : "Stable", "?");
    }

    static string? Find(string file, string pattern)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var r = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            for (int i = 0; i < 20 && r.ReadLine() is { } line; i++) { var m = Regex.Match(line, pattern); if (m.Success) return m.Groups[1].Value; }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }
}

/// <summary>Owns the connection to the running game and runs the cheat loop on a background thread.</summary>
public sealed class GameSession : IDisposable
{
    public const string ProcessName = "savagewind";
    public const string GameTitle = "Savage Wind";

    public IReadOnlyList<Cheat> Cheats { get; }
    public ConnectionState State { get; private set; } = ConnectionState.NotRunning;
    public string StateText { get; private set; } = "Jeu non détecté";
    public GameVersionInfo? Version { get; private set; }
    public PerceptionState Perception { get; private set; }
    public event Action<string>? Log;

    /// <summary>Restricts the trainer to one process (several copies of the game open). 0 = the first one found.</summary>
    public int OnlyPid { get; init; }

    readonly object _lock = new();
    readonly Thread _thread;
    readonly ManualResetEventSlim _stop = new();
    readonly HashSet<string> _applied = new();
    readonly Dictionary<string, CheatState> _logged = new();
    ProcessMemory? _mem;
    Perception? _perception;
    DetectionHook? _detection;
    string _problem = "";
    DateTime _nextAttach, _nextLook;

    public GameSession(IEnumerable<Cheat> cheats)
    {
        Cheats = cheats.ToList();
        _thread = new Thread(Loop) { IsBackground = true, Name = "TrainerLoop" };
    }

    public void Start() => _thread.Start();
    void Emit(string s) => Log?.Invoke($"[{DateTime.Now:HH:mm:ss}] {s}");
    void SetState(ConnectionState s, string text) { State = s; StateText = text; }

    void Loop()
    {
        while (!_stop.IsSet)
        {
            try
            {
                if (_mem is { IsAlive: false }) Detach("Jeu fermé — reconnexion automatique au prochain lancement");
                if (_mem == null && DateTime.UtcNow >= _nextAttach) TryAttach();
                if (_mem != null) TickCheats();
            }
            catch (Exception ex) { Emit("Erreur : " + ex.Message); }
            _stop.Wait(_mem != null ? 100 : 1000);
        }
    }

    void TryAttach()
    {
        var all = Process.GetProcessesByName(ProcessName);
        try
        {
            var found = all.Where(x => OnlyPid == 0 || x.Id == OnlyPid).ToList();
            if (found.Count == 0) { SetState(ConnectionState.NotRunning, $"Jeu non détecté — lancez {GameTitle}"); return; }
            // With launch options (launch-flags.txt), savagewind.exe starts itself again and the first process only waits: the game
            // is the one that has loaded its code. None has while the start screen is shown.
            foreach (var p in found)
                if (GameModule(p) is { } module) { Attach(p, module); return; }
            SetState(ConnectionState.Attaching, $"{GameTitle} détecté — en attente du démarrage du jeu…");
        }
        finally { foreach (var x in all) x.Dispose(); }
    }

    static ProcessModule? GameModule(Process p)
    {
        try { return p.Modules.Cast<ProcessModule>().FirstOrDefault(x => GameLibrary.ModuleName.Equals(x.ModuleName, StringComparison.OrdinalIgnoreCase)); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }   // starting or closing
    }

    void Attach(Process p, ProcessModule module)
    {
        ProcessMemory? mem = null;
        try
        {
            SetState(ConnectionState.Attaching, $"Connexion au processus {p.Id}…");
            mem = new ProcessMemory(p);
            var v = GameVersionInfo.Detect(mem.ModulePath) ?? new(mem.ModulePath, "inconnue", "canal inconnu", "?");
            Emit($"{GameTitle} détecté — processus {p.Id} : {mem.ModulePath}");
            DetectionHook? hook = null; Perception? perception = null; string problem = "";
            try
            {
                var lib = new GameLibrary(mem, module);
                v = v with { GameVersion = lib.GameVersion };
                hook = DetectionHook.Prepare(mem, lib, Emit);
                perception = new Perception(mem, lib.GuestBase);
            }
            catch (NotSupportedException ex) { problem = ex.Message; }
            Emit($"Version : {GameTitle} {v.Version} ({v.Channel}), jeu {v.GameVersion}" + (problem == "" ? " — code de perception vérifié" : ""));
            if (problem != "") Emit("Triche indisponible avec cette version : " + problem);
            lock (_lock)
            {
                _mem = mem; _detection = hook; _perception = perception; _problem = problem; Version = v;
                _applied.Clear(); _logged.Clear();
                foreach (var c in Cheats) c.Reset();
            }
            SetState(ConnectionState.Connected, $"Connecté à {GameTitle} {v.Version}");
        }
        catch (Exception ex)
        {
            mem?.Dispose();
            Emit("Connexion impossible (nouvel essai dans quelques secondes) : " + ex.Message);
            SetState(ConnectionState.Error, "Connexion impossible : " + ex.Message);
            _nextAttach = DateTime.UtcNow.AddSeconds(5);
        }
    }

    void Detach(string why)
    {
        Emit(why);
        lock (_lock)
        {
            foreach (var c in Cheats) { c.Reset(); c.SetState(CheatState.Off, ""); }
            _applied.Clear(); _logged.Clear();
            _mem?.Dispose(); _mem = null; _detection = null; _perception = null; _problem = ""; Version = null; Perception = default;
        }
        SetState(ConnectionState.NotRunning, why);
    }

    CheatContext Ctx() => new() { Detection = _detection, Problem = _problem, Perception = Perception };

    void TickCheats()
    {
        lock (_lock)
        {
            if (_mem == null) return;
            if (DateTime.UtcNow >= _nextLook) { Perception = _perception?.Read() ?? default; _nextLook = DateTime.UtcNow.AddMilliseconds(300); }
            var ctx = Ctx();
            foreach (var c in Cheats)
            {
                if (c.Enabled)
                {
                    _applied.Add(c.Id);
                    try { c.Tick(ctx); } catch (Exception ex) { c.SetState(CheatState.Error, ex.Message); }
                    if (!_mem.IsAlive) return;      // the game closed meanwhile: not a failure of the cheat
                    if (!_logged.TryGetValue(c.Id, out var s) || s != c.State) { _logged[c.Id] = c.State; Emit($"{c.Name} : {c.Status}"); }
                }
                else if (!_applied.Contains(c.Id) || Restore(c, ctx)) c.SetState(CheatState.Off, "");
            }
        }
    }

    bool Restore(Cheat c, CheatContext ctx)
    {
        if (!c.Restore(ctx))
        {
            if (_logged.GetValueOrDefault(c.Id) != CheatState.Off) { _logged[c.Id] = CheatState.Off; Emit($"{c.Name} : désactivation non confirmée, nouveaux essais en cours"); }
            c.SetState(CheatState.Error, "Désactivation non confirmée, nouveaux essais en cours");
            return false;
        }
        _applied.Remove(c.Id); _logged.Remove(c.Id);
        if (ctx.Detection != null) Emit($"{c.Name} : désactivée, code d'origine du jeu rétabli et vérifié");
        return true;
    }

    public void Dispose()
    {
        _stop.Set();
        if (_thread.IsAlive) _thread.Join(3000);
        lock (_lock)
        {
            if (_mem is { IsAlive: true })
                foreach (var c in Cheats) if (_applied.Contains(c.Id)) try { Restore(c, Ctx()); } catch { }
            _mem?.Dispose(); _mem = null;
        }
    }
}
