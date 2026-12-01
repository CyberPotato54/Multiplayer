using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>G5: the pure hand-off rule and its texts. Giver 16, recipient 18.</summary>
[TestFixture]
public class QuestHandOffRuleTest
{
    private const string Drop = "RimWorld.QuestPart_DropPods";
    private const string Message = "RimWorld.QuestPart_Log";

    private static QuestHandOffFacts Good() => new(
        NotYetAccepted: true, Expired: false, Hidden: false, InitiallyAccepted: false, Dismissed: false,
        HasParentOrChild: false, OwnerRecord: 16, AlreadyHanded: false, GiverId: 16, RecipientId: 18,
        RecipientReal: true, RecipientExchangeable: true, RecipientHasColonyMap: true, RecipientOpenHandOffs: 0,
        Parts: new[] { new PartFact(Message, false, false), new PartFact(Drop, true, false) }, RecipientName: "Bravo");

    private static void Refused(QuestHandOffFacts facts, string reason)
    {
        var verdict = QuestHandOffRule.Check(facts);
        Assert.That(verdict.Allowed, Is.False);
        Assert.That(verdict.Reason, Is.EqualTo(reason));
    }

    [Test]
    public void AnAllAllowedQuestPasses()
    {
        var verdict = QuestHandOffRule.Check(Good());
        Assert.That(verdict.Allowed, Is.True);
        Assert.That(verdict.Reason, Is.EqualTo(""));
    }

    [Test]
    public void ARunningQuestIsRefused() =>
        Refused(Good() with { NotYetAccepted = false }, QuestHandOffTexts.RefusalNotOpen);

    // The real state of a vanilla offer: QuestGen.Generate leaves acceptanceTick at -1 and initiallyAccepted false, so
    // Quest.State reads NotYetAccepted until the offer expires (Quest.cs:154-170).
    [Test]
    public void AVanillaOfferIsOpenAndMayBeGiven() =>
        Assert.That(QuestHandOffRule.Check(Good() with
        {
            NotYetAccepted = true, Expired = false, Hidden = false, InitiallyAccepted = false, Dismissed = false,
        }).Allowed, Is.True);

    // The real state of a quest whose root is autoAccept (the OpportunitySite roots: ItemStash, DownedRefugee, PeaceTalks,
    // PrisonerWillingToJoin): QuestGen.Generate calls SetInitiallyAccepted (QuestGen.cs:149-164), which sets acceptanceTick
    // and initiallyAccepted, so the quest is Ongoing at once and is no offer. The rule is right to refuse it, and the
    // Quests tab never shows the Give button for it (QuestHandOffUI.CanOffer needs NotYetAccepted).
    [Test]
    public void AnAutoAcceptedQuestIsNoOfferAndIsRefusedAsNotOpen() =>
        Refused(Good() with { NotYetAccepted = false, InitiallyAccepted = true }, QuestHandOffTexts.RefusalNotOpen);

    [Test]
    public void AnExpiredHiddenDismissedOrAutoAcceptedQuestIsRefused()
    {
        Refused(Good() with { Expired = true }, QuestHandOffTexts.RefusalNotOpen);
        Refused(Good() with { Hidden = true }, QuestHandOffTexts.RefusalNotOpen);
        Refused(Good() with { Dismissed = true }, QuestHandOffTexts.RefusalNotOpen);
        Refused(Good() with { InitiallyAccepted = true }, QuestHandOffTexts.RefusalNotOpen);
    }

    [Test]
    public void AQuestWithAParentOrAChildIsRefused() =>
        Refused(Good() with { HasParentOrChild = true }, QuestHandOffTexts.RefusalLinkedQuest);

    [Test]
    public void APublicQuestIsRefused() =>
        Refused(Good() with { OwnerRecord = null }, QuestHandOffTexts.RefusalPublic);

    [Test]
    public void AnotherColonysQuestIsRefused() =>
        Refused(Good() with { OwnerRecord = 20 }, QuestHandOffTexts.RefusalOtherColony);

