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
    [InlineData("rendez vous à quatorze heures devant la gare", "Rendez-vous à 14h00 devant la gare.")]
    [InlineData("rendez vous à quatorze heures devant la gare", "Rendez-vous à 14 h 00 devant la gare.")]
    [InlineData("the call is at three pm on monday", "The call is at 3:00 PM on Monday.")]
    [InlineData("c'est pas c'est pas grave on verra demain", "C'est pas grave, on verra demain.")]
    [InlineData("i don't i don't think this works", "I don't think this works.")]
    [InlineData("personne n'a validé le contrat", "Personne n'a validé le contrat.")]
    [InlineData("euh la personne n'est pas encore là", "La personne n'est pas encore là.")]
    [InlineData("la version trois point zéro est sortie", "La version 3.0 est sortie.")]
    [InlineData("it costs three point five dollars", "It costs $3.50.")]
    [InlineData("installe la version un point dix", "Installe la version 1.10.")]
    [InlineData("le mur fait trois mètres virgule cinq", "Le mur fait 3,5 mètres.")]
    [InlineData("la table fait deux mètres vingt", "La table fait 2,20 m.")]
    [InlineData("ça coûte trois euros cinquante", "Ça coûte 3,50 €.")]
    [InlineData("il y a huit dix personnes dans la salle", "Il y a 8 - 10 personnes dans la salle.")]
    [InlineData("ça coûte trois euros cinquante plus la livraison", "Ça coûte 3,50 € plus la livraison.")]
    [InlineData("le train part à huit heures moins dix du matin", "Le train part à 7h50 du matin.")]
    [InlineData("il me faut deux trois jours pour finir le rapport", "Il me faut 2-3 jours pour finir le rapport.")]
    [InlineData("ça coûte trois euros cinquante le kilo", "Ça coûte 3,50 € le kilo.")]
    [InlineData("dix moins cinq égale cinq", "10 - 5 égale 5.")]
    [InlineData("je t'avais envoyé le contrat hier matin", "Je t'avais envoyé le contrat hier matin.")]
    [InlineData("non pas besoin de relancer le serveur ce soir", "Non, pas besoin de relancer le serveur ce soir.")]
    [InlineData("il a trente sept degrés deux ce matin", "Il a 37,2 degrés ce matin.")]
    [InlineData("installe la version deux un sur le serveur", "Installe la version 2.1 sur le serveur.")]
    [InlineData("installe la version deux un dix neuf sur le serveur", "Installe la version 2.1.19 sur le serveur.")]
    [InlineData("le train part à huit heures moins dix", "Le train part à 7h50.")]
    [InlineData("le train part à huit heures moins dix", "Le train part à 8 heures moins 10.")]
    [InlineData("on se retrouve à midi moins le quart", "On se retrouve à 11h45.")]
    [InlineData("il fait moins cinq degrés dehors", "Il fait -5 °C dehors.")]
    [InlineData("je veux celui de gauche et non pas celui de droite", "Je veux celui de gauche et pas celui de droite.")]
    [InlineData("t'as vu le dernier message de Marie", "Tu as vu le dernier message de Marie ?")]
    [InlineData("il faut deux millions d'euros pour le projet", "Il faut 2 millions d'euros pour le projet.")]
    [InlineData("il faut trois virgule cinq millions", "Il faut 3,5 millions.")]
    [InlineData("rendez vous à trois heures et demie devant la gare", "Rendez-vous à 3h30 devant la gare.")]
    [InlineData("on mange à midi et quart", "On mange à 12h15.")]
    [InlineData("le quatrième test échoue encore", "Le 4e test échoue encore.")]
    [InlineData("we ship on the fourth of july", "We ship on the 4th of July.")]
    [InlineData("the twenty first of march", "The 21st of March.")]
    [InlineData("le vingt et unième test échoue", "Le 21e test échoue.")]
    [InlineData("la réunion est à huit heures zéro cinq", "La réunion est à 8h05.")]
    [InlineData("appelle le zéro six douze trente quatre", "Appelle le 06 12 34.")]
    [InlineData("un installer les outils deux lancer le serveur trois vérifier les journaux",
        "1. Installer les outils\n2. Lancer le serveur\n3. Vérifier les journaux")]
    [InlineData("we do not ship on friday", "We don't ship on Friday.")]
    [InlineData("on part pas mardi non plutôt jeudi", "On part jeudi.")]
    [InlineData("mets le timeout à trente secondes en fait non mets-le à soixante secondes", "Mets le timeout à 60 secondes.")]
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
    [InlineData("installe la version 1.10 du paquet", "Installe la version 1.1 du paquet.")]
    [InlineData("il faut acheter 2 serveurs et ensuite installer les outils", "1. Il faut acheter des serveurs\n2. Ensuite installer les outils")]
    [InlineData("installe la version un point dix", "Installe la version 1.1.")]
    [InlineData("il faut trois serveurs de plus", "Il faut 30 serveurs de plus.")]
    [InlineData("le train part à huit heures moins dix", "Le train part à 8 h 10.")]
    [InlineData("le train part à une heure moins dix", "Le train part à 1h10.")]
    [InlineData("le train part à une heure moins dix", "Le train part à 0h50.")]
    [InlineData("ça fait cinq euros deux cafés compris", "Ça fait 5,2 € cafés compris.")]
    [InlineData("on se retrouve à midi moins le quart", "On se retrouve à 11h50.")]
    [InlineData("on mange à midi et quart", "On mange à 12h25.")]
    [InlineData("il fait moins cinq degrés dehors", "Il fait 5 degrés dehors.")]
    [InlineData("le mur fait trois mètres virgule cinq", "Le mur fait 35 mètres.")]
    [InlineData("le mur fait trois mètres virgule zéro cinq", "Le mur fait 3,5 mètres.")]
    [InlineData("ça coûte trois euros cinquante", "Ça coûte 350 €.")]
    [InlineData("je euh t'avais envoyé le contrat hier matin", "Tu avais envoyé le contrat hier matin.")]
    [InlineData("j't'avais envoyé le contrat hier matin", "Tu avais envoyé le contrat hier matin.")]
    [InlineData("tout est prêt et non pas besoin de relancer le serveur", "Tout est prêt et non, besoin de relancer le serveur.")]
    [InlineData("cinq euros vingt et quelques personnes sont venues", "5,20 € et quelques personnes sont venues.")]
    [InlineData("trois mètres virgule cinq personnes l'ont vu", "3,5 mètres, personnes l'ont vu.")]
    [InlineData("à huit heures moins dix personnes sont en retard", "À 7h50, personnes sont en retard.")]
    [InlineData("la version deux trois personnes l'utilisent", "La version 2.3, personnes l'utilisent.")]
    [InlineData("il me faut deux trois jours pour finir le rapport", "Il me faut 2,3 jours pour finir le rapport.")]
    [InlineData("on arrive dans cinq dix minutes", "On arrive dans 5,10 minutes.")]
    [InlineData("we need two three days", "We need 2.3 days.")]
    [InlineData("le score est de trois deux", "Le score est de 3,2.")]
    [InlineData("non pas besoin de relancer le serveur ce soir", "Non, besoin de relancer le serveur ce soir.")]
    [InlineData("mais non pas grave du tout", "Mais non, grave du tout.")]
    [InlineData("je t'avais envoyé le contrat hier matin", "Tu avais envoyé le contrat hier matin.")]
    [InlineData("je ne t'aurais pas prévenu avant la réunion", "Tu n'aurais pas prévenu avant la réunion.")]
    [InlineData("ça coûte cinq euros vingt personnes sont venues hier", "Ça coûte 5,20 €, personnes sont venues hier.")]
    [InlineData("il fait vingt degrés deux fenêtres sont ouvertes", "Il fait 20,2 degrés, fenêtres sont ouvertes.")]
    [InlineData("à six heures moins cinq degrés dehors", "À 5h55, degrés dehors.")]
    [InlineData("ça coûte trois euros cinquante", "Ça coûte 3 €.")]
    [InlineData("installe la version deux un sur le serveur", "Installe la version 1.2 sur le serveur.")]
    [InlineData("installe la version deux un sur le serveur", "Installe la version 21 sur le serveur.")]
    [InlineData("installe la version trois point cinq", "Installe la version 3.57.")]
    [InlineData("il faut trois serveurs de plus", "Il faut 30.0 serveurs de plus.")]
    [InlineData("installe la version 1.5 du paquet", "Installe la version 15 du paquet.")]
    [InlineData("ça coûte 1,5 euro par mois", "Ça coûte 15 euros par mois.")]
    [InlineData("il fait 5 degrés dehors", "Il fait -5 degrés dehors.")]
    [InlineData("commande 5 vis et 25 boulons", "Commande des vis et 25 boulons.")]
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
    [InlineData("non il ne faut pas supprimer la base", "Il faut supprimer la base.")]
    [InlineData("no we should not delete the database", "We should delete the database.")]
    [InlineData("enfin ce serveur n'est pas prêt pour la production", "Ce serveur est prêt pour la production.")]
    [InlineData("attends ne supprime pas la branche principale avant la release", "Supprime la branche principale avant la release.")]
    [InlineData("no the tests for the payment module are failing and we need to fix them before friday", "We need to fix them before Friday.")]
    [InlineData("actually the payment tests are failing on production since the last release wait we need to fix them", "We need to fix them.")]
    [InlineData("en fait le client ne veut pas signer le contrat avant vendredi enfin on verra demain", "On verra demain.")]
    [InlineData("enfin bref le client a signé hier soir pour deux ans en fait je t'envoie le contrat", "Je t'envoie le contrat.")]
    [InlineData("mardi non le client ne signera pas le contrat avant vendredi enfin on verra demain", "On verra demain.")]
    [InlineData("je veux du thé et non du café", "Je veux du café.")]
    [InlineData("we have time but no money", "We have money.")]
    [InlineData("personne n'a validé le contrat", "Une personne a validé le contrat.")]
    [InlineData("personne ne vient demain au bureau", "Une personne vient demain au bureau.")]
    [InlineData("personne d'autre ne vient demain au bureau", "Une autre personne vient demain au bureau.")]
    [InlineData("il n'y a personne au bureau", "Il y a une personne au bureau.")]
    [InlineData("c'est prêt enfin pas prêt et pas testé", "C'est prêt et pas testé.")]
    [InlineData("attends la base de production est pleine il faut la purger", "Il faut la purger.")]
    [InlineData("la réunion avec le client de Namur est confirmée pour demain plutôt prévois la salle", "Prévois la salle.")]
    [InlineData("je ne veux pas de ce bouton non merci", "Je ne veux pas de ce bouton. Merci.")]
    [InlineData("we don't ship on friday", "We ship on Friday.")]
    [InlineData("je veux celui de gauche et non pas celui de droite", "Je veux celui de gauche et celui de droite.")]
    [InlineData("je t'envoie le contrat demain matin", "Tu envoies le contrat demain matin.")]
    [InlineData("we can't merge this before the release", "We can merge this before the release.")]
    [InlineData("il ne faut plus déployer le vendredi", "Il faut déployer le vendredi.")]
    [InlineData("il n'y a aucun problème avec le build", "Il y a un problème avec le build.")]
    [InlineData("je ne peux pas venir mais ce n'est pas grave", "Je peux venir mais ce n'est pas grave.")]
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
    [InlineData("Ben est arrivé.")]
    [InlineData("He works in ER now.")]
    [InlineData("I had had enough.")]
    [InlineData("C'est très très bien.")]
    [InlineData("That's what I mean.")]
    [InlineData("Non, non, ça va.")]
    public void Left_as_it_was_heard(string spoken) => SpokenText.NeedsCleanup(spoken).ShouldBeFalse();

    [Theory]
    [InlineData("Euh non, plutôt lundi.", "Lundi.", true)]
    [InlineData("Finalement non, plutôt lundi matin.", "Lundi matin.", true)]
    [InlineData("Finalement non, plutôt lundi matin.", "Finalement, lundi matin.", true)]
    [InlineData("Et puis non, plutôt lundi matin.", "Et puis lundi matin.", true)]
    [InlineData("Du coup non, plutôt lundi matin.", "Du coup lundi matin.", true)]
    [InlineData("Merci Paul, non, plutôt lundi.", "Merci Paul, lundi.", true)]
    [InlineData("Okay no wait, Monday morning.", "Monday morning.", true)]
    [InlineData("Euh pardon, lundi.", "Lundi.", true)]
    [InlineData("Hé non, plutôt lundi.", "Lundi.", true)]
    [InlineData("Paul franchement non, plutôt lundi.", "Paul, lundi.", true)]
    [InlineData("Merci Paul, mais non, plutôt lundi.", "Merci Paul, lundi.", true)]
    [InlineData("Franchement on livre lundi.", "On livre lundi.", false)]
    [InlineData("Euh non, plutôt lundi.", "Non, plutôt lundi.", false)]
    [InlineData("En fait, euh, on livre mardi.", "En fait, on livre mardi.", false)]
    [InlineData("Non euh ça marche très bien.", "Non, ça marche très bien.", false)]
    [InlineData("On livre vendredi, non, plutôt lundi.", "On livre lundi.", false)]
    [InlineData("Euh on livre lundi.", "On livre lundi.", false)]
    public void A_repair_must_not_hide_that_words_already_typed_were_taken_back(string phrase, string repaired, bool hides) =>
        SpokenText.HidesACorrection(phrase, repaired).ShouldBe(hides);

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
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public async Task Raw_stays_raw_when_off_or_without_an_endpoint(bool auto, bool incremental, bool endpoint) =>
        (await DictateAsync("euh on se voit jeudi", auto, incremental, endpoint)).ShouldBe(("euh on se voit jeudi", 0, false));
}
