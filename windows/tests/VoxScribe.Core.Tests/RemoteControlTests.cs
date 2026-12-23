using System.Collections.Concurrent;
using VoxScribe.Core;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

public sealed class RemoteControlTests
{
    [Theory]
    [InlineData("--dictate", RemoteAction.Dictate)]
    [InlineData("--CANCEL", RemoteAction.Cancel)]
    [InlineData("--tray", null)]
    [InlineData("dictate", null)]
    [InlineData("--0", null)]
    public void Only_the_documented_arguments_are_actions(string arg, RemoteAction? expected) =>
        RemoteControl.Parse(["--tray", arg]).ShouldBe(expected);

    [Fact]
    public void Every_message_reaches_the_running_copy_in_order()
    {
        var pipe = $"VoxScribe.Test.{Guid.NewGuid():N}";
        using var heard = new BlockingCollection<RemoteAction>();
        using (new RemoteControl(heard.Add, pipe))
        {
            foreach (var action in new[] { RemoteAction.Dictate, RemoteAction.Stop })
            {
                RemoteControl.Send(action, pipe).ShouldBeTrue();
                heard.TryTake(out var got, TimeSpan.FromSeconds(5)).ShouldBeTrue();
                got.ShouldBe(action);
            }
        }
    }

    [Fact]
    public void Without_a_running_copy_it_says_so() =>
        RemoteControl.Send(RemoteAction.Dictate, $"VoxScribe.Test.{Guid.NewGuid():N}").ShouldBeFalse();
}
