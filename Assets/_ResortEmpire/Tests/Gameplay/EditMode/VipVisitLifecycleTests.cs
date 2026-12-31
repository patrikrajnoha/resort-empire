using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.Vip;

namespace ResortEmpire.Gameplay.Tests
{
    internal static class VipTestFixtures
    {
        public const string Profile = "0123456789abcdef0123456789abcdef";

        public static VipContentConfig Content(double arrivalNotice = 10, double visitDuration = 120) => new VipContentConfig
        {
            IsPlaceholderContent = true,
            Guests = new[] { VipGuestType.TravelBlogger, VipGuestType.WeddingCouple, VipGuestType.Investor, VipGuestType.Influencer }
                .Select(type => new VipGuestDefinition
                {
                    Type = type, Id = $"vip.{type}", DisplayName = type.ToString(), Description = "Test guest.", Promise = "Test.",
                    Difficulty = VipDifficulty.Normal, ArrivalNoticeSeconds = arrivalNotice, VisitDurationSeconds = visitDuration,
                    Requests = new[]
                    {
                        Request("first", VipRequestKind.Main, type <= VipGuestType.WeddingCouple ? VipVenue.Spa : VipVenue.Restaurant),
                        Request("second", VipRequestKind.Main, VipVenue.Pool),
                        Request("third", VipRequestKind.Main, VipVenue.Bungalows),
                        Request("bonus", VipRequestKind.Bonus, VipVenue.BeachBar)
                    }
                }).ToArray()
        };

        public static VipVisitRules Rules(int firstOffer = 1, int between = 1, int postpone = 1, int expires = 0) => new VipVisitRules
        {
            FirstOfferAfterWave = firstOffer, WavesBetweenVisits = between, PostponeWaves = postpone, OfferExpiresAfterWaves = expires,
            GuestOrder = new[] { VipGuestType.TravelBlogger, VipGuestType.WeddingCouple, VipGuestType.Investor, VipGuestType.Influencer }
        };

        /// <summary>A resort with every venue and role, and enough Materials for any Fix.</summary>
        public static VipResortState FullResort(int materials = 0) => new VipResortState(
            (VipVenue[])Enum.GetValues(typeof(VipVenue)), (VipStaffRole[])Enum.GetValues(typeof(VipStaffRole)), materials);

        /// <summary>Starts a request and runs it to completion (test requests take 10 seconds).</summary>
        public static void Serve(VipVisitManager vip, string visitId, string requestId, VipResortState resort = null)
        {
            Assert.That(vip.TryStartRequest(visitId, requestId, resort ?? FullResort()), Is.True, vip.LastError);
            vip.Advance(10);
        }

        public static void Serve(ResortProgressionRuntime game, string visitId, string requestId)
        {
            Assert.That(game.TryStartVipRequest(visitId, requestId), Is.True, game.LastCommandError);
            game.AdvanceVip(10);
        }

        public static VipVisitManager Manager(VipContentConfig content = null, VipVisitRules rules = null, VipVisitSaveData saved = null) =>
            new VipVisitManager(content ?? Content(), rules ?? Rules(), Profile, saved);

        private static VipRequestDefinition Request(string id, VipRequestKind kind, VipVenue venue) => new VipRequestDefinition
        {
            Id = id, Title = id, Description = "Test request.", Kind = kind, Venue = venue,
            RequiredStaff = Array.Empty<VipStaffRole>(), MaterialsRequired = 0, RequiredDecor = Array.Empty<string>(),
            ProcessingSeconds = 10, SatisfactionWeight = 1, UnpreparedQualityCap = 0.5
        };
    }

    public sealed class VipVisitManagerTests
    {
        private static VipVisitManager Offered(out string visitId, VipContentConfig content = null, VipVisitRules rules = null)
        {
            var vip = VipTestFixtures.Manager(content, rules);
            Assert.That(vip.RefreshAvailability(1), Is.True);
            visitId = vip.Current.VisitId;
            return vip;
        }

        private static VipVisitManager ActiveVisit(out string visitId)
        {
            var vip = Offered(out visitId, VipTestFixtures.Content(arrivalNotice: 0));
            Assert.That(vip.TryAccept(visitId), Is.True, vip.LastError);
            Assert.That(vip.Status, Is.EqualTo(VipVisitStatus.Active));
            return vip;
        }

