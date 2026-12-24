using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BOTWTrainer.Services;
using Trainer.Core;
using Trainer.Core.Cheats;

namespace BOTWTrainer;

public partial class MainWindow : Window
{
    readonly AppSettings _settings = AppSettings.Load();
    GameSession _session;
    readonly ObservableCollection<CheatViewModel> _vms = new();
    HotkeyManager? _hotkeys;
    readonly DispatcherTimer _ui = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer _updTimer = new() { Interval = TimeSpan.FromMinutes(30) };
    readonly System.Collections.Concurrent.ConcurrentQueue<string> _logQueue = new();
    string? _rebinding;
    UpdateManifest? _pendingUpdate;
    GameVersionInfo? _installed;
    bool _loading = true;

    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = "v" + Updater.CurrentVersion.ToString(3);
        _session = CreateSession();
        CheatList.ItemsSource = _vms;

        if (!double.IsNaN(_settings.WindowLeft)) { WindowStartupLocation = WindowStartupLocation.Manual; Left = _settings.WindowLeft; Top = _settings.WindowTop; }
        if (!double.IsNaN(_settings.WindowWidth) && _settings.WindowWidth >= MinWidth) { Width = _settings.WindowWidth; Height = Math.Max(MinHeight, _settings.WindowHeight); }
        RestoreToggles.IsChecked = _settings.RestoreTogglesOnStart;
        AutoCheck.IsChecked = _settings.CheckUpdatesOnStart;
        ManifestUrl.Text = _settings.UpdateManifestUrl;
        RollbackButton.IsEnabled = Updater.HasPrevious;
        SettingsPath.Text = $"Préférences enregistrées automatiquement dans {AppSettings.Folder}";
        _loading = false;

