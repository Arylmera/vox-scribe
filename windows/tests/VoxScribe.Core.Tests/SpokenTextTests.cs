using VoxScribe.Core;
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