    [Test]
    public void AQuestHandedOnceIsRefused() =>
        Refused(Good() with { AlreadyHanded = true }, QuestHandOffTexts.RefusalAlreadyHanded);

    [Test]
    public void ARecipientThatIsNotRealOrNotExchangeableIsRefused()
    {
        var text = string.Format(QuestHandOffTexts.RefusalRecipientCannot, "Bravo");
        Refused(Good() with { RecipientReal = false }, text);
        Refused(Good() with { RecipientExchangeable = false }, text);
        Refused(Good() with { RecipientId = 16 }, text);
    }

    [Test]
    public void AMapThatTheQuestCannotUseIsRefusedWithItsText()
    {
        Refused(Good() with { RecipientSuitable = false },
            string.Format(QuestHandOffTexts.RefusalUnsuitable, "Bravo"));
        Assert.That(QuestHandOffRule.Check(Good() with { RecipientSuitable = true }).Allowed, Is.True);
    }

    [Test]
    public void TheSiteNoteSaysTheThreatWasSizedForTheGiver() =>
        Assert.That(QuestHandOffTexts.SiteNote, Does.Contain("threat"));

    [Test]
    public void ARecipientWithoutAColonyMapIsRefused() =>
        Refused(Good() with { RecipientHasColonyMap = false },
            string.Format(QuestHandOffTexts.RefusalRecipientCannot, "Bravo"));

    [Test]
    public void TheCapIsThree()
    {
        Assert.That(QuestHandOffRule.Check(Good() with { RecipientOpenHandOffs = 2 }).Allowed, Is.True);
        Refused(Good() with { RecipientOpenHandOffs = 3 },
            string.Format(QuestHandOffTexts.RefusalRecipientFull, "Bravo"));
        Refused(Good() with { RecipientOpenHandOffs = 7 },
            string.Format(QuestHandOffTexts.RefusalRecipientFull, "Bravo"));
    }