        [Test]
        public void OfferBecomesAvailableAtTheConfiguredWaveWithoutStartingTheVisit()
        {
            var vip = VipTestFixtures.Manager(rules: VipTestFixtures.Rules(firstOffer: 2));

            Assert.That(vip.RefreshAvailability(1), Is.False);
            Assert.That(vip.Current, Is.Null);
            Assert.That(vip.RefreshAvailability(2), Is.True);

            var visit = vip.Current;
            Assert.That(visit.Status, Is.EqualTo(VipVisitStatus.Available));
            Assert.That(visit.GuestType, Is.EqualTo(VipGuestType.TravelBlogger));
            Assert.That(visit.Guest.Id, Is.EqualTo("vip.TravelBlogger"));
            Assert.That(visit.VisitId, Is.EqualTo(VipTestFixtures.Profile + ":vip:1"));
            Assert.That(visit.Requests.Count, Is.EqualTo(4));
            Assert.That(visit.Requests.Any(request => request.Completed), Is.False);
            Assert.That(visit.AcceptsRequestProgress, Is.False);
            Assert.That(vip.RefreshAvailability(5), Is.False, "An open offer must not be replaced or started.");
            Assert.That(vip.Current.Status, Is.EqualTo(VipVisitStatus.Available));
        }

        [Test]
        public void PreviewTimingIsAvailableBeforeAndAfterAcceptance()
        {
            var vip = Offered(out var id, VipTestFixtures.Content(arrivalNotice: 30, visitDuration: 120));
            Assert.That(vip.Current.ArrivalSecondsRemaining, Is.EqualTo(30));
            Assert.That(vip.Current.ArrivalNoticeSeconds, Is.EqualTo(30));
            Assert.That(vip.Current.VisitSecondsRemaining, Is.EqualTo(120));

            Assert.That(vip.TryAccept(id), Is.True);
            Assert.That(vip.Advance(10), Is.False);
            Assert.That(vip.Current.Status, Is.EqualTo(VipVisitStatus.Arriving));
            Assert.That(vip.Current.ArrivalSecondsRemaining, Is.EqualTo(20));

            Assert.That(vip.Advance(25), Is.True, "The arrival notice ends and the visit starts.");
            Assert.That(vip.Current.Status, Is.EqualTo(VipVisitStatus.Active));
            Assert.That(vip.Current.VisitSecondsRemaining, Is.EqualTo(115), "Leftover arrival time counts toward the visit.");
        }

        [Test]
        public void AcceptInitializesEveryConfiguredRequest()
        {
            var vip = Offered(out var id);

            Assert.That(vip.TryAccept(id), Is.True, vip.LastError);

            var visit = vip.Current;
            Assert.That(visit.Status, Is.EqualTo(VipVisitStatus.Arriving));
            Assert.That(visit.Requests.Select(request => request.Definition.Id), Is.EqualTo(new[] { "first", "second", "third", "bonus" }));
            Assert.That(visit.Requests.All(request => !request.Completed && request.Quality == 0), Is.True);
            Assert.That(vip.Capture().Current.Requests.Length, Is.EqualTo(4));
        }

        [Test]
        public void AcceptingTheSameVisitTwiceDoesNotCreateASecondVisit()
        {
            var vip = Offered(out var id);
            Assert.That(vip.TryAccept(id), Is.True);
            var afterFirst = vip.Capture();

            Assert.That(vip.TryAccept(id), Is.False);
            Assert.That(vip.RefreshAvailability(10), Is.False);
            Assert.That(vip.Capture().VisitsCreated, Is.EqualTo(afterFirst.VisitsCreated));
            Assert.That(vip.Current.VisitId, Is.EqualTo(id));
        }

        [Test]
        public void MaybeLaterHidesTheOfferUntilThePostponementEnds()
        {
            var vip = Offered(out var id, rules: VipTestFixtures.Rules(postpone: 2));

            Assert.That(vip.TryPostpone(id, claimedWaves: 1), Is.True);
            Assert.That(vip.Current.Status, Is.EqualTo(VipVisitStatus.Postponed));
            Assert.That(vip.Current.AvailableAgainAtWave, Is.EqualTo(3));
            Assert.That(vip.TryAccept(id), Is.False, "A postponed visit cannot start.");
            Assert.That(vip.Advance(1000), Is.False);

            Assert.That(vip.RefreshAvailability(2), Is.False);
            Assert.That(vip.RefreshAvailability(3), Is.True);
            Assert.That(vip.Current.Status, Is.EqualTo(VipVisitStatus.Available));
            Assert.That(vip.Current.VisitId, Is.EqualTo(id), "The same visit returns. No new one is created.");
        }

