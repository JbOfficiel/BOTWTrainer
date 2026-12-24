namespace Trainer.Core.Cheats;

/// <summary>INDÉTECTABILITÉ TOTALE — see <see cref="Game.DetectionHook"/> for the mechanism. "Active" is only shown once the
/// creatures' own senses have been read in the game and none of them contains Link.</summary>
public sealed class NoEnemyDetection : Cheat
{
    public override string Id => "nodetection";
    public override string Name => "INDÉTECTABILITÉ TOTALE — NO ENEMY DETECTION";
    public override string Category => "Ennemis";
    public override string Description =>
        "Les ennemis et les animaux sauvages ne voient plus Link, ne l'entendent plus et ne sentent plus sa proximité. Ils gardent leurs animations et leurs rondes. " +
        "Les personnages amicaux, les montures, les animaux domestiques, les boss et les combats imposés (histoire, épreuves de force des sanctuaires) gardent leur comportement normal.";
    public override string Mechanism => "Filtre commun à tous les sens de l'IA : Link est ignoré quand l'observateur est un ennemi ou un animal sauvage";

    static readonly TimeSpan Forget = TimeSpan.FromSeconds(5), Idle = TimeSpan.FromSeconds(3);
    ulong _lastCalls;
    DateTime _lastActivity, _awareSince;

    public override void Reset() { _lastCalls = 0; _lastActivity = _awareSince = default; }

    public override void Tick(CheatContext c)
    {
        var d = c.Detection;
        if (d == null) { SetState(CheatState.Unsupported, "Triche non appliquée : " + c.Problem); return; }
        if (!d.IsInPlace)
        {
            if (!d.Enable()) { SetState(CheatState.Error, "Modification du jeu en mémoire impossible : triche non appliquée"); return; }
            Reset(); _lastActivity = DateTime.UtcNow;
        }
        var now = DateTime.UtcNow;
        ulong calls = d.Calls;
        if (calls != _lastCalls) { _lastCalls = calls; _lastActivity = now; }

        var p = c.Perception;
        string bosses = p.Untouched > 0 ? $" · {p.Untouched} boss ou adversaire(s) imposé(s) non concerné(s)" : "";
        if (p.Aware == 0) _awareSince = default;
        if (!p.Valid || now - _lastActivity > Idle)
            SetState(CheatState.Waiting, "En place, pas encore confirmée : l'IA du jeu est à l'arrêt (menu, pause ou chargement)");
        else if (p.Creatures == 0)
            SetState(CheatState.Waiting, "En place, en attente d'une créature à proximité pour confirmer l'effet" + bosses);
        else if (p.Aware > 0)
        {
            if (_awareSince == default) _awareSince = now;
            if (now - _awareSince > Forget) SetState(CheatState.Error, $"Non confirmée : {p.Aware} créature(s) sur {p.Creatures} perçoivent encore Link{bosses}");
            else SetState(CheatState.Waiting, $"Les créatures oublient Link…{bosses}");
        }
        else if (d.Hidden == 0)
            SetState(CheatState.Waiting, $"En place : créatures encore trop loin pour confirmer l'effet{bosses}");
        else
            SetState(CheatState.Active, $"Confirmée : {p.Creatures} ennemi(s) ou animal(aux) actif(s), aucun ne perçoit Link{bosses}");
    }

    public override bool Restore(CheatContext c) => c.Detection?.Disable() ?? true;
}
