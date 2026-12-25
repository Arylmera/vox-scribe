using VoxScribe.Core;

namespace VoxScribe.App;

/// <summary>Carries the saved settings to the running engine.</summary>
internal static class EngineSettings
{
    /// <summary>Applies every setting the engine takes. Run at start and after each save, so nothing needs a restart.</summary>
    /// <param name="engine">The running engine.</param>
    /// <param name="settings">Read now, and again at each cleanup for the window's tone.</param>
    /// <param name="reportFailure">Told why a cleanup was skipped.</param>
    public static void Apply(DictationEngine engine, AppSettings settings, Action<string> reportFailure)
    {
        var data = settings.Data;
        engine.ToggleMode = data.PushToTalkToggle;
        engine.AutoStopSilenceSeconds = data.AutoStopSilenceSeconds;
        engine.IncrementalInjection = data.IncrementalInjection;
        engine.SpokenPunctuation = data.SpokenPunctuation;
        engine.AnchorFocus = data.AnchorFocus;
        engine.SmartJoin = data.SmartJoin;
        engine.AutoCleanup = data.AutoCleanup;
        engine.CommandWindowTitle = data.CommandWindowTitle;

        // Built again on every change: the cleaner and the editor hold nothing but their
        // endpoint, so swapping them live is free.
        if (data.CleanupEndpoint is not { Length: > 0 } endpoint)
        {
            engine.Cleanup = null;
            engine.WarmCleanup = null;
            engine.Edit = null;
            return;
        }

        string? Tone() => AppTones.For(settings.Data.Tones, engine.WindowTitle);

        var cleaner = new TextCleaner(endpoint, data.CleanupModel, data.CleanupApiKey, reportFailure);
        engine.Cleanup = (text, cancellationToken) => cleaner.TryCleanAsync(text, Tone(), cancellationToken);
        engine.WarmCleanup = () => _ = cleaner.WarmAsync(Tone());
        engine.Edit = new TextEditor(
            endpoint, data.EditModel is { Length: > 0 } editModel ? editModel : data.CleanupModel, data.CleanupApiKey).EditAsync;
    }
}
