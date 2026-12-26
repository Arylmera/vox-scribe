using Avalonia.Controls;
using VoxScribe.App.Design;
using VoxScribe.Core;

namespace VoxScribe.App.Views.Settings;

/// <summary>The tidy-up model the second shortcut sends its transcript through.</summary>
internal static class CleanupSection
{
    /// <summary>Builds the section.</summary>
    public static Control Build(AppSettings settings, Action<SettingsData> save)
    {
        var endpoint = Panels.AddressField("http://192.168.1.100:4000/v1  (empty = type it as transcribed)",
            settings.Data.CleanupEndpoint,
            v => save(settings.Data with { CleanupEndpoint = v }));
        var model = Panels.Field("Alias the gateway routes on",
            settings.Data.CleanupModel,
            v => save(settings.Data with { CleanupModel = v ?? "local-light" }));
        var apiKey = Panels.Field("API key (empty = unauthenticated)",
            settings.Data.CleanupApiKey,
            v => save(settings.Data with { CleanupApiKey = v }));
        apiKey.PasswordChar = '•';
        var editModel = Panels.Field("Empty = the cleanup model",
            settings.Data.EditModel,
            v => save(settings.Data with { EditModel = v }));

        return Panels.Section("CLEANUP", new StackPanel
        {
            Spacing = Tokens.Space.Snug,
            Children =
            {
                Panels.Note("Sends the transcript to a small language model to fix "
                   + "punctuation, capitalisation and filler words before it is typed. "
                   + "An unreachable model types the raw text."),
                Panels.Labelled("ENDPOINT", endpoint),
                Panels.Labelled("MODEL", model),
                Panels.Labelled("EDIT MODEL", editModel),
                Panels.Labelled("API KEY", apiKey),
                Panels.Toggle("Clean up raw dictations when they need it", settings.Data.AutoCleanup,
                    v => save(settings.Data with { AutoCleanup = v }),
                    "A fixed rule looks for “euh”, a repeated word, “mardi, non, plutôt jeudi” or a "
                    + "number in words. Only then does the raw shortcut call the model; everything else "
                    + "is typed as heard, with no wait. While each phrase is typed as you speak it, only the "
                    + "phrase that needs it waits, until 3 seconds after you said it at most."),
                Panels.Labelled("STYLE PER WINDOW", new StackPanel
                {
                    Spacing = Tokens.Space.Snug,
                    Children =
                    {
                        Panels.Note("When the window's title contains the word, the cleanup follows the "
                            + "style: “no capitals, no final full stop” for a chat, for example. It changes "
                            + "punctuation and layout, not your words. The title stays on this PC."),
                        PairList.Build(
                            () => [.. (settings.Data.Tones ?? []).Select(t => (t.TitleContains, t.Tone))],
                            pairs => save(settings.Data with { Tones = [.. pairs.Select(p => new AppTone(p.Key, p.Value))] }),
                            "Word in the window title", "Style to follow", multiline: false),
                    },
                }),
                ConnectionTester.Build(() => (
                    settings.Data.CleanupEndpoint,
                    settings.Data.CleanupModel,
                    settings.Data.CleanupApiKey), "cleanup is off"),
                Panels.Toggle("Read Claude Code replies aloud on /parle and /say", settings.Data.ReadAloudEnabled,
                    v => save(settings.Data with { ReadAloud = v }),
                    "/parle in French, /say in English. Rewritten for speech by the oral model on this "
                    + "endpoint, spoken by its tts model. Push-to-talk or Escape stops it."),
                Panels.Note("To add /parle and /say to Claude Code, run these two commands in it:\n"
                    + "/plugin marketplace add Arylmera/vox-scribe\n"
                    +"/plugin install voxscribe@vox-scribe"),
                Panels.Note("Cleaning runs while you speak, one sentence behind you, and the pill shows it. "
                   + "To see the clean sentences arrive in the window itself, choose \"As you speak\" in "
                   + "Typing. Changes apply immediately."),
            },
        });
    }
}
