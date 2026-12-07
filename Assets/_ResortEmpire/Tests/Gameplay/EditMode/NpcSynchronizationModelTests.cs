using System.Collections.Generic;
using NUnit.Framework;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class TouristOccupancyDirectorTests
    {
        private readonly List<OccupancyDispatch> dispatches = new List<OccupancyDispatch>();
        private readonly List<BuildingId> releases = new List<BuildingId>();
        private readonly Dictionary<BuildingId, int> assigned = new Dictionary<BuildingId, int>();

        [Test]
        public void OccupantsFollowGuestsInServiceCappedByVisibleSeats()
        {
            var director = new TouristOccupancyDirector();
            Plan(director, 20, State(BuildingId.BeachBar, inService: 6, capacity: 4), State(BuildingId.Reception, inService: 1, capacity: 2));

            Assert.That(CountDispatches(BuildingId.BeachBar), Is.EqualTo(4), "The bar shows no more guests than it has stools.");
            Assert.That(CountDispatches(BuildingId.Reception), Is.EqualTo(1));
            Assert.That(releases, Is.Empty);
        }

        [Test]
        public void GuestsAlreadyInServiceWhenTheIslandAppearsArePlacedWhereTheyAre()
        {
            var director = new TouristOccupancyDirector();
            Plan(director, 20, State(BuildingId.Restaurant, inService: 2, capacity: 4));

            Assert.That(dispatches, Has.Count.EqualTo(2));
            foreach (var dispatch in dispatches)
                Assert.That(dispatch.Origin, Is.EqualTo(TouristOrigin.InPlace), "A restored or resumed wave must not replay walks from the pier.");
        }

        [Test]
        public void NewServiceComesFromThePierOrFromTheQueueThatWasWaiting()
        {
            var director = new TouristOccupancyDirector();
            Plan(director, 20, State(BuildingId.Reception, 0, waiting: 0), State(BuildingId.BeachBar, 0, waiting: 2));
            Assert.That(dispatches, Is.Empty);

            Plan(director, 20, State(BuildingId.Reception, 1, waiting: 0), State(BuildingId.BeachBar, 1, waiting: 1));

            Assert.That(Origin(BuildingId.Reception), Is.EqualTo(TouristOrigin.Pier));
            Assert.That(Origin(BuildingId.BeachBar), Is.EqualTo(TouristOrigin.Queue));
        }

        [Test]
        public void FinishedServiceReleasesOccupantsAndRepeatedPlansNeverDuplicate()
        {
            var director = new TouristOccupancyDirector();
            assigned[BuildingId.Pool] = 3;
            Plan(director, 20, State(BuildingId.Pool, inService: 3, capacity: 5));
            Assert.That(dispatches, Is.Empty, "Tourists already assigned are not sent again.");

            Plan(director, 20, State(BuildingId.Pool, inService: 3, capacity: 5));
            Assert.That(dispatches, Is.Empty, "A second notification with the same data changes nothing.");

            Plan(director, 20, State(BuildingId.Pool, inService: 1, capacity: 5));
            Assert.That(releases, Is.EqualTo(new[] { BuildingId.Pool, BuildingId.Pool }));
        }

        [Test]
        public void UnavailableBuildingsAndTheEndOfAWaveSendEveryoneHome()
        {
            var director = new TouristOccupancyDirector();
            assigned[BuildingId.Bungalows] = 2;
            assigned[BuildingId.Restaurant] = 1;
            Plan(director, 20,
                new BuildingServiceState(BuildingId.Bungalows, 2, 0, 2, available: false),
                State(BuildingId.Restaurant, inService: 0));

            Assert.That(releases, Is.EquivalentTo(new[] { BuildingId.Bungalows, BuildingId.Bungalows, BuildingId.Restaurant }));
            Assert.That(dispatches, Is.Empty);
        }

        [Test]
        public void LimitedTouristsAreSharedBetweenBuildingsInTurn()
        {
            var director = new TouristOccupancyDirector();
            Plan(director, 3,
                State(BuildingId.Reception, inService: 2),
                State(BuildingId.Restaurant, inService: 2),
                State(BuildingId.BeachBar, inService: 2));

            Assert.That(dispatches, Has.Count.EqualTo(3));
            Assert.That(CountDispatches(BuildingId.Reception), Is.EqualTo(1));
            Assert.That(CountDispatches(BuildingId.Restaurant), Is.EqualTo(1));
            Assert.That(CountDispatches(BuildingId.BeachBar), Is.EqualTo(1));
        }

        [Test]
        public void ANewWaveStartsFromAFreshObservation()
        {
            var director = new TouristOccupancyDirector();
            Plan(director, 20, State(BuildingId.Reception, 0, waiting: 3));
            Plan(director, 20, waveId: 2, State(BuildingId.Reception, 1, waiting: 0));

            Assert.That(Origin(BuildingId.Reception), Is.EqualTo(TouristOrigin.InPlace),
                "The previous wave's queue must not make a new wave's guests come from a queue.");
        }

        private void Plan(TouristOccupancyDirector director, int free, params BuildingServiceState[] states)
        {
            Plan(director, free, 1, states);
        }

        private void Plan(TouristOccupancyDirector director, int free, int waveId, params BuildingServiceState[] states)
        {
            dispatches.Clear();
            releases.Clear();
            director.Plan(waveId, states, id => assigned.TryGetValue(id, out var count) ? count : 0, free, dispatches, releases);
        }

        private static BuildingServiceState State(BuildingId id, int inService, int waiting = 0, int capacity = 4)
        {
            return new BuildingServiceState(id, inService, waiting, capacity, true);
        }

        private int CountDispatches(BuildingId id)
        {
            var count = 0;
            foreach (var dispatch in dispatches)
                if (dispatch.BuildingId == id)
                    count++;
            return count;
        }

        private TouristOrigin Origin(BuildingId id)
        {
            foreach (var dispatch in dispatches)
                if (dispatch.BuildingId == id)
                    return dispatch.Origin;
            Assert.Fail("No dispatch to " + id);
            return default;
        }
    }

    public sealed class DissatisfiedGuestPlannerTests
    {
        [Test]
        public void OnlyGuestsWhoseScoreDroppedCountAsDissatisfied()
        {
            var records = new[]
            {
                Record(1, BuildingId.Reception, wait: 4d),
                Record(2, BuildingId.Reception, wait: 18d),
                Record(3, BuildingId.Restaurant, wait: 10d),
                Record(4, BuildingId.Restaurant, wait: 25d),
                Record(5, BuildingId.Restaurant, wait: 31d)
            };

            var counts = DissatisfiedGuestPlanner.CountDissatisfied(records, wait => wait <= 10d ? 100d : 50d);

            Assert.That(counts[BuildingId.Reception], Is.EqualTo(1));
            Assert.That(counts[BuildingId.Restaurant], Is.EqualTo(2));
        }

        [Test]
        public void ThePlanUsesTheEconomysOwnSatisfactionFormula()
        {
            var config = EconomyTestFixtures.Config();
            var records = new[] { Record(1, BuildingId.BeachBar, config.PatienceGrace), Record(2, BuildingId.BeachBar, config.PatienceGrace + 0.5d) };

            var plan = DissatisfiedGuestPlanner.Plan(records, config, 6);

            Assert.That(plan, Has.Count.EqualTo(1));
            Assert.That(plan[0].BuildingId, Is.EqualTo(BuildingId.BeachBar));
            Assert.That(plan[0].Count, Is.EqualTo(1), "A guest served exactly at the grace limit kept full satisfaction.");
        }

        [Test]
        public void LargeCountsAreScaledDownKeepingEveryBuildingVisible()
        {
            var counts = new Dictionary<BuildingId, int>
            {
                { BuildingId.Reception, 20 },
                { BuildingId.Restaurant, 9 },
                { BuildingId.Pool, 1 }
            };

            var plan = DissatisfiedGuestPlanner.Plan(counts, 6);

            var total = 0;
            foreach (var departure in plan)
                total += departure.Count;
            Assert.That(total, Is.EqualTo(6));
            Assert.That(plan.Exists(d => d.BuildingId == BuildingId.Pool && d.Count == 1), Is.True, "Every unhappy building shows a guest leaving.");
            Assert.That(plan.Find(d => d.BuildingId == BuildingId.Reception).Count,
                Is.GreaterThan(plan.Find(d => d.BuildingId == BuildingId.Restaurant).Count));
        }

        [Test]
        public void APerfectWaveSendsNobodyHome()
        {
            Assert.That(DissatisfiedGuestPlanner.Plan(new Dictionary<BuildingId, int>(), 6), Is.Empty);
            Assert.That(DissatisfiedGuestPlanner.Plan(new Dictionary<BuildingId, int> { { BuildingId.Reception, 3 } }, 0), Is.Empty);
        }

        private static NeedCompletionRecord Record(long id, BuildingId building, double wait)
        {
            return new NeedCompletionRecord(id, 1, BuildingNeedMapping.GetNeedType(building), building, 0d, wait, wait + 1d);
        }
    }
}
