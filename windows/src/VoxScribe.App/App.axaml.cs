using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using VoxScribe.App.Design;
using VoxScribe.App.Views;
using VoxScribe.Core;
using VoxScribe.Speech;

namespace VoxScribe.App;

/// <summary>The application.</summary>
public partial class App : Application
{
    /// <summary>Above the keyboard hook's 2 s join, which teardown can legitimately wait out.</summary>
    private static readonly TimeSpan TearDownLimit = TimeSpan.FromSeconds(3);

    private Composition? _composition;
    private MainWindow? _main;

    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _composition = Composition.Create();

            // The theme follows three inputs: the saved theme, the saved variant, and Windows'
            // light/dark mode. Apply is a no-op when nothing changed, so a settings save that
            // touches something else (a chord, an endpoint) does not rebuild any window.
            var settings = _composition.Settings;
            void ApplyTheme() => Themes.Apply(
                settings.Data.Theme, settings.Data.AccentVariant, ActualThemeVariant == ThemeVariant.Dark);
            ApplyTheme();
            ActualThemeVariantChanged += (_, _) => ApplyTheme();
            settings.Changed += (_, _) => Dispatcher.UIThread.Post(ApplyTheme);

            _main = new MainWindow(_composition);

            // The lifetime shows whatever MainWindow is set to. Started from the login entry
            // (--tray) we leave it unset: the app lives in the tray, the hotkey works, and
            // the window appears the first time it is asked for.
            if (!desktop.Args?.Contains("--tray", StringComparer.OrdinalIgnoreCase) ?? true)
            {
                desktop.MainWindow = _main;
            }

            // The dictation indicator (pill or mascot) manages its own visibility from the engine
            // state and the settings; it only needs to exist. Never becomes MainWindow — it must
            // never own focus.
            if (_composition.Engine is not null)
            {
                _ = new HudWindow(_composition.Engine, settings, ShowMain, () =>
                {
                    ShowMain();
                    _main?.ShowSettings(SettingsTab.Appearance);
                });
            }

            if (!settings.WasRead) RecoverSettings(settings);
            RecoverLists(_composition.Dictionary, _composition.Transcripts, settings.WasRead);

            // The pill only shows while dictating, so a read-aloud failure also lands on the
            // tray tooltip, where it stays until the next one. Raised off the UI thread.
            if (_composition.ReadAloud is { } readAloud && TrayIcon.GetIcons(this) is [var tray, ..])
            {
                readAloud.Failed += (_, message) =>
                    Dispatcher.UIThread.Post(() => tray.ToolTipText = $"Vox-Scribe — {message}");
            }

            // Conversation mode shows what a reply holds but must not say. Raised off the UI thread.
            if (_composition.ReadAloud is { } turns)
            {
                var panel = new TurnPanelWindow();
                if (_composition.Engine is { } engine) panel.Clicked += (_, _) => _ = engine.ShowCommandWindowAsync();
                turns.Panel += (_, blocks) => Dispatcher.UIThread.Post(() => panel.Present(blocks));
            }

            // The tick follows the setting, however it was changed: tray, Settings or the band.
            if (TrayIcon.GetIcons(this) is [var trayIcon, ..]
                && trayIcon.Menu?.Items.OfType<NativeMenuItem>().FirstOrDefault(i => i.ToggleType == NativeMenuItemToggleType.CheckBox) is { } conversation)
            {
                conversation.IsChecked = settings.Data.Conversation;
                settings.Changed += (_, _) => Dispatcher.UIThread.Post(() => conversation.IsChecked = settings.Data.Conversation);
            }

            if (settings.Data.CheckUpdatesAtStartup) _ = OfferUpdateAsync();

            // Closing the window leaves VoxScribe running in the tray — the hotkey still works,
            // which is the whole point of a dictation app. Quit is explicit, from the tray
            // menu or the app menu.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // Disposing tears down the keyboard hook and releases the audio device. Leaving
            // a low-level hook installed after exit is the kind of thing that makes a
            // machine feel broken until it is rebooted.
            // Both events: Shutdown() raises only Exit, so tray Quit, Restart and the updater
            // never see ShutdownRequested, and a logoff the tray guard vetoes never sees Exit.
            desktop.ShutdownRequested += (_, _) => TearDown();
            desktop.Exit += (_, _) => TearDown();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void TearDown()
    {
        var composition = _composition;
        _composition = null;
        if (composition is not null) DisposeWithin(composition, TearDownLimit, Program.LogNotice);
    }

    /// <summary>
    /// Disposes off the UI thread and gives up at <paramref name="limit"/>, so nothing in the
    /// teardown can hang an exit or turn it into a crash. A failure is reported, not thrown.
    /// </summary>
    internal static void DisposeWithin(IAsyncDisposable target, TimeSpan limit, Action<string> report)
    {
        try
        {
            if (!Task.Run(() => target.DisposeAsync().AsTask()).Wait(limit))
                report($"Shutdown gave up on teardown after {limit.TotalSeconds} s");
        }
        catch (AggregateException e)
        {
            report($"Shutdown teardown failed — {e.InnerException?.Message}");
        }
    }

    private void OnTrayShow(object? sender, EventArgs e) => ShowMain();

