using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Trainer.Core.Cheats;

namespace BOTWTrainer;

public sealed class CheatViewModel : INotifyPropertyChanged
{
    readonly Cheat _cheat;
    readonly Action _onChanged;

    public string Id => _cheat.Id;
    public string Name => _cheat.Name;
    public string Description => _cheat.Description;
    public string Mechanism => _cheat.Mechanism;
    public string CategoryHeader { get; }

    public CheatViewModel(Cheat cheat, Action onChanged)
    {
        _cheat = cheat; _onChanged = onChanged;
        CategoryHeader = cheat.Category.ToUpperInvariant();
    }

    public bool Enabled
    {
        get => _cheat.Enabled;
        set { if (_cheat.Enabled == value) return; _cheat.Enabled = value; OnPropertyChanged(); _onChanged(); }
    }

    string _hotkey = "—";
    public string Hotkey { get => _hotkey; set { _hotkey = value; OnPropertyChanged(); } }
    string _status = "";
    public string Status { get => _status; private set { if (_status != value) { _status = value; OnPropertyChanged(); } } }
    Brush _statusBrush = Dim;
    public Brush StatusBrush { get => _statusBrush; private set { if (_statusBrush != value) { _statusBrush = value; OnPropertyChanged(); } } }
    string _stateLabel = "INACTIVE";
    public string StateLabel { get => _stateLabel; private set { if (_stateLabel != value) { _stateLabel = value; OnPropertyChanged(); } } }

    static readonly Brush Ok = Frozen(0x3F, 0xCF, 0x7A), Warn = Frozen(0xD9, 0xBE, 0x6D), Err = Frozen(0xE5, 0x53, 0x4C), Dim = Frozen(0x58, 0x70, 0x6E);
    static Brush Frozen(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

    public void Refresh(bool attached)
    {
        if (_cheat.Enabled && !attached) { StateLabel = "EN ATTENTE"; StatusBrush = Warn; Status = "Le jeu n'est pas connecté"; return; }
        (StateLabel, StatusBrush) = _cheat.State switch
        {
            CheatState.Active => ("ACTIVE", Ok),
            CheatState.Unsupported => ("INDISPONIBLE", Err),
            CheatState.Error => ("ERREUR", Err),
            CheatState.Waiting => ("EN ATTENTE", Warn),
            _ => _cheat.Enabled ? ("EN ATTENTE", Warn) : ("INACTIVE", Dim),
        };
        Status = _cheat.Status;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void OnPropertyChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