    [Test]
    public void ARefusedPartNamesItsType() =>
        Refused(Good() with { Parts = new[] { new PartFact("RimWorld.QuestPart_RandomRaid", true, false), new PartFact(Drop, true, false) } },
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_RandomRaid"));

    [Test]
    public void ARetargetablePartWithAThirdColonysMapParentIsRefused() =>
        Refused(Good() with { Parts = new[] { new PartFact(Drop, false, false) } },
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_DropPods"));

    [Test]
    public void APlainOnlyQuestHasNothingToMove() =>
        Refused(Good() with { Parts = new[] { new PartFact(Message, false, false) } },
            QuestHandOffTexts.RefusalNothingToMove);

    [Test]
    public void AQuestWithNoPartsHasNothingToMove() =>
        Refused(Good() with { Parts = Array.Empty<PartFact>() }, QuestHandOffTexts.RefusalNothingToMove);

    [Test]
    public void AnUnknownTypeIsRefused() =>
        Refused(Good() with { Parts = new[] { new PartFact("SomeMod.QuestPart_Odd", false, false), new PartFact(Drop, true, false) } },
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_Odd"));

    [Test]
    public void ANpcFactionPartPassesOnlyWithANonPlayerFaction()
    {
        const string goodwill = "RimWorld.QuestPart_FactionGoodwillChange";
        Assert.That(QuestHandOffRule.Check(Good() with
        {
            Parts = new[] { new PartFact(goodwill, false, true), new PartFact(Drop, true, false) }
        }).Allowed, Is.True);
        Refused(Good() with { Parts = new[] { new PartFact(goodwill, false, false), new PartFact(Drop, true, false) } },
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_FactionGoodwillChange"));
    }

    // ---- tier 1: the timers of an open offer ----

    private const string Delay = "RimWorld.QuestPart_Delay", Timeout = "RimWorld.QuestPart_WorldObjectTimeout";

    private static QuestHandOffFacts With(params PartFact[] parts) =>
        Good() with { Parts = parts.Append(new PartFact(Drop, true, false)).ToArray() };

    [Test]
    public void AnUnstartedDelayIsAllowed()
    {
        Assert.That(QuestHandOffRule.Check(With(new PartFact(Delay, false, false, Started: false, TargetsFree: true))).Allowed,
            Is.True);
        Assert.That(QuestHandOffRule.Check(With(
            new PartFact("RimWorld.QuestPart_DelayRandom", false, false, false, true),
            new PartFact(Timeout, false, false, false, true),
            new PartFact("RimWorld.QuestPart_DescriptionPart", false, false, false, true),
            new PartFact("RimWorld.QuestPart_InspectString", false, false, false, true))).Allowed, Is.True);
    }

    [Test]
    public void AStartedDelayIsRefusedWithItsOwnText() =>
        Refused(With(new PartFact(Delay, false, false, Started: true, TargetsFree: true)),
            string.Format(QuestHandOffTexts.RefusalStarted, "QuestPart_Delay"));

    [Test]
    public void ADelayThatHoldsASpawnedOrPlayerTargetIsTied() =>
        Refused(With(new PartFact(Timeout, false, false, Started: false, TargetsFree: false)),
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_WorldObjectTimeout"));

    [Test]
    public void ADelayAloneStillHasNothingToMove() =>
        Refused(Good() with { Parts = new[] { new PartFact(Delay, false, false, false, true) } },
            QuestHandOffTexts.RefusalNothingToMove);

    // ---- tier 2: a site that pays by pods ----

    [Test]
    public void ASiteQuestWithAnUnspawnedSiteAndFreeLettersIsAllowed()
    {
        var verdict = QuestHandOffRule.Check(With(
            new PartFact("RimWorld.QuestPart_SpawnWorldObject", false, false, TargetsFree: true),
            new PartFact("RimWorld.QuestPart_DestroyWorldObject", false, false, TargetsFree: true),
            new PartFact("RimWorld.QuestPart_Letter", false, false, TargetsFree: true),
            new PartFact("RimWorld.QuestPart_Message", false, false, TargetsFree: true),
            new PartFact(Timeout, false, false, false, true)));
        Assert.That(verdict.Allowed, Is.True);
    }

    [Test]
    public void ASpawnedSiteOrALetterThatLooksAtAColonyIsTied()
    {
        Refused(With(new PartFact("RimWorld.QuestPart_SpawnWorldObject", false, false, TargetsFree: false)),
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_SpawnWorldObject"));
        Refused(With(new PartFact("RimWorld.QuestPart_Letter", false, false, TargetsFree: false)),
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_Letter"));
        Refused(With(new PartFact("RimWorld.QuestPart_Message", false, false)),
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_Message"));
    }

    [Test]
    public void ASiteQuestWithNoRetargetablePartHasNothingToMove() =>
        Refused(Good() with
        {
            Parts = new[] { new PartFact("RimWorld.QuestPart_SpawnWorldObject", false, false, TargetsFree: true) }
        }, QuestHandOffTexts.RefusalNothingToMove);

    // ---- tier 3: a joiner for a friend ----

    private const string Join = "RimWorld.QuestPart_JoinPlayer", Layer = "RimWorld.QuestPart_RequirementsToAcceptPlanetLayer";

    [Test]
    public void AJoinerQuestWithFreePawnsAndAMapParentOnlyRequirementIsAllowed()
    {
        var verdict = QuestHandOffRule.Check(Good() with
        {
            Parts = new[]
            {
                new PartFact(Layer, true, false),
                new PartFact("RimWorld.QuestPart_Filter_AnyPawnAlive", false, false, TargetsFree: true),
                new PartFact(Join, true, false),
                new PartFact("RimWorld.QuestPart_Letter", false, false, TargetsFree: true),
            }
        });
        Assert.That(verdict.Allowed, Is.True, verdict.Reason);
    }

    [Test]
    public void AJoinPlayerPartIsAMovablePartByItself() =>
        Assert.That(QuestHandOffRule.Check(Good() with { Parts = new[] { new PartFact(Join, true, false) } }).Allowed,
            Is.True);

    [Test]
    public void ARequirementThatNamesAThirdColonyOrAPawnIsTied() =>
        Refused(Good() with { Parts = new[] { new PartFact(Layer, false, false), new PartFact(Drop, true, false) } },
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_RequirementsToAcceptPlanetLayer"));

    [Test]
    public void ThePlanetLayerRequirementAloneMovesNothing() =>
        Refused(Good() with { Parts = new[] { new PartFact(Layer, true, false) } }, QuestHandOffTexts.RefusalNothingToMove);

    [Test]
    public void APawnFilterWithAColonyPawnIsTied() =>
        Refused(With(new PartFact("RimWorld.QuestPart_Filter_AnyPawnAlive", false, false, TargetsFree: false)),
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_Filter_AnyPawnAlive"));

    [Test]
    public void AJoinerWithAPawnThatIsNotFreeIsTied() =>
        Refused(Good() with { Parts = new[] { new PartFact(Join, false, false), new PartFact(Drop, true, false) } },
            string.Format(QuestHandOffTexts.RefusalTied, "QuestPart_JoinPlayer"));

    [Test]
    public void ANestedPartOfAnAllowedTypeIsAllowed()
    {
        // Nested reward parts are listed flat after the choice part that holds them.
        var parts = new[]
        {
            new PartFact("RimWorld.QuestPart_Choice", false, false),
            new PartFact(Drop, true, false),
            new PartFact(Drop, true, false),
        };
        Assert.That(QuestHandOffRule.Check(Good() with { Parts = parts }).Allowed, Is.True);
    }

    [Test]
    public void TheOrderOfTheChecksIsTheOrderOfTheRule()
    {
        // Several failures at once: the first one decides.
        var bad = Good() with { NotYetAccepted = false, OwnerRecord = null, AlreadyHanded = true, RecipientOpenHandOffs = 5 };
        Refused(bad, QuestHandOffTexts.RefusalNotOpen);
        Refused(bad with { NotYetAccepted = true }, QuestHandOffTexts.RefusalPublic);
        Refused(bad with { NotYetAccepted = true, OwnerRecord = 16 }, QuestHandOffTexts.RefusalAlreadyHanded);
        Refused(bad with { NotYetAccepted = true, OwnerRecord = 16, AlreadyHanded = false },
            string.Format(QuestHandOffTexts.RefusalRecipientFull, "Bravo"));
    }

    [Test]
    public void EveryTextFormatsAndHasNoEmDash()
    {
        foreach (var text in QuestHandOffTexts.All)
        {
            Assert.That(text, Does.Not.Contain("—"), text);
            Assert.That(text, Does.Not.Contain("–"), text);
            Assert.DoesNotThrow(() => string.Format(text, "a", "b", "c"), text);
            Assert.That(string.Format(text, "a", "b", "c"), Does.Not.Contain("{"), text);
        }
    }

    [Test]
    public void TheTextsAreTheOnesTheDesignNames()
    {
        Assert.That(QuestHandOffTexts.Button, Is.EqualTo("Give to another colony"));
        Assert.That(QuestHandOffTexts.RefusalLinkedQuest, Does.Not.Contain("{"));
        Assert.That(QuestHandOffTexts.WindowTitle, Is.EqualTo("Give \"{0}\" to another colony"));
        Assert.That(QuestHandOffTexts.LetterLabel, Is.EqualTo("{0} gave you a quest"));
        Assert.That(QuestHandOffTexts.RowTooltip, Is.EqualTo("Handed over by {0}"));
        Assert.That(QuestHandOffTexts.AcceptRefusal, Is.EqualTo("This offer was handed to {0}."));
        Assert.That(QuestHandOffTexts.RefusedLog,
            Is.EqualTo("Quest hand-off: refused a command from faction {0}: {1}"));
    }
}
