using VoxScribe.Core;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

public sealed class CorrectionProposalsTests
{
    [Theory]
    [InlineData("j'utilise cloud code tous les jours", "j'utilise Claude Code tous les jours", "cloud>Claude")]
    [InlineData("ouvre get hub maintenant", "ouvre GitHub maintenant", "get hub>GitHub")]
    [InlineData("le terra form et le cube cuttle.", "le Terraform et le kubectl.", "terra form>Terraform|cube cuttle>kubectl")]
    [InlineData("passe en dotnet, vite", "passe en .NET, vite", "dotnet>.NET")]
    [InlineData("ajoute force.", "ajoute --force.", "force>--force")]
    [InlineData("bonjour paul", "Bonjour, Paul !", "")]
    [InlineData("bonjour paul", "bonjour cher paul", "")]
    [InlineData("bonjour cher paul", "bonjour paul", "")]
    [InlineData("un deux trois quatre cinq", "a b c d e", "")]
    [InlineData("", "tout neuf", "")]
    public void A_replaced_run_becomes_a_rule(string before, string after, string expected) =>
        string.Join('|', CorrectionProposals.From(before, after).Select(r => $"{r.Hear}>{r.Write}")).ShouldBe(expected);

    [Fact]
    public void One_fix_in_a_very_long_text_is_still_found()
    {
        var filler = string.Join(' ', Enumerable.Range(0, 20_000).Select(i => $"mot{i}"));
        CorrectionProposals.From($"{filler} cloud {filler}", $"{filler} Claude {filler}").ShouldBe([("cloud", "Claude")]);
    }
}
