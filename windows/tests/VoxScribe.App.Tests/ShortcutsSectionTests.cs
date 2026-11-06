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
}