        [Test]
        public void DeclineClosesTheVisitAndTheNextOfferIsANewVisit()
        {
            var vip = Offered(out var id, rules: VipTestFixtures.Rules(between: 2));

            Assert.That(vip.TryDecline(id, claimedWaves: 1), Is.True);
            Assert.That(vip.Current, Is.Null);
            Assert.That(vip.History.Single().Outcome, Is.EqualTo(VipVisitOutcome.Declined));

            Assert.That(vip.RefreshAvailability(2), Is.False);
            Assert.That(vip.RefreshAvailability(3), Is.True);
            Assert.That(vip.Current.VisitId, Is.Not.EqualTo(id));
            Assert.That(vip.Current.GuestType, Is.EqualTo(VipGuestType.WeddingCouple), "VIP types follow the configured order.");
        }

        [Test]
        public void UnansweredOfferExpiresAfterTheConfiguredWaves()
        {
            var vip = Offered(out var id, rules: VipTestFixtures.Rules(expires: 2));
            Assert.That(vip.Current.OfferExpiresAtWave, Is.EqualTo(3));

            Assert.That(vip.RefreshAvailability(2), Is.False);
            Assert.That(vip.RefreshAvailability(3), Is.True);
            Assert.That(vip.Current, Is.Null);
            Assert.That(vip.History.Single().Outcome, Is.EqualTo(VipVisitOutcome.Expired));
            Assert.That(vip.TryAccept(id), Is.False);
        }

        [Test]
        public void InvalidTransitionsAreRejected()
        {
            var vip = Offered(out var id, VipTestFixtures.Content(arrivalNotice: 5));
            Assert.That(vip.TryFinish(id), Is.False, "An offer cannot be finished.");
            Assert.That(vip.TryCloseResult(id, 1), Is.False);
            Assert.That(vip.TryStartRequest(id, "first", VipTestFixtures.FullResort()), Is.False);
            Assert.That(vip.TryAccept("someone-else"), Is.False, "Stale visit ids are rejected.");

            Assert.That(vip.TryAccept(id), Is.True);
            Assert.That(vip.TryPostpone(id, 1), Is.False);
            Assert.That(vip.TryDecline(id, 1), Is.False);
            Assert.That(vip.TryStartRequest(id, "first", VipTestFixtures.FullResort()), Is.False, "Requests wait until the VIP has arrived.");
            Assert.That(vip.TryFinish(id), Is.False);
            Assert.That(vip.LastError, Is.Not.Empty);
        }

        [Test]
        public void VisitCompletesWithAllRequestsSatisfied()
        {
            var vip = ActiveVisit(out var id);
            Assert.That(vip.StartReadyRequests(id, VipTestFixtures.FullResort()), Is.EqualTo(4), vip.LastError);
            vip.Advance(10);

            Assert.That(vip.TryFinish(id), Is.True);

            var result = vip.Result;
            Assert.That(result.VisitId, Is.EqualTo(id));
            Assert.That(result.EndReason, Is.EqualTo(VipVisitEndReason.Finished));
            Assert.That(result.CompletedMainRequests, Is.EqualTo(3));
            Assert.That(result.BonusCompleted, Is.True);
            Assert.That(result.AllRequestsCompleted, Is.True);
            Assert.That(result.Requests.All(request => request.Quality == 1), Is.True, "A fully prepared resort reaches full quality.");
        }

        [Test]
        public void VisitCompletesWithUnmetRequests()
        {
            var vip = ActiveVisit(out var id);
            VipTestFixtures.Serve(vip, id, "second");
            Assert.That(vip.TryStartRequest(id, "third", VipTestFixtures.FullResort()), Is.True);

            Assert.That(vip.TryFinish(id), Is.True, "Unfinished requests never block completion.");
            Assert.That(vip.Current.Requests.Any(request => request.InProgress), Is.False, "Processing stops with the visit.");

            var result = vip.Result;
            Assert.That(result.CompletedMainRequests, Is.EqualTo(1));
            Assert.That(result.BonusCompleted, Is.False);
            Assert.That(result.AllRequestsCompleted, Is.False);
            Assert.That(vip.TryFinish(id), Is.False, "Completion happens only once.");
        }

