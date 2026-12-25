using VoxScribe.Core;
using VoxScribe.Testing;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>What the cleanup guard lets through once a filler, a number or a change of mind is involved.</summary>
public sealed class SpokenTextTests
{
    [Theory]
    [InlineData("euh donc bah on se voit jeudi", "On se voit jeudi.")]
    [InlineData("um so uh the build passes", "The build passes.")]
    [InlineData("vingt cinq pour cent", "25 %")]
    [InlineData("le budget est de vingt cinq mille euros", "Le budget est de 25 000 €.")]
    [InlineData("rendez vous à quatorze heures trente", "Rendez-vous à 14h30.")]
    [InlineData("il en reste quatre-vingt-dix-sept", "Il en reste 97.")]
    [InlineData("en mille neuf cent quatre vingt quatre", "En 1984.")]
    [InlineData("it costs two hundred and fifty dollars", "It costs $250.")]
    [InlineData("twenty five percent of users", "25% of users.")]
    [InlineData("on est en vingt vingt six", "On est en 2026.")]
    [InlineData("le premier et le troisième", "Le 1er et le 3e.")]
    [InlineData("on se voit mardi non plutôt jeudi", "On se voit jeudi.")]
    [InlineData("Let's meet at 3, actually, make it 4", "Let's meet at 4.")]
    [InlineData("Thursday, no actually Wednesday", "Wednesday.")]
    [InlineData("à quatorze heures, non, quinze heures", "À 15 h.")]
    public void A_good_repair_is_taken(string spoken, string repaired) =>
        TextCleaner.Vet(spoken, repaired).ShouldBe(repaired);

    [Theory]
    [InlineData("le budget est de vingt cinq mille euros", "Le budget est de 52 000 €.")]
    [InlineData("on se voit jeudi avec toute l'équipe", "On se voit jeudi 12 avec toute l'équipe.")]
    [InlineData("le code de la porte est 4821 9932 pour ce soir", "Le code de la porte est 4821 pour ce soir.")]
    [InlineData("on se voit à 14 heures avec toute l'équipe", "On se voit à 15 heures avec toute l'équipe.")]
    public void A_wrong_number_is_refused(string spoken, string wrong) =>
        TextCleaner.Vet(spoken, wrong).ShouldBeNull();

    [Theory]
    // An invented word: a change of mind only ever removes.
    [InlineData("on se voit mardi non plutôt jeudi", "On se voit vendredi.")]
    [InlineData("on se voit mardi non plutôt jeudi", "On déjeune jeudi.")]
    // The abandoned version kept instead of the final one.
    [InlineData("on se voit mardi non plutôt jeudi", "On se voit mardi.")]
    // No change of mind was spoken, so nothing may go missing.
    [InlineData("on se voit mardi pour relire le contrat et signer jeudi", "On se voit jeudi.")]
    // One "non" does not license dropping a whole paragraph.
    [InlineData("il faut relancer le build puis vérifier les tests unitaires du moteur et prévenir toute "
        + "l'équipe avant midi non plutôt avant onze heures parce que la réunion commence tôt jeudi",
        "La réunion commence tôt jeudi.")]
    public void A_change_of_mind_does_not_license_anything_else(string spoken, string wrong) =>
        TextCleaner.Vet(spoken, wrong).ShouldBeNull();

    [Theory]
    // Both came out of the real model: a question answered, and a meaning turned round.
    [InlineData("est-ce que tu peux ajouter un test pour ce cas", "Oui, je peux ajouter un test pour ce cas.")]
    [InlineData("non je pense que c'est une mauvaise idée", "Non, je pense que ce n'est pas une mauvaise idée.")]
    [InlineData("ce fichier ne doit pas être modifié avant la release", "Ce fichier doit être modifié avant la release.")]
    public void A_repair_that_answers_or_flips_the_meaning_is_refused(string spoken, string wrong) =>
        TextCleaner.Vet(spoken, wrong).ShouldBeNull();

    [Fact]
    public void A_numbered_list_is_layout_not_numbers() =>
        TextCleaner.Vet("d'abord installer les dépendances ensuite lancer le serveur",
            "1. Installer les dépendances\n2. Lancer le serveur").ShouldNotBeNull();
}

/// <summary>Automatic cleanup: a fixed rule decides which raw dictations are worth a model call.</summary>
public sealed class AutoCleanupTests
{
    [Theory]
    [InlineData("euh on se voit jeudi")]
    [InlineData("um the build passes")]
    [InlineData("on se voit mardi non plutôt jeudi")]
    [InlineData("on se voit mardi, non, jeudi")]
    [InlineData("la réunion, enfin non, le point")]
    [InlineData("let's meet at 3, actually, make it 4")]
    [InlineData("send it to Bob, no wait, Alice")]
    [InlineData("le budget est de vingt cinq mille euros")]
    [InlineData("il en reste vingt et un")]
    [InlineData("dix pour cent des tests")]
    [InlineData("il faut il faut que que ça marche")]
    public void Worth_a_model_call(string spoken) => SpokenText.NeedsCleanup(spoken).ShouldBeTrue();

    [Theory]
    [InlineData("Le build passe, on peut publier.")]
    [InlineData("Non, je ne pense pas.")]
    [InlineData("I actually enjoyed the movie.")]
    [InlineData("Nous nous voyons jeudi, vous vous souvenez ?")]
    [InlineData("Il y a deux problèmes.")]
    [InlineData("En fait c'est plutôt simple.")]
    [InlineData("On passe à 25 % en 2026.")]
    public void Left_as_it_was_heard(string spoken) => SpokenText.NeedsCleanup(spoken).ShouldBeFalse();

    private static async Task<(string Typed, int Calls, bool Badge)> DictateAsync(
        string spoken, bool auto, bool incremental = false, bool endpoint = true)
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = new DictationEngine(
            FakeAudioCapture.Tone(1.0), hotkey, new FakeTranscriber(spoken), injector, () => [], new FakeClock())
        {
            AutoCleanup = auto,
            IncrementalInjection = incremental,
        };
        var calls = 0;
        var badge = false;
        if (endpoint)
        {
            engine.Cleanup = (_, _) =>
            {
                calls++;
                badge = engine.CleaningThisUtterance;
                return Task.FromResult(new CleanupOutcome("tidied", Succeeded: true));
            };
        }

        hotkey.Press();
        for (var i = 0; i < 300 && engine.State != DictationState.Recording; i++) await Task.Delay(1);
        for (var i = 0; i < 300 && engine.Level == 0; i++) await Task.Delay(1);
        hotkey.Release();
        for (var i = 0; i < 300 && engine.State != DictationState.Idle; i++) await Task.Delay(1);
        return (string.Concat(injector.Injected), calls, badge);
    }

    [Fact]
    public async Task A_messy_raw_dictation_is_tidied_and_the_badge_says_so() =>
        (await DictateAsync("euh on se voit jeudi", auto: true)).ShouldBe(("tidied", 1, true));

    [Fact]
    public async Task A_clean_one_never_reaches_the_model() =>
        (await DictateAsync("on se voit jeudi", auto: true)).ShouldBe(("on se voit jeudi", 0, false));

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]    // already typed phrase by phrase: too late to repair
    [InlineData(true, false, false)]
    public async Task Raw_stays_raw_when_off_incremental_or_without_an_endpoint(bool auto, bool incremental, bool endpoint) =>
        (await DictateAsync("euh on se voit jeudi", auto, incremental, endpoint)).ShouldBe(("euh on se voit jeudi", 0, false));
}
