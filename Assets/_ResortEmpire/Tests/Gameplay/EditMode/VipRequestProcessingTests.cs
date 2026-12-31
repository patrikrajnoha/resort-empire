using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.Vip;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class VipRequestProcessingTests
    {
        /// <summary>The bonus request needs 3 Materials. All other test requests need nothing consumable.</summary>
        private static VipContentConfig Content()
        {
            var content = VipTestFixtures.Content(arrivalNotice: 0);
            foreach (var guest in content.Guests) guest.Requests[3].MaterialsRequired = 3;
            return content;
        }

        private static VipVisitManager Active(out string visitId)
        {
            var vip = VipTestFixtures.Manager(Content());
            Assert.That(vip.RefreshAvailability(1), Is.True);
            visitId = vip.Current.VisitId;
            Assert.That(vip.TryAccept(visitId), Is.True, vip.LastError);
            return vip;
        }

        private static VipRequestState Request(VipVisitManager vip, string id) =>
            vip.Current.Requests.Single(request => request.Definition.Id == id);

        private static VipRequestReadinessState State(VipVisitManager vip, string id, VipResortState resort = null) =>
            vip.EvaluateReadiness(resort ?? VipTestFixtures.FullResort()).Get(id).State;

        [Test]
        public void AcceptedVisitInitializesThreeMainAndOneBonusRequestFromItsConfiguration()
        {
            var vip = Active(out _);
            var guest = Content().Get(vip.Current.GuestType);

            Assert.That(vip.Current.Requests.Count(request => !request.Definition.IsBonus), Is.EqualTo(3));
            Assert.That(vip.Current.Requests.Count(request => request.Definition.IsBonus), Is.EqualTo(1));
            Assert.That(vip.Current.Requests.Select(request => request.Definition.Id), Is.EqualTo(guest.Requests.Select(request => request.Id)));
            Assert.That(vip.Current.Requests.Select(request => request.Definition.ProcessingSeconds), Is.EqualTo(guest.Requests.Select(request => request.ProcessingSeconds)));
        }

        [Test]
        public void InitialStatesComeFromConsumablesNotFromTheRoster()
        {
            var vip = Active(out _);
            var emptyResort = new VipResortState(null, null, 0);

            var readiness = vip.EvaluateReadiness(emptyResort);

            Assert.That(readiness.Get("bonus").State, Is.EqualTo(VipRequestReadinessState.Missing), "Its Materials are not paid.");
            Assert.That(readiness.Requests.Where(request => request.RequestId != "bonus").All(request => request.IsReady), Is.True,
                "No buildings and no staff only limit quality.");
            Assert.That(readiness.Requests.All(request => request.IsQualityRestricted), Is.True);
        }

        [Test]
        public void ReadyRequestRunsForItsConfiguredDurationAndCompletes()
        {
            var vip = Active(out var id);

            Assert.That(vip.TryStartRequest(id, "first", VipTestFixtures.FullResort()), Is.True, vip.LastError);
            Assert.That(State(vip, "first"), Is.EqualTo(VipRequestReadinessState.InProgress));
            Assert.That(Request(vip, "first").RemainingSeconds, Is.EqualTo(10));

            Assert.That(vip.Advance(9.5), Is.False);
            Assert.That(Request(vip, "first").Progress, Is.EqualTo(0.95).Within(1e-9));
            Assert.That(vip.Advance(0.5), Is.True);

            Assert.That(State(vip, "first"), Is.EqualTo(VipRequestReadinessState.Completed));
            Assert.That(Request(vip, "first").Quality, Is.EqualTo(1));
        }

        [Test]
        public void RepeatedStartDoesNotRestartOrDuplicateProcessing()
        {
            var vip = Active(out var id);
            var resort = VipTestFixtures.FullResort();
            Assert.That(vip.TryStartRequest(id, "first", resort), Is.True);
            vip.Advance(4);

            Assert.That(vip.TryStartRequest(id, "first", resort), Is.False);
            Assert.That(Request(vip, "first").RemainingSeconds, Is.EqualTo(6), "The running service keeps its time.");
            vip.Advance(6);
            Assert.That(vip.TryStartRequest(id, "first", resort), Is.False, "A completed request cannot start again.");
            Assert.That(vip.LastError, Does.Contain("already completed"));
        }

        [Test]
        public void MissingRequestCannotStartUntilFixed()
        {
            var vip = Active(out var id);
            var poor = VipTestFixtures.FullResort(materials: 2);

            Assert.That(vip.TryStartRequest(id, "bonus", poor), Is.False);
            Assert.That(vip.TryFixRequest(id, "bonus", poor, out var cost), Is.False, "Fix needs 3 Materials.");
            Assert.That(cost, Is.Zero);
            Assert.That(State(vip, "bonus", poor), Is.EqualTo(VipRequestReadinessState.Missing), "A failed Fix changes nothing.");

            var rich = VipTestFixtures.FullResort(materials: 5);
            Assert.That(vip.TryFixRequest(id, "bonus", rich, out cost), Is.True, vip.LastError);
            Assert.That(cost, Is.EqualTo(3));
            Assert.That(State(vip, "bonus", poor), Is.EqualTo(VipRequestReadinessState.Ready), "The paid Materials stay paid.");
            Assert.That(vip.TryFixRequest(id, "bonus", rich, out _), Is.False, "A request is fixed only once.");
            Assert.That(vip.TryStartRequest(id, "bonus", poor), Is.True, vip.LastError);
        }

        [Test]
        public void RosterGapsLimitQualityInsteadOfBlocking()
        {
            var vip = Active(out var id);
            var emptyResort = new VipResortState(null, null, 0);

            Assert.That(vip.TryFixRequest(id, "first", emptyResort.WithMaterials(100), out _), Is.False,
                "Materials cannot buy a missing building or staff.");
            Assert.That(vip.TryStartRequest(id, "first", emptyResort), Is.True, "No Spa and no staff do not block the start.");
            vip.Advance(10);

            Assert.That(Request(vip, "first").Quality, Is.EqualTo(0.5), "The configured unprepared cap applies.");
        }

        [Test]
        public void ServeAllStartsEveryReadyRequestAndSkipsMissingOnes()
        {
            var vip = Active(out var id);
            var resort = VipTestFixtures.FullResort();

            Assert.That(vip.StartReadyRequests(id, resort), Is.EqualTo(3));
            Assert.That(State(vip, "bonus"), Is.EqualTo(VipRequestReadinessState.Missing));
            Assert.That(vip.StartReadyRequests(id, resort), Is.Zero, "Repeated Serve All starts nothing twice.");
            Assert.That(vip.LastError, Is.Not.Empty);

            vip.Advance(10);
            Assert.That(vip.Current.Requests.Count(request => request.Completed), Is.EqualTo(3));
        }

        [Test]
        public void RequestsProgressIndependently()
        {
            var vip = Active(out var id);
            var resort = VipTestFixtures.FullResort();
            Assert.That(vip.TryStartRequest(id, "first", resort), Is.True);
            vip.Advance(5);
            Assert.That(vip.TryStartRequest(id, "second", resort), Is.True);

            vip.Advance(5);

            Assert.That(Request(vip, "first").Completed, Is.True);
            Assert.That(Request(vip, "second").InProgress, Is.True);
            Assert.That(Request(vip, "second").RemainingSeconds, Is.EqualTo(5));
        }

        [Test]
        public void SpeedUpShortensTheRemainingTimeOnce()
        {
            var vip = Active(out var id);
            Assert.That(vip.TrySpeedUpRequest(id, "first", 0.5), Is.False, "Only an in-progress request can be sped up.");
            Assert.That(vip.TryStartRequest(id, "first", VipTestFixtures.FullResort()), Is.True);
            vip.Advance(2);

            Assert.That(vip.TrySpeedUpRequest(id, "first", 0.5), Is.True, vip.LastError);
            Assert.That(Request(vip, "first").RemainingSeconds, Is.EqualTo(4));
            Assert.That(Request(vip, "first").SpedUp, Is.True);
            Assert.That(vip.TrySpeedUpRequest(id, "first", 0.5), Is.False);
            Assert.That(vip.TrySpeedUpRequest(id, "second", 1.5), Is.False, "An invalid effect is rejected.");
        }

        [Test]
        public void EndingTheVisitStopsUnfinishedProcessing()
        {
            var vip = Active(out var id);
            Assert.That(vip.TryStartRequest(id, "first", VipTestFixtures.FullResort()), Is.True);
            vip.Advance(115);
            Assert.That(vip.TryStartRequest(id, "second", VipTestFixtures.FullResort()), Is.True);

            vip.Advance(10);

            Assert.That(vip.Status, Is.EqualTo(VipVisitStatus.Completed));
            Assert.That(Request(vip, "first").Completed, Is.True);
            Assert.That(Request(vip, "second").Completed, Is.False, "Only 5 of its 10 seconds fit in the visit.");
            Assert.That(Request(vip, "second").InProgress, Is.False);
            Assert.That(vip.Result.CompletedMainRequests, Is.EqualTo(1));
        }

        [Test]
        public void RequestsInDifferentStatesSaveAndRestore()
        {
            var vip = Active(out var id);
            var resort = VipTestFixtures.FullResort(materials: 5);
            VipTestFixtures.Serve(vip, id, "first", resort);
            Assert.That(vip.TryStartRequest(id, "second", resort), Is.True);
            vip.Advance(3);
            Assert.That(vip.TryFixRequest(id, "bonus", resort, out _), Is.True);

            var restored = VipTestFixtures.Manager(Content(), saved: vip.Capture());

            Assert.That(State(restored, "first"), Is.EqualTo(VipRequestReadinessState.Completed));
            Assert.That(State(restored, "second"), Is.EqualTo(VipRequestReadinessState.InProgress));
            Assert.That(Request(restored, "second").RemainingSeconds, Is.EqualTo(7));
            Assert.That(State(restored, "third"), Is.EqualTo(VipRequestReadinessState.Ready));
            Assert.That(State(restored, "bonus", VipTestFixtures.FullResort()), Is.EqualTo(VipRequestReadinessState.Ready));
            Assert.That(restored.TryStartRequest(id, "first", resort), Is.False, "A completed request is not restarted.");
            Assert.That(restored.TryFixRequest(id, "bonus", resort, out _), Is.False, "A Fix is not repeated.");
        }

        [Test]
        public void ContradictoryRequestProgressIsRejected()
        {
            var vip = Active(out var id);
            Assert.That(vip.TryStartRequest(id, "first", VipTestFixtures.FullResort()), Is.True);
            var corrupt = vip.Capture();
            corrupt.Current.Requests[0].Completed = true;
            var negative = vip.Capture();
            negative.Current.Requests[0].RemainingSeconds = -1;

            Assert.Throws<System.IO.InvalidDataException>(() => VipTestFixtures.Manager(Content(), saved: corrupt));
            Assert.Throws<System.IO.InvalidDataException>(() => VipTestFixtures.Manager(Content(), saved: negative));
        }
    }

    public sealed class VipRequestProcessingRuntimeTests
    {
        private static VipContentConfig Content()
        {
            var content = VipTestFixtures.Content(arrivalNotice: 0);
            foreach (var guest in content.Guests) guest.Requests[3].MaterialsRequired = 3;
            return content;
        }

        private static ResortProgressionRuntime Game(TestProgressionPersistence disk) =>
            new ResortProgressionRuntime(EconomyTestFixtures.Config(), disk, Content(), VipTestFixtures.Rules());

        /// <summary>Plays the first wave, saves the given Materials into the profile and reloads it with an accepted visit.</summary>
        private static ResortProgressionRuntime AcceptedVisit(TestProgressionPersistence disk, int materials, out string visitId)
        {
            using (var setup = Game(disk))
            {
                EconomyTestFixtures.FinishWaves(setup, 1);
                visitId = setup.CurrentVipVisit.VisitId;
                Assert.That(setup.TryAcceptVipVisit(visitId), Is.True, setup.LastCommandError);
            }
            disk.Data.Materials = materials;
            disk.Data.Energy = 0;
            return Game(disk);
        }

        [Test]
        public void FixSpendsMaterialsAndSavesThemTogetherWithTheRequest()
        {
            var disk = new TestProgressionPersistence();
            using var game = AcceptedVisit(disk, materials: 5, out var id);
            var transactions = new List<ProgressionTransaction>();
            game.TransactionCommitted += transactions.Add;

            Assert.That(game.TryFixVipRequest(id, "bonus"), Is.True, game.LastCommandError);

            Assert.That(game.Materials, Is.EqualTo(2));
            Assert.That(disk.Data.Materials, Is.EqualTo(2));
            Assert.That(disk.Data.Vip.Current.Requests.Single(request => request.RequestId == "bonus").Fixed, Is.True);
            Assert.That(game.EvaluateVipReadiness().Get("bonus").IsReady, Is.True);
            Assert.That(transactions.Single().Kind, Is.EqualTo(ProgressionTransactionKind.VipRequestFixed));
            Assert.That(transactions.Single().MaterialsBefore, Is.EqualTo(5));
            Assert.That(transactions.Single().MaterialsAfter, Is.EqualTo(2));
        }

        [Test]
        public void FixWithTooFewMaterialsChangesNothing()
        {
            var disk = new TestProgressionPersistence();
            using var game = AcceptedVisit(disk, materials: 2, out var id);

            Assert.That(game.TryFixVipRequest(id, "bonus"), Is.False);

            Assert.That(game.LastCommandError, Does.Contain("3 Materials"));
            Assert.That(game.Materials, Is.EqualTo(2));
            Assert.That(game.EvaluateVipReadiness().Get("bonus").State, Is.EqualTo(VipRequestReadinessState.Missing));
        }

        [Test]
        public void FailedSaveDuringFixKeepsMaterialsAndReadiness()
        {
            var disk = new TestProgressionPersistence();
            using (var game = AcceptedVisit(disk, materials: 5, out var id))
            {
                disk.FailWrites = true;
                Assert.That(game.TryFixVipRequest(id, "bonus"), Is.False);
                Assert.That(game.LastFailureWasPersistence, Is.True);
                Assert.That(game.Materials, Is.EqualTo(5));
                Assert.That(game.EvaluateVipReadiness().Get("bonus").State, Is.EqualTo(VipRequestReadinessState.Missing));

                disk.FailWrites = false;
                Assert.That(game.TryFixVipRequest(id, "bonus"), Is.True, game.LastCommandError);
            }

            using var restored = Game(disk);
            var visitId = restored.CurrentVipVisit.VisitId;
            Assert.That(restored.Materials, Is.EqualTo(2), "The Fix was charged exactly once.");
            Assert.That(restored.TryFixVipRequest(visitId, "bonus"), Is.False);
            Assert.That(restored.Materials, Is.EqualTo(2));
        }

        [Test]
        public void SpeedUpSpendsEnergyAndShortensProcessing()
        {
            var disk = new TestProgressionPersistence();
            using var game = AcceptedVisit(disk, materials: 0, out var id);
            Assert.That(game.TryStartVipRequest(id, "first"), Is.True, game.LastCommandError);
            Assert.That(game.TrySpeedUpVipRequest(id, "first"), Is.False, "Not enough Energy.");
            Assert.That(game.TryDebugAddResources(0, game.VipSpeedUpCost), Is.True, game.LastCommandError);

            Assert.That(game.TrySpeedUpVipRequest(id, "first"), Is.True, game.LastCommandError);

            Assert.That(game.Resources.Energy, Is.Zero);
            Assert.That(disk.Data.Energy, Is.Zero);
            Assert.That(game.CurrentVipVisit.Requests.Single(request => request.Definition.Id == "first").RemainingSeconds, Is.EqualTo(5));
            game.AdvanceVip(5);
            Assert.That(game.EvaluateVipReadiness().Get("first").State, Is.EqualTo(VipRequestReadinessState.Completed));
        }

        [Test]
        public void FinishedRequestsAreReportedOnceAndNotRepeatedAfterLoading()
        {
            var disk = new TestProgressionPersistence();
            var reported = new List<string>();
            using (var game = AcceptedVisit(disk, materials: 0, out var id))
            {
                game.VipRequestCompleted += (visit, request) => reported.Add(visit + "/" + request.Definition.Id);
                Assert.That(game.TryServeAllVipRequests(id), Is.True, game.LastCommandError);
                Assert.That(game.TryServeAllVipRequests(id), Is.False, "Nothing else is ready.");
                game.AdvanceVip(10);
                game.AdvanceVip(10);

                Assert.That(reported, Is.EquivalentTo(new[] { id + "/first", id + "/second", id + "/third" }));
                Assert.That(disk.Data.Vip.Current.Requests.Count(request => request.Completed), Is.EqualTo(3));
            }

            using var restored = Game(disk);
            restored.VipRequestCompleted += (visit, request) => reported.Add("again");
            restored.AdvanceVip(10);
            Assert.That(reported, Has.Count.EqualTo(3));
            Assert.That(restored.EvaluateVipReadiness().Requests.Count(request => request.State == VipRequestReadinessState.Completed), Is.EqualTo(3));
        }

        [Test]
        public void InProgressRequestRestoresWithItsRemainingTime()
        {
            var disk = new TestProgressionPersistence();
            string id;
            using (var game = AcceptedVisit(disk, materials: 0, out id))
            {
                Assert.That(game.TryStartVipRequest(id, "second"), Is.True, game.LastCommandError);
                game.AdvanceVip(4);
                Assert.That(game.TrySaveProgress(), Is.True, game.LastCommandError);
            }

            using var restored = Game(disk);

            Assert.That(restored.EvaluateVipReadiness().Get("second").State, Is.EqualTo(VipRequestReadinessState.InProgress));
            Assert.That(restored.CurrentVipVisit.Requests.Single(request => request.Definition.Id == "second").RemainingSeconds, Is.EqualTo(6));
            Assert.That(restored.TryStartVipRequest(id, "second"), Is.False);
        }

        [Test]
        public void ProcessingDuringAWaveLeavesTheWaveAndWorkersAlone()
        {
            var disk = new TestProgressionPersistence();
            using var game = AcceptedVisit(disk, materials: 5, out var id);
            Assert.That(game.TryStartWave(), Is.True, game.LastCommandError);
            game.Waves.Advance(3);
            game.Waves.Advance(2);
            Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            var workers = game.Workers.Assignments.Select(worker => worker.BuildingId).ToArray();
            var clock = game.Clock.CurrentTime;

            Assert.That(game.TryFixVipRequest(id, "bonus"), Is.True, game.LastCommandError);
            Assert.That(game.TryServeAllVipRequests(id), Is.True, game.LastCommandError);
            game.AdvanceVip(10);

            Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(game.Clock.CurrentTime, Is.EqualTo(clock), "VIP time does not move the wave clock.");
            Assert.That(game.Workers.Assignments.Select(worker => worker.BuildingId), Is.EqualTo(workers));
            Assert.That(disk.Data.ActiveWave, Is.Not.Null, "VIP saves keep the active wave.");
            Assert.That(disk.Data.Materials, Is.EqualTo(2));
            Assert.That(game.EvaluateVipReadiness().Requests.All(request => request.State == VipRequestReadinessState.Completed), Is.True);
        }
    }
}
