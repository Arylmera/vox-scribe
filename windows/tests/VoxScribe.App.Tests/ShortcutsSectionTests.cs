using System.IO;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Shouldly;
using VoxScribe.App.Controls;
using VoxScribe.App.Views.Settings;
using VoxScribe.Core;

namespace VoxScribe.AppTests;

public sealed class ShortcutsSectionTests
{
    [AvaloniaFact]
    public void The_voice_chat_toggle_saves_and_says_how_to_bind_the_key()
    {
        var settings = new AppSettings(Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.json"));
        var keys = Enum.GetValues<ShortcutSlot>().ToDictionary(s => s, _ => new TransportKey());
        var section = ShortcutsSection.Build(settings, settings.Update, keys, new TextBlock());

        var toggle = section.GetLogicalDescendants().OfType<CheckBox>().Single(b =>
            b.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "Mute voice chat while dictating"));
        toggle.IsChecked.ShouldBe(false);
        toggle.GetLogicalDescendants().OfType<TextBlock>().ShouldContain(t => t.Text!.Contains("Push to Mute"));

        toggle.IsChecked = true;

        settings.Data.MuteVoiceChat.ShouldBeTrue();
    }

    [AvaloniaFact]
    public void The_sounds_toggle_is_off_and_saves()
    {
        var settings = new AppSettings(Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.json"));
        var keys = Enum.GetValues<ShortcutSlot>().ToDictionary(s => s, _ => new TransportKey());
        var section = ShortcutsSection.Build(settings, settings.Update, keys, new TextBlock());

        var toggle = section.GetLogicalDescendants().OfType<CheckBox>().Single(b =>
            b.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "Play a sound when recording starts and stops"));
        toggle.IsChecked.ShouldBe(false);

        toggle.IsChecked = true;

        settings.Data.DictationSounds.ShouldBeTrue();
    }

    [AvaloniaFact]
    public void The_orca_chord_says_in_plain_words_which_chat_it_picks()
    {
        var settings = new AppSettings(Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.json"));
        var keys = Enum.GetValues<ShortcutSlot>().ToDictionary(s => s, _ => new TransportKey());
        var section = ShortcutsSection.Build(settings, settings.Update, keys, new TextBlock(),
            () => Task.FromResult("Target: vox-scribe · Orca chord"));
        var window = new Window { Content = section };
        window.Show();

        var texts = section.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        texts.ShouldContain(t => t != null && t.Contains("last Orca chat you wrote in") && t.Contains("workers are never picked"));
        texts.ShouldContain("Target: vox-scribe · Orca chord");
        window.Close();
    }

    [AvaloniaFact]
    public void The_volume_slider_follows_the_toggle_and_saves()
    {
        var settings = new AppSettings(Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.json"));
        var keys = Enum.GetValues<ShortcutSlot>().ToDictionary(s => s, _ => new TransportKey());
        var section = ShortcutsSection.Build(settings, settings.Update, keys, new TextBlock());

        var slider = section.GetLogicalDescendants().OfType<Slider>().Single();
        var toggle = section.GetLogicalDescendants().OfType<CheckBox>().Single(b =>
            b.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "Play a sound when recording starts and stops"));
        slider.Value.ShouldBe(50);
        slider.Minimum.ShouldBe(SettingsData.MinDictationSoundVolume);
        slider.Maximum.ShouldBe(SettingsData.MaxDictationSoundVolume);
        slider.IsEnabled.ShouldBeFalse();

        toggle.IsChecked = true;
        slider.IsEnabled.ShouldBeTrue();

        slider.Value = 80;
        settings.Data.DictationSoundVolume.ShouldBe(80);

        toggle.IsChecked = false;
        slider.IsEnabled.ShouldBeFalse();
    }
}