        Loaded += OnLoaded;
        Closing += (_, _) => Shutdown();
        PreviewKeyDown += OnPreviewKeyDown;
        _ui.Tick += (_, _) => RefreshUi();
    }

    GameSession CreateSession()
    {
        var s = new GameSession(CheatCatalog.Create()) { OnlyPid = App.OnlyPid };
        s.Log += msg => { _logQueue.Enqueue(msg); TrainerLog.Write(msg); };
        _vms.Clear();
        foreach (var c in s.Cheats)
        {
            c.Enabled = _settings.RestoreTogglesOnStart && _settings.Enabled.GetValueOrDefault(c.Id);
            _vms.Add(new CheatViewModel(c, SaveToggles));
        }
        return s;
    }

    void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _hotkeys = new HotkeyManager(new WindowInteropHelper(this).Handle);
        _hotkeys.Pressed += OnHotkey;
        foreach (var (id, k) in CheatCatalog.DefaultKeys)
            if (!_settings.Hotkeys.ContainsKey(id)) _settings.Hotkeys[id] = new HotkeyBinding { Modifiers = k.mods, Key = k.vk };
        RegisterHotkeys();

        Log($"BOTWTrainer v{Updater.CurrentVersion.ToString(3)} démarré" + (App.PostUpdate ? " (après mise à jour)" : ""));
        if (App.UpdateFailed)
        {
            Log("La dernière mise à jour a échoué : la version d'origine a été restaurée automatiquement.");
            SkipVersion(_settings.PendingUpdateVersion);
            _settings.PendingUpdateVersion = ""; _settings.Save();
        }
        _installed = GameVersionInfo.Detect(_settings.LastGameExe);
        if (_installed != null) Log($"Installé : {GameSession.GameTitle} {_installed.Version} ({_installed.Channel}) — {_installed.ExePath}");
        _session.Start();
        _ui.Start();
        Updater.SignalHealthy(App.HealthEvent);
        if (App.RollbackNow && Updater.HasPrevious) RunSwap(Updater.PreviousExe, isRollback: true);
        else if (App.ApplyUpdateNow || (_settings.CheckUpdatesOnStart && !string.IsNullOrWhiteSpace(_settings.UpdateManifestUrl))) _ = ApplyUpdateUnattended();
        _updTimer.Tick += (_, _) => { if (_settings.CheckUpdatesOnStart && _pendingUpdate == null && !string.IsNullOrWhiteSpace(_settings.UpdateManifestUrl)) _ = CheckUpdates(false); };
        _updTimer.Start();
    }

    void RegisterHotkeys()
    {
        if (_hotkeys == null) return;
        var ids = _vms.Select(v => v.Id).ToHashSet();
        var failed = _hotkeys.RegisterAll(_settings.Hotkeys.Where(kv => ids.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value));
        foreach (var f in failed) Log($"Raccourci {HotkeyManager.Describe(_settings.Hotkeys[f])} indisponible (déjà utilisé par un autre programme)");
        foreach (var vm in _vms) vm.Hotkey = HotkeyManager.Describe(_settings.Hotkeys.GetValueOrDefault(vm.Id));
    }

    void OnHotkey(string id)
    {
        var vm = _vms.FirstOrDefault(v => v.Id == id);
        if (vm == null) return;
        vm.Enabled = !vm.Enabled;
        Log($"{vm.Name} : {(vm.Enabled ? "ON" : "OFF")} (raccourci)");
        (vm.Enabled ? System.Media.SystemSounds.Asterisk : System.Media.SystemSounds.Hand).Play();
    }

    void RefreshUi()
    {
        while (_logQueue.TryDequeue(out var line)) AppendLog(line);
        bool attached = _session.State is ConnectionState.Connected;
        foreach (var vm in _vms) vm.Refresh(attached);

        var c = _session.State switch
        {
            ConnectionState.Connected => Color.FromRgb(0x3F, 0xCF, 0x7A),
            ConnectionState.Attaching => Color.FromRgb(0xFF, 0xC9, 0x3C),
            ConnectionState.Error => Color.FromRgb(0xE5, 0x53, 0x4C),
            _ => Color.FromRgb(0x58, 0x70, 0x6E),
        };
        ConnDot.Fill = new SolidColorBrush(c); ConnGlow.Color = c; ConnText.Text = _session.StateText;

        var v = _session.Version;
        if (v != null && v.ExePath != _settings.LastGameExe) { _settings.LastGameExe = v.ExePath; _settings.Save(); }
        if (v != null) _installed = v;
        GameInfoText.Text = v != null ? $"Savage Wind {v.Version} · {v.Channel} · jeu {v.GameVersion}"
            : _installed != null ? $"Version installée : Savage Wind {_installed.Version} · {_installed.Channel} · détection automatique"
            : "Détection automatique de savagewind.exe";
        SupportText.Text = v != null ? v.ExePath : "";
        var p = _session.Perception;
        ModeText.Text = !attached || !p.Valid ? "—" : p.Creatures + p.Untouched == 0 ? "Aucun" : $"{p.Creatures + p.Untouched} · {p.Aware} voi{(p.Aware > 1 ? "en" : "")}t Link";
    }

    // ------------------------------------------------------------------ actions
    void SaveToggles()
    {
        foreach (var vm in _vms) _settings.Enabled[vm.Id] = vm.Enabled;
        _settings.Save();
    }

    void Setting_Changed(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.RestoreTogglesOnStart = RestoreToggles.IsChecked == true;
        _settings.CheckUpdatesOnStart = AutoCheck.IsChecked == true;
        _settings.UpdateManifestUrl = ManifestUrl.Text.Trim();
        _settings.Save();
    }

    // ------------------------------------------------------------------ hotkey rebinding
    void Hotkey_Click(object s, RoutedEventArgs e)
    {
        _rebinding = (string)((FrameworkElement)s).Tag;
        _hotkeys?.UnregisterAll();
        foreach (var v in _vms.Where(v => v.Id == _rebinding)) v.Hotkey = "appuyez…";
        Focus();
    }

    void OnPreviewKeyDown(object s, KeyEventArgs e)
    {
        if (_rebinding == null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
        e.Handled = true;
        var b = new HotkeyBinding();
        if (key != Key.Escape)
        {
            b.Key = (uint)KeyInterop.VirtualKeyFromKey(key);
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) b.Modifiers |= 2;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) b.Modifiers |= 1;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) b.Modifiers |= 4;
        }
        _settings.Hotkeys[_rebinding] = b;
        Log($"Raccourci : {HotkeyManager.Describe(b)}");
        _rebinding = null;
        _settings.Save();
        RegisterHotkeys();
    }

    // ------------------------------------------------------------------ updates
    void CheckUpdate_Click(object s, RoutedEventArgs e) { Setting_Changed(s, e); _ = CheckUpdates(true); }

    async Task CheckUpdates(bool verbose)
    {
        try
        {
            var m = await Updater.CheckAsync(_settings.UpdateManifestUrl);
            if (m == null) { if (verbose) Log($"Le trainer est à jour (v{Updater.CurrentVersion.ToString(3)})."); return; }
            _pendingUpdate = m;
            UpdateTitle.Text = $"Mise à jour disponible : v{m.Version} (actuelle v{Updater.CurrentVersion.ToString(3)}) — signature vérifiée";
            UpdateNotes.Text = m.Notes;
            UpdateBanner.Visibility = Visibility.Visible;
            Log($"Mise à jour v{m.Version} disponible (manifeste signé valide).");
        }
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { if (verbose) Log("Vérification des mises à jour : aucune version publiée sur le canal pour l'instant."); }
        catch (Exception ex) { if (verbose) Log("Vérification des mises à jour : " + ex.Message); }
    }

    void SkipVersion(string v)
    {
        if (string.IsNullOrWhiteSpace(v)) return;
        if (!_settings.SkippedUpdateVersions.Contains(v)) _settings.SkippedUpdateVersions.Add(v);
        _settings.Save();
        Log($"La v{v} ne sera plus installée automatiquement (bouton « Vérifier » pour la proposer à nouveau).");
    }

    async Task ApplyUpdateUnattended()
    {
        await CheckUpdates(true);
        if (_pendingUpdate == null) return;
        if (_settings.SkippedUpdateVersions.Contains(_pendingUpdate.Version)) { Log($"Mise à jour automatique : v{_pendingUpdate.Version} ignorée (elle a échoué ou a été annulée sur ce PC)."); return; }
        InstallUpdate_Click(this, new RoutedEventArgs());
    }

    async void InstallUpdate_Click(object s, RoutedEventArgs e)
    {
        if (_pendingUpdate == null) return;
        InstallUpdateButton.IsEnabled = false;
        try
        {
            var progress = new Progress<double>(p => InstallUpdateButton.Content = $"{p:P0}");
            var file = await Updater.DownloadAsync(_pendingUpdate, progress);
            Log($"Téléchargement vérifié (taille + SHA-256 + signature) : {file}");
            RunSwap(file, isRollback: false);
        }
        catch (Exception ex) { Log("Mise à jour annulée : " + ex.Message); }
        finally { InstallUpdateButton.IsEnabled = true; InstallUpdateButton.Content = "Installer"; }
    }

    void Rollback_Click(object s, RoutedEventArgs e)
    {
        if (!Updater.HasPrevious) { Log("Aucune version précédente disponible."); return; }
        if (MessageBox.Show("Revenir à la version précédente du trainer ?", "BOTWTrainer", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        RunSwap(Updater.PreviousExe, isRollback: true);
    }

    async void RunSwap(string exe, bool isRollback)
    {
        _ui.Stop();
        _session.Dispose();          // puts the game's own code back
        _hotkeys?.UnregisterAll();
        bool ok;
        Log(isRollback ? "Retour à la version précédente…" : "Installation de la mise à jour…");
        var target = isRollback ? Updater.CurrentVersion.ToString(3) : _pendingUpdate?.Version ?? "";
        if (isRollback) SkipVersion(target);                       // the version we leave must not come back by itself
        else { _settings.PendingUpdateVersion = target; _settings.Save(); }
        try { ok = await Task.Run(() => Updater.StartInstaller(exe, Log)); }
        catch (Exception ex) { Log("Échec de l'installation : " + ex.Message); ok = false; }
        if (ok) { _settings.Save(); Application.Current.Shutdown(); return; }
        if (!isRollback) { _settings.PendingUpdateVersion = ""; SkipVersion(target); }
        _session = CreateSession();
        RegisterHotkeys();
        _session.Start();
        _ui.Start();
        RollbackButton.IsEnabled = Updater.HasPrevious;
    }

    // ------------------------------------------------------------------ log / window
    void Log(string msg) { var line = $"[{DateTime.Now:HH:mm:ss}] {msg}"; _logQueue.Enqueue(line); TrainerLog.Write(line); }

    void AppendLog(string line)
    {
        LogBox.AppendText(line + Environment.NewLine);
        if (LogBox.LineCount > 2000) LogBox.Text = string.Join(Environment.NewLine, LogBox.Text.Split(Environment.NewLine).TakeLast(1000));
        LogBox.ScrollToEnd();
    }

    void Shutdown()
    {
        if (WindowState == WindowState.Normal) { _settings.WindowLeft = Left; _settings.WindowTop = Top; _settings.WindowWidth = Width; _settings.WindowHeight = Height; }
        SaveToggles();
        _ui.Stop();
        _session.Dispose();   // puts the game's own code back
        _hotkeys?.Dispose();
    }

    void Minimize_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Close_Click(object s, RoutedEventArgs e) => Close();
}