    /// <summary>
    /// The start-up check: a newer release goes on the tray tooltip and the tray menu, which
    /// opens Settings → GENERAL. Nothing is downloaded; offline simply means no offer.
    /// </summary>
    private async Task OfferUpdateAsync()
    {
        UpdateInfo? update;
        try
        {
            update = await Updates.CheckAsync();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            return;
        }

        if (update is null || TrayIcon.GetIcons(this) is not [var tray, ..]) return;

        var version = update.Version.ToString(3);
        tray.ToolTipText = $"Vox-Scribe — version {version} is available";
        var item = new NativeMenuItem($"Update to {version}…");
        item.Click += (_, _) =>
        {
            ShowMain();
            _main?.ShowSettings(SettingsTab.General);
        };
        tray.Menu?.Items.Insert(0, item);
        tray.Menu?.Items.Insert(1, new NativeMenuItemSeparator());
    }

    /// <summary>
    /// Reads a settings file that was held at launch as soon as it is free, and says so on the tray.
    /// On the UI thread, where the pages save: no change built on the defaults can slip in between.
    /// </summary>
    private void RecoverSettings(AppSettings settings)
    {
        var tray = TrayIcon.GetIcons(this)?.FirstOrDefault();
        if (tray is not null) tray.ToolTipText = "Vox-Scribe — your settings could not be read, the defaults are in use";

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            settings.Recover();
            if (!settings.WasRead) return;
            timer.Stop();
        };
        settings.ReadFromFile += Back;
        timer.Start();

        // Once: a hand edit taken in later raises the same event.
        void Back(object? sender, EventArgs e)
        {
            settings.ReadFromFile -= Back;
            Dispatcher.UIThread.Post(() =>
            {
                // The speech engine is chosen at launch.
                if (tray is not null) tray.ToolTipText = "Vox-Scribe — your settings are back, restart to use all of them";
            });
        }
    }

    /// <summary>The same for the dictionary and the history, which come back without a restart.</summary>
    private void RecoverLists(DictionaryFile dictionary, TranscriptStore transcripts, bool say)
    {
        if (dictionary.WasRead && transcripts.WasRead) return;

        // Settings that could not be read are the worse news, and have the tooltip already.
        var tray = say ? TrayIcon.GetIcons(this)?.FirstOrDefault() : null;
        var usual = tray?.ToolTipText;
        const string held = "Vox-Scribe — your dictionary or history could not be read yet, another program holds it";
        if (tray is not null) tray.ToolTipText = held;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            dictionary.Recover();
            transcripts.Recover();
            if (!dictionary.WasRead || !transcripts.WasRead) return;
            timer.Stop();
            if (tray?.ToolTipText == held) tray.ToolTipText = usual;
        };
        timer.Start();
    }

    private void OnTraySettings(object? sender, EventArgs e)
    {
        ShowMain();
        _main?.ShowPage(AppPage.Settings);
    }

    /// <summary>
    /// Shows or hides the mascot. With none chosen yet, opens Settings → Appearance, where one
    /// is picked.
    /// </summary>
    private void OnTrayMascot(object? sender, EventArgs e)
    {
        if (_composition?.Settings is not { } settings) return;

        if (settings.Data.Mascot is null)
        {
            ShowMain();
            _main?.ShowSettings(SettingsTab.Appearance);
            return;
        }

        SaveFromTray(settings, settings.Data with { MascotHidden = !settings.Data.MascotHidden });
    }

    /// <summary>
    /// Quits and relaunches, so a freshly downloaded model is picked up. The new copy
    /// is started first with <c>--restarted</c>, which lets it wait for the single-instance
    /// mutex this process still holds while tearing down.
    /// </summary>
    public void Restart()
    {
        if (Environment.ProcessPath is { } exe)
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(exe, "--restarted"));
        }

        OnTrayQuit(this, EventArgs.Empty);
    }

    private void OnTrayConversation(object? sender, EventArgs e)
    {
        if (_composition?.Settings is { } settings) SaveFromTray(settings, settings.Data with { Conversation = !settings.Data.Conversation });
    }

    /// <summary>Without an engine there is no pill to say that a save was refused: the tooltip does.</summary>
    private void SaveFromTray(AppSettings settings, SettingsData data)
    {
        if (Composition.SaveSetting(settings, _composition?.Engine, data) || _composition?.Engine is not null) return;
        if (TrayIcon.GetIcons(this) is [var tray, ..]) tray.ToolTipText = $"Vox-Scribe — setting not saved: {settings.Refusal}";
    }

    private void OnTrayAlert(object? sender, EventArgs e) => _ = _composition?.ReadAloud?.AlertAsync();

    private void OnTrayQuit(object? sender, EventArgs e) => Quit();

    /// <summary>Exits for real, past the hide-to-tray guard.</summary>
    public void Quit()
    {
        // Lift the hide-to-tray guard first, or Shutdown's window close gets cancelled
        // and the quit silently does nothing.
        if (_main is not null) _main.ExitAllowed = true;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }

    private void ShowMain()
    {
        if (_main is null) return;

        _main.Show();
        _main.WindowState = WindowState.Normal;
        _main.Activate();
    }
}
