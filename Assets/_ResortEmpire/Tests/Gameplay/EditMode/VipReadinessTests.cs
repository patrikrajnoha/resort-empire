using System;
using System.Linq;
using NUnit.Framework;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.Vip;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class VipReadinessTests
    {
        private static VipGuestDefinition Guest() => new VipGuestDefinition
        {
            Type = VipGuestType.WeddingCouple, Id = "vip.readiness", DisplayName = "Readiness", Description = "Test.",
            Difficulty = VipDifficulty.Normal, ArrivalNoticeSeconds = 0, VisitDurationSeconds = 120,
            Requests = new[]
            {
                Request("dinner", VipRequestKind.Main, VipVenue.Restaurant, materials: 2, staff: new[] { VipStaffRole.Chef }),
                Request("suite", VipRequestKind.Main, VipVenue.Bungalows, materials: 1, staff: new[] { VipStaffRole.Butler }),
                Request("massage", VipRequestKind.Main, VipVenue.Spa),
                Request("party", VipRequestKind.Bonus, VipVenue.BeachBar, decor: "arch")
            }
        };

        private static VipRequestDefinition Request(string id, VipRequestKind kind, VipVenue venue, int materials = 0,
            string decor = null, VipStaffRole[] staff = null) => new VipRequestDefinition
        {
            Id = id, Title = id, Description = "Test.", Kind = kind, Venue = venue, RequiredStaff = staff ?? Array.Empty<VipStaffRole>(),
            MaterialsRequired = materials, RequiredDecor = decor == null ? Array.Empty<string>() : new[] { decor },
            ProcessingSeconds = 10, SatisfactionWeight = 1, UnpreparedQualityCap = 0.5
        };

        private static readonly VipVenue[] AllVenues =
            { VipVenue.Reception, VipVenue.Restaurant, VipVenue.BeachBar, VipVenue.Pool, VipVenue.Bungalows, VipVenue.Spa };

        private static VipResortState Resort(int materials = 3, VipVenue[] venues = null, VipStaffRole[] staff = null, string[] decor = null) =>
            new VipResortState(venues ?? AllVenues, staff ?? new[] { VipStaffRole.Chef, VipStaffRole.Butler }, materials, decor ?? new[] { "arch" });

        private static VipVisitReadiness Evaluate(VipResortState resort, params string[] completed) =>
            VipReadinessEvaluator.Evaluate(Guest(), resort, completed);

        [Test]
        public void FullyPreparedResortHasEveryRequestReadyWithoutLimits()
        {
            var readiness = Evaluate(Resort());

            Assert.That(readiness.IsFullyPrepared, Is.True);
            Assert.That(readiness.Requests.All(request => request.IsReady && request.QualityCap == 1), Is.True);
            Assert.That(readiness.MissingRequestCount, Is.Zero);
            Assert.That(readiness.RestrictedRequestCount, Is.Zero);
        }

        [Test]
        public void MissingMaterialsAreAConsumableShortageThatMakesTheRequestMissing()
        {
            var dinner = Evaluate(Resort(materials: 1)).Get("dinner");

            Assert.That(dinner.State, Is.EqualTo(VipRequestReadinessState.Missing));
            Assert.That(dinner.ConsumableShortages.Single().Kind, Is.EqualTo(VipRequirementKind.Materials));
            Assert.That(dinner.ConsumableShortages.Single().IsConsumable, Is.True);
            Assert.That(dinner.MaterialsShortage, Is.EqualTo(1));
            Assert.That(dinner.ShortageSummary, Is.EqualTo("Needs 1 more Materials"));
            Assert.That(dinner.IsQualityRestricted, Is.False, "A consumable shortage is not a quality restriction.");
        }

        [Test]
        public void RequestsDoNotCountTheSameMaterialsTwice()
        {
            var readiness = Evaluate(Resort(materials: 2));

            Assert.That(readiness.Get("dinner").IsReady, Is.True, "The first request on the board reserves its Materials.");
            Assert.That(readiness.Get("suite").State, Is.EqualTo(VipRequestReadinessState.Missing));
            Assert.That(readiness.Get("suite").MaterialsShortage, Is.EqualTo(1));
        }

        [Test]
        public void ResolvingTheShortageMakesTheRequestReady()
        {
            var resort = Resort(materials: 0);
            Assert.That(Evaluate(resort).MissingRequestCount, Is.EqualTo(2));

            var restocked = Evaluate(resort.WithMaterials(3));

            Assert.That(restocked.Get("dinner").IsReady, Is.True);
            Assert.That(restocked.Get("suite").IsReady, Is.True);
            Assert.That(restocked.MissingRequestCount, Is.Zero);
        }

        [Test]
        public void MissingDecorIsAConsumableShortage()
        {
            var party = Evaluate(Resort(decor: Array.Empty<string>())).Get("party");

            Assert.That(party.State, Is.EqualTo(VipRequestReadinessState.Missing));
            Assert.That(party.ConsumableShortages.Single().Kind, Is.EqualTo(VipRequirementKind.Decor));
            Assert.That(party.ShortageSummary, Is.EqualTo("Decor 'arch' not placed"));
        }

        [Test]
        public void MissingManagerKeepsTheRequestReadyButLimitsQuality()
        {
            var dinner = Evaluate(Resort(staff: new[] { VipStaffRole.Butler })).Get("dinner");

            Assert.That(dinner.State, Is.EqualTo(VipRequestReadinessState.Ready));
            Assert.That(dinner.IsQualityRestricted, Is.True);
            Assert.That(dinner.QualityCap, Is.EqualTo(0.5));
            Assert.That(dinner.MissingManagers, Is.EqualTo(new[] { VipStaffRole.Chef }));
            Assert.That(dinner.RestrictionSummary, Is.EqualTo("Chef not hired"));
        }

        [Test]
        public void MissingSpecialistLimitsQuality()
        {
            var suite = Evaluate(Resort(staff: new[] { VipStaffRole.Chef })).Get("suite");

            Assert.That(suite.IsReady, Is.True);
            Assert.That(suite.QualityCap, Is.EqualTo(0.5));
            Assert.That(suite.MissingSpecialists, Is.EqualTo(new[] { VipStaffRole.Butler }));
            Assert.That(suite.QualityRestrictions.Single().Kind, Is.EqualTo(VipRequirementKind.Specialist));
        }

        [Test]
        public void SpaRequestWithoutSpaIsReadyButLimited()
        {
            var venues = AllVenues.Where(venue => venue != VipVenue.Spa).ToArray();
            var massage = Evaluate(Resort(venues: venues)).Get("massage");

            Assert.That(massage.IsReady, Is.True);
            Assert.That(massage.QualityCap, Is.EqualTo(0.5));
            Assert.That(massage.MissingVenues, Is.EqualTo(new[] { VipVenue.Spa }));
            Assert.That(massage.RestrictionSummary, Is.EqualTo("Spa not built"));
        }

        [Test]
        public void SeveralRosterGapsAreAllListedAndUseTheRequestCap()
        {
            var suite = Evaluate(Resort(venues: new[] { VipVenue.Reception }, staff: Array.Empty<VipStaffRole>())).Get("suite");

            Assert.That(suite.QualityRestrictions.Select(item => item.Kind),
                Is.EqualTo(new[] { VipRequirementKind.Building, VipRequirementKind.Specialist }));
            Assert.That(suite.RestrictionSummary, Is.EqualTo("Bungalows not built, Butler not hired"));
            Assert.That(suite.QualityCap, Is.EqualTo(0.5));
        }

        [Test]
        public void CompletedRequestsNeedNoMoreMaterials()
        {
            var readiness = Evaluate(Resort(materials: 1), "dinner");

            Assert.That(readiness.Get("dinner").State, Is.EqualTo(VipRequestReadinessState.Completed));
            Assert.That(readiness.Get("dinner").ConsumableShortages, Is.Empty);
            Assert.That(readiness.Get("suite").IsReady, Is.True, "Materials are no longer reserved for a completed request.");
        }

        [Test]
        public void UnknownOrInvalidRequirementsNeverGrantFullQuality()
        {
            var guest = Guest();
            guest.Requests[0].Venue = (VipVenue)99;
            guest.Requests[1].RequiredStaff = new[] { (VipStaffRole)99 };
            guest.Requests[2].RequiredStaff = null;
            guest.Requests[3].UnpreparedQualityCap = double.NaN;
            guest.Requests[3].Venue = VipVenue.Unset;
            guest.Requests[3].MaterialsRequired = -1;

            var readiness = VipReadinessEvaluator.Evaluate(guest, Resort());

            Assert.That(readiness.Requests.All(request => request.IsQualityRestricted && request.QualityCap < 1), Is.True);
            Assert.That(readiness.Get("dinner").QualityRestrictions.Single().Kind, Is.EqualTo(VipRequirementKind.Unknown));
            Assert.That(readiness.Get("party").QualityCap, Is.Zero, "An invalid cap never becomes full quality.");
            Assert.That(readiness.Get("party").State, Is.EqualTo(VipRequestReadinessState.Missing), "An invalid Materials amount blocks service.");
        }

        [Test]
        public void ConsumablesUseOnlyMaterialsAndDecor()
        {
            var consumableKinds = new[] { VipRequirementKind.Materials, VipRequirementKind.Decor };
            var readiness = Evaluate(Resort(materials: 0, decor: Array.Empty<string>()));

            var kinds = readiness.Requests.SelectMany(request => request.ConsumableShortages).Select(item => item.Kind).Distinct();
            Assert.That(kinds, Is.EquivalentTo(consumableKinds), "No extra named currency is created.");
        }
    }

    public sealed class VipReadinessRuntimeTests
    {
        private static ResortProgressionRuntime Game(TestProgressionPersistence disk, VipContentConfig content = null) =>
            new ResortProgressionRuntime(EconomyTestFixtures.Config(), disk, content ?? VipTestFixtures.Content(arrivalNotice: 0),
                VipTestFixtures.Rules());

        private static string Offer(ResortProgressionRuntime game)
        {
            EconomyTestFixtures.FinishWaves(game, 1);
            Assert.That(game.CurrentVipVisit?.Status, Is.EqualTo(VipVisitStatus.Available));
            return game.CurrentVipVisit.VisitId;
        }

        [Test]
        public void ReadinessUsesTheOwnedBuildingsAndNoRoster()
        {
            using var game = Game(new TestProgressionPersistence());
            Assert.That(game.EvaluateVipReadiness(), Is.Null, "No visit, no readiness.");
            Offer(game);

            var readiness = game.EvaluateVipReadiness();

            // The Travel Blogger test guest uses Spa, Pool, Bungalows and Beach Bar. Only Beach Bar is owned at the start.
            Assert.That(readiness.GuestType, Is.EqualTo(VipGuestType.TravelBlogger));
            Assert.That(readiness.Get("first").RestrictionSummary, Is.EqualTo("Spa not built"));
            Assert.That(readiness.Get("second").RestrictionSummary, Is.EqualTo("Pool not built"));
            Assert.That(readiness.Get("third").RestrictionSummary, Is.EqualTo("Bungalows not built"));
            Assert.That(readiness.Get("bonus").IsQualityRestricted, Is.False);
            Assert.That(readiness.Requests.All(request => request.IsReady), Is.True, "Missing buildings never block a request.");
        }

        [Test]
        public void ReadinessReadsTheMaterialsBalance()
        {
            var content = VipTestFixtures.Content(arrivalNotice: 0);
            content.Guests[0].Requests[3].MaterialsRequired = 3;
            var disk = new TestProgressionPersistence();
            using (var game = Game(disk, content))
            {
                Offer(game);
                Assert.That(game.Materials, Is.Zero);
                Assert.That(game.EvaluateVipReadiness().Get("bonus").MaterialsShortage, Is.EqualTo(3));
            }

            disk.Data.Materials = 5;
            using var restocked = Game(disk, content);

            Assert.That(restocked.Materials, Is.EqualTo(5));
            Assert.That(restocked.EvaluateVipReadiness().Get("bonus").IsReady, Is.True);
            Assert.That(restocked.Materials, Is.EqualTo(5), "Evaluation never spends Materials.");
        }

        [Test]
        public void RosterGapsDoNotPreventAcceptingOrCompletingTheVisit()
        {
            var content = VipTestFixtures.Content(arrivalNotice: 0);
            content.Guests[0].Requests[3].RequiredStaff = new[] { VipStaffRole.Bartender, VipStaffRole.Captain };
            using var game = Game(new TestProgressionPersistence(), content);
            var id = Offer(game);
            Assert.That(game.EvaluateVipReadiness().RestrictedRequestCount, Is.EqualTo(4));

            Assert.That(game.TryAcceptVipVisit(id), Is.True, game.LastCommandError);
            Assert.That(game.TryRecordVipRequestCompleted(id, "bonus", 0.5), Is.True, game.LastCommandError);
            Assert.That(game.TryFinishVipVisit(id), Is.True, game.LastCommandError);

            Assert.That(game.CurrentVipResult.CompletedMainRequests, Is.Zero);
            Assert.That(game.CurrentVipResult.BonusCompleted, Is.True);
        }

        [Test]
        public void PreviewAndRequestBoardSeeTheSameReadiness()
        {
            var content = VipTestFixtures.Content(arrivalNotice: 0);
            content.Guests[0].Requests[1].MaterialsRequired = 2;
            content.Guests[0].Requests[2].RequiredStaff = new[] { VipStaffRole.Bellhop };
            using var game = Game(new TestProgressionPersistence(), content);
            var id = Offer(game);
            var preview = game.EvaluateVipReadiness();

            Assert.That(game.TryAcceptVipVisit(id), Is.True, game.LastCommandError);
            var board = game.EvaluateVipReadiness();

            Assert.That(Describe(board), Is.EqualTo(Describe(preview)));
            var direct = VipReadinessEvaluator.Evaluate(game.CurrentVipVisit.Guest, game.CaptureVipResortState());
            Assert.That(Describe(direct), Is.EqualTo(Describe(board)));
        }

        [Test]
        public void CompletedRequestsShowAsCompletedOnTheBoard()
        {
            using var game = Game(new TestProgressionPersistence());
            var id = Offer(game);
            Assert.That(game.TryAcceptVipVisit(id), Is.True);
            Assert.That(game.TryRecordVipRequestCompleted(id, "second", 0.5), Is.True);

            var readiness = game.EvaluateVipReadiness();

            Assert.That(readiness.Get("second").State, Is.EqualTo(VipRequestReadinessState.Completed));
            Assert.That(readiness.Get("first").State, Is.EqualTo(VipRequestReadinessState.Ready));
        }

        private static string[] Describe(VipVisitReadiness readiness) => readiness.Requests
            .Select(request => $"{request.RequestId}|{request.State}|{request.QualityCap}|{request.ShortageSummary}|{request.RestrictionSummary}")
            .ToArray();
    }
}