        [Test]
        public void VisitCompletesWhenItsTimeRunsOut()
        {
            var vip = ActiveVisit(out var id);

            Assert.That(vip.Advance(119), Is.False);
            Assert.That(vip.Advance(5), Is.True);

            Assert.That(vip.Status, Is.EqualTo(VipVisitStatus.Completed));
            Assert.That(vip.Result.EndReason, Is.EqualTo(VipVisitEndReason.TimeExpired));
            Assert.That(vip.Advance(10), Is.False, "A completed visit does not complete again.");
        }

        [Test]
        public void RequestsCannotStartTwiceOrAfterCompletion()
        {
            var vip = ActiveVisit(out var id);
            var resort = VipTestFixtures.FullResort();

            Assert.That(vip.TryStartRequest(id, "first", resort), Is.True);
            Assert.That(vip.TryStartRequest(id, "first", resort), Is.False, "An in-progress request cannot start again.");
            Assert.That(vip.TryStartRequest(id, "unknown", resort), Is.False);
            vip.Advance(10);
            Assert.That(vip.TryStartRequest(id, "first", resort), Is.False, "A completed request cannot start again.");
        }

        [Test]
        public void ClosingAResultFreesTheSlotForTheNextOffer()
        {
            var vip = ActiveVisit(out var id);
            Assert.That(vip.TryFinish(id), Is.True);
            Assert.That(vip.RefreshAvailability(5), Is.False, "No new offer while a result is open.");

            Assert.That(vip.TryCloseResult(id, claimedWaves: 5), Is.True);
            Assert.That(vip.History.Single().Outcome, Is.EqualTo(VipVisitOutcome.Completed));
            Assert.That(vip.TryCloseResult(id, 5), Is.False);
            Assert.That(vip.RefreshAvailability(6), Is.True);
        }

        [Test]
        public void ActiveVisitRestoresWithoutDuplication()
        {
            var vip = ActiveVisit(out var id);
            VipTestFixtures.Serve(vip, id, "third");
            vip.Advance(20);

            var restored = VipTestFixtures.Manager(VipTestFixtures.Content(arrivalNotice: 0), saved: vip.Capture());

            Assert.That(restored.RefreshAvailability(10), Is.False);
            Assert.That(restored.Current.VisitId, Is.EqualTo(id));
            Assert.That(restored.Current.Status, Is.EqualTo(VipVisitStatus.Active));
            Assert.That(restored.Current.VisitSecondsRemaining, Is.EqualTo(90));
            Assert.That(restored.Current.Requests.Single(request => request.Completed).Definition.Id, Is.EqualTo("third"));
            Assert.That(restored.Capture().VisitsCreated, Is.EqualTo(1));
        }

        [Test]
        public void CompletedVisitRestoresWithoutCompletingAgain()
        {
            var vip = ActiveVisit(out var id);
            Assert.That(vip.TryFinish(id), Is.True);

            var restored = VipTestFixtures.Manager(VipTestFixtures.Content(arrivalNotice: 0), saved: vip.Capture());

            Assert.That(restored.Status, Is.EqualTo(VipVisitStatus.Completed));
            Assert.That(restored.Advance(1000), Is.False);
            Assert.That(restored.TryFinish(id), Is.False);
            Assert.That(restored.Result.VisitId, Is.EqualTo(id));
        }

        [Test]
        public void MissingSaveDataLoadsAsFreshState()
        {
            var vip = VipTestFixtures.Manager(saved: new VipVisitSaveData { Current = null, History = null });

            Assert.That(vip.Current, Is.Null);
            Assert.That(vip.RefreshAvailability(1), Is.True);
        }

        [Test]
        public void CorruptSaveDataIsRejected()
        {
            var vip = ActiveVisit(out _);
            var wrongId = vip.Capture();
            wrongId.Current.VisitId = "forged";
            var reusedId = vip.Capture();
            reusedId.History.Add(new VipVisitRecord { VisitId = reusedId.Current.VisitId, Outcome = VipVisitOutcome.Declined });
            var badQuality = vip.Capture();
            badQuality.Current.Requests[0].Quality = 0.5;
            var unknownStatus = vip.Capture();
            unknownStatus.Current.Status = (VipVisitStatus)77;

            foreach (var corrupt in new[] { wrongId, reusedId, badQuality, unknownStatus })
                Assert.Throws<InvalidDataException>(() => VipTestFixtures.Manager(VipTestFixtures.Content(arrivalNotice: 0), saved: corrupt));
        }

        [Test]
        public void VisitThatNoLongerMatchesContentIsClosedWithoutAResult()
        {
            var vip = ActiveVisit(out var id);
            var changedContent = VipTestFixtures.Content(arrivalNotice: 0);
            changedContent.Guests[0].Requests[0].Id = "renamed";

            var restored = VipTestFixtures.Manager(changedContent, saved: vip.Capture());

            Assert.That(restored.Current, Is.Null);
            Assert.That(restored.Result, Is.Null);
            Assert.That(restored.History.Single().VisitId, Is.EqualTo(id));
            Assert.That(restored.History.Single().Outcome, Is.EqualTo(VipVisitOutcome.ContentChanged));
        }

        [Test]
        public void AuthoredAssetProvidesValidVisitRules()
        {
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<ResortVipConfig>("Assets/_ResortEmpire/Data/Vip/PlaceholderVipGuests.asset");

            var rules = asset.CreateRuntimeVisitRules();
            var vip = new VipVisitManager(asset.CreateRuntimeConfig(), rules, VipTestFixtures.Profile, null);

            Assert.That(rules.GuestOrder.Distinct().Count(), Is.EqualTo(4), "Every VIP type is offered.");
            Assert.That(vip.RefreshAvailability(rules.FirstOfferAfterWave), Is.True);
            Assert.That(vip.Current.Status, Is.EqualTo(VipVisitStatus.Available));
        }

        [Test]
        public void InvalidRulesAreRejected()
        {
            var content = VipTestFixtures.Content();
            Assert.Throws<ArgumentException>(() => VipTestFixtures.Rules(postpone: 0).Validate(content));
            Assert.Throws<ArgumentException>(() => VipTestFixtures.Rules(firstOffer: -1).Validate(content));
            Assert.Throws<ArgumentException>(() => VipTestFixtures.Rules(expires: -1).Validate(content));
            var noOrder = VipTestFixtures.Rules();
            noOrder.GuestOrder = Array.Empty<VipGuestType>();
            Assert.Throws<ArgumentException>(() => noOrder.Validate(content));
            var unsetGuest = VipTestFixtures.Rules();
            unsetGuest.GuestOrder = new[] { VipGuestType.Unset };
            Assert.Throws<ArgumentException>(() => unsetGuest.Validate(content));
        }
    }

    public sealed class VipVisitRuntimeTests
    {
        private static ResortProgressionRuntime Game(TestProgressionPersistence disk, bool withVip = true, int firstOffer = 1) =>
            new ResortProgressionRuntime(EconomyTestFixtures.Config(), disk,
                withVip ? VipTestFixtures.Content(arrivalNotice: 0) : null, withVip ? VipTestFixtures.Rules(firstOffer) : null);

        private static string OfferAfterFirstWave(ResortProgressionRuntime game)
        {
            Assert.That(game.CurrentVipVisit, Is.Null);
            EconomyTestFixtures.FinishWaves(game, 1);
            Assert.That(game.CurrentVipVisit?.Status, Is.EqualTo(VipVisitStatus.Available));
            return game.CurrentVipVisit.VisitId;
        }

        [Test]
        public void WaveClaimMakesAVisitAvailableAndSavesIt()
        {
            var disk = new TestProgressionPersistence();
            using var game = Game(disk);
            VipVisitSnapshot published = null;
            game.VipVisitChanged += visit => published = visit;

            var id = OfferAfterFirstWave(game);

            Assert.That(published?.VisitId, Is.EqualTo(id));
            Assert.That(disk.Data.Vip.Current.VisitId, Is.EqualTo(id));
            Assert.That(disk.Data.Vip.Current.Status, Is.EqualTo(VipVisitStatus.Available));
            Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.AWAITING_WAVE), "An offer does not change the wave lifecycle.");
        }

        [Test]
        public void PostponeAndDeclineKeepProgressAndResources()
        {
            var disk = new TestProgressionPersistence();
            using var game = Game(disk);
            var id = OfferAfterFirstWave(game);

            Assert.That(game.TryPostponeVipVisit(id), Is.True, game.LastCommandError);
            Assert.That(game.CurrentVipVisit.Status, Is.EqualTo(VipVisitStatus.Postponed));
            EconomyTestFixtures.FinishWaves(game, 1);
            Assert.That(game.CurrentVipVisit.Status, Is.EqualTo(VipVisitStatus.Available));
            var resources = game.Resources;
            var claimed = game.ClaimedWaves;

            Assert.That(game.TryDeclineVipVisit(id), Is.True, game.LastCommandError);

            Assert.That(game.CurrentVipVisit, Is.Null);
            Assert.That(game.Resources, Is.EqualTo(resources));
            Assert.That(game.ClaimedWaves, Is.EqualTo(claimed));
            Assert.That(disk.Data.ClaimedWaves, Is.EqualTo(claimed));
            Assert.That(disk.Data.Coins, Is.EqualTo(resources.Coins));
            Assert.That(disk.Data.Vip.History.Single().Outcome, Is.EqualTo(VipVisitOutcome.Declined));
        }

        [Test]
        public void AcceptingDuringAnActiveWaveKeepsTheWaveRunning()
        {
            var disk = new TestProgressionPersistence();
            using var game = Game(disk);
            var id = OfferAfterFirstWave(game);
            Assert.That(game.TryStartWave(), Is.True, game.LastCommandError);
            game.Waves.Advance(3);
            game.Waves.Advance(2);
            Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            var waveId = game.Waves.CurrentWaveId;
            var clock = game.Clock.CurrentTime;

            Assert.That(game.TryAcceptVipVisit(id), Is.True, game.LastCommandError);

            Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(game.Waves.CurrentWaveId, Is.EqualTo(waveId));
            Assert.That(game.Clock.CurrentTime, Is.EqualTo(clock));
            Assert.That(disk.Data.ActiveWave, Is.Not.Null, "The VIP save keeps the active wave checkpoint.");
            Assert.That(disk.Data.ActiveWave.WaveId, Is.EqualTo(waveId));
            Assert.That(disk.Data.Vip.Current.Status, Is.EqualTo(VipVisitStatus.Active));

            game.Waves.Advance(10000);
            Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_COMPLETE), "The wave completes normally.");
            Assert.That(game.CurrentVipVisit.Status, Is.EqualTo(VipVisitStatus.Active), "Wave completion does not touch the VIP visit.");
        }

        [Test]
        public void CompletionIsPublishedOnceAndRestoredWithoutRepeating()
        {
            var disk = new TestProgressionPersistence();
            string id;
            using (var game = Game(disk))
            {
                var completions = 0;
                game.VipVisitCompleted += _ => completions++;
                id = OfferAfterFirstWave(game);
                Assert.That(game.TryAcceptVipVisit(id), Is.True, game.LastCommandError);
                VipTestFixtures.Serve(game, id, "first");

                game.AdvanceVip(500);
                game.AdvanceVip(500);
                Assert.That(game.TryFinishVipVisit(id), Is.False);

                Assert.That(completions, Is.EqualTo(1));
                Assert.That(game.CurrentVipResult.EndReason, Is.EqualTo(VipVisitEndReason.TimeExpired));
                Assert.That(game.CurrentVipResult.CompletedMainRequests, Is.EqualTo(1));
                Assert.That(disk.Data.Vip.Current.Status, Is.EqualTo(VipVisitStatus.Completed));
            }

            using (var restored = Game(disk))
            {
                var completions = 0;
                restored.VipVisitCompleted += _ => completions++;
                restored.AdvanceVip(500);

                Assert.That(completions, Is.Zero);
                Assert.That(restored.CurrentVipVisit.VisitId, Is.EqualTo(id));
                Assert.That(restored.CurrentVipResult.CompletedMainRequests, Is.EqualTo(1));
                Assert.That(restored.TryCloseVipResult(id), Is.True, restored.LastCommandError);
                Assert.That(restored.TryCloseVipResult(id), Is.False);
            }
        }

        [Test]
        public void ActiveVisitRestoresFromTheSave()
        {
            var disk = new TestProgressionPersistence();
            string id;
            using (var game = Game(disk))
            {
                id = OfferAfterFirstWave(game);
                Assert.That(game.TryAcceptVipVisit(id), Is.True);
                VipTestFixtures.Serve(game, id, "bonus");
            }

            using var restored = Game(disk);

            Assert.That(restored.CurrentVipVisit.VisitId, Is.EqualTo(id));
            Assert.That(restored.CurrentVipVisit.Status, Is.EqualTo(VipVisitStatus.Active));
            Assert.That(restored.CurrentVipVisit.Requests.Single(request => request.Completed).Quality, Is.EqualTo(1), "Beach Bar is owned, so no limit.");
            Assert.That(restored.TryAcceptVipVisit(id), Is.False);
            Assert.That(disk.Data.Vip.VisitsCreated, Is.EqualTo(1));
        }

        [Test]
        public void FailedSaveRollsBackTheDecision()
        {
            var disk = new TestProgressionPersistence();
            using var game = Game(disk);
            var id = OfferAfterFirstWave(game);
            disk.FailWrites = true;

            Assert.That(game.TryAcceptVipVisit(id), Is.False);
            Assert.That(game.LastFailureWasPersistence, Is.True);
            Assert.That(game.CurrentVipVisit.Status, Is.EqualTo(VipVisitStatus.Available));

            disk.FailWrites = false;
            Assert.That(game.TryAcceptVipVisit(id), Is.True, game.LastCommandError);
        }

        [Test]
        public void RuntimeWithoutVipConfigurationKeepsSavedVipState()
        {
            var disk = new TestProgressionPersistence();
            using (var game = Game(disk))
            {
                var id = OfferAfterFirstWave(game);
                Assert.That(game.TryAcceptVipVisit(id), Is.True);
            }
            var saved = disk.Data.Vip.Copy();

            using (var withoutVip = Game(disk, withVip: false))
            {
                Assert.That(withoutVip.IsVipEnabled, Is.False);
                Assert.That(withoutVip.TryAcceptVipVisit(saved.Current.VisitId), Is.False);
                EconomyTestFixtures.FinishWaves(withoutVip, 1);
            }

            Assert.That(disk.Data.Vip.Current.VisitId, Is.EqualTo(saved.Current.VisitId));
            Assert.That(disk.Data.Vip.Current.Status, Is.EqualTo(VipVisitStatus.Active));
        }

        [Test]
        public void VipStateSurvivesTheJsonSaveFileAndOldSavesLoad()
        {
            var folder = Path.Combine(Path.GetTempPath(), "resort-vip-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(folder, "slot.json");
            try
            {
                var file = new JsonFileProgressionPersistence(path);
                string id;
                using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), file,
                    VipTestFixtures.Content(arrivalNotice: 0), VipTestFixtures.Rules()))
                {
                    id = OfferAfterFirstWave(game);
                    Assert.That(game.TryAcceptVipVisit(id), Is.True, game.LastCommandError);
                    VipTestFixtures.Serve(game, id, "second");
                }

                using (var restored = new ResortProgressionRuntime(EconomyTestFixtures.Config(), new JsonFileProgressionPersistence(path),
                    VipTestFixtures.Content(arrivalNotice: 0), VipTestFixtures.Rules()))
                {
                    Assert.That(restored.CurrentVipVisit.VisitId, Is.EqualTo(id));
                    Assert.That(restored.CurrentVipVisit.Requests.Single(request => request.Completed).Definition.Id, Is.EqualTo("second"));
                }

                // A save from before VIP visits existed has no "Vip" key. It is the last field, so cut it off.
                var json = UnityEngine.JsonUtility.ToJson(new JsonFileProgressionPersistence(path).Load());
                var vipAt = json.IndexOf(",\"Vip\":", StringComparison.Ordinal);
                Assert.That(vipAt, Is.GreaterThan(0));
                File.WriteAllText(path, json.Substring(0, vipAt) + "}");

                using var legacyGame = new ResortProgressionRuntime(EconomyTestFixtures.Config(), new JsonFileProgressionPersistence(path),
                    VipTestFixtures.Content(arrivalNotice: 0), VipTestFixtures.Rules());
                Assert.That(legacyGame.ClaimedWaves, Is.EqualTo(1));
                Assert.That(legacyGame.CurrentVipVisit.Status, Is.EqualTo(VipVisitStatus.Available), "An old save gets a fresh VIP state.");
                Assert.That(legacyGame.CurrentVipVisit.VisitId, Does.EndWith(":vip:1"));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
    }
}
