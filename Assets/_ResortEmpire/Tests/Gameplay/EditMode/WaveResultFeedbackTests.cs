using System.Collections.Generic;
using NUnit.Framework;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class WaveResultFeedbackTests
    {
        private const double Grace = 10d;

        [Test]
        public void EachServiceIsRatedAgainstThePatienceGraceUsedBySatisfaction()
        {
            var report = Build(
                Outcome(BuildingId.Reception, served: 12, total: 24, max: 6),
                Outcome(BuildingId.Restaurant, served: 12, total: 60, max: 14, capacity: 30),
                Outcome(BuildingId.BeachBar, served: 12, total: 240, max: 40, capacity: 200),
                Outcome(BuildingId.Pool, served: 4, total: 80, max: 30, unstaffed: 70));

            Assert.That(Status(report, BuildingId.Reception), Is.EqualTo(ServiceResultStatus.Great), "Nobody waited past the grace.");
            Assert.That(Status(report, BuildingId.Restaurant), Is.EqualTo(ServiceResultStatus.Busy), "Some guests waited longer.");
            Assert.That(Status(report, BuildingId.BeachBar), Is.EqualTo(ServiceResultStatus.Full), "Seats were the cause.");
            Assert.That(Status(report, BuildingId.Pool), Is.EqualTo(ServiceResultStatus.NoWorker), "Missing Worker was the cause.");
        }

        [Test]
        public void ServicesAreListedInBuildingOrderAndOnlyWhenTheyHadGuests()
        {
            var report = Build(
                Outcome(BuildingId.BeachBar, 3, 0, 0),
                Outcome(BuildingId.Bungalows, 0, 0, 0),
                Outcome(BuildingId.Reception, 3, 0, 0));

            Assert.That(report.Services.Count, Is.EqualTo(2));
            Assert.That(report.Services[0].BuildingId, Is.EqualTo(BuildingId.Reception));
            Assert.That(report.Services[1].BuildingId, Is.EqualTo(BuildingId.BeachBar));
            Assert.That(report.Services[0].AverageWait, Is.Zero);
        }

        [Test]
        public void TheReviewQuotesTheWorstServiceAndTheTipAddressesTheMainQueue()
        {
            var report = WaveResultFeedback.Build(new[]
            {
                Outcome(BuildingId.Reception, 12, 12, 2),
                Outcome(BuildingId.BeachBar, 12, 240, 40, capacity: 200)
            }, Grace, 3, false, Name, new MainQueueIssue(BuildingId.BeachBar, false));

            Assert.That(report.Review, Does.Contain("Beach Bar").And.Contain("packed"));
            Assert.That(report.Tip, Is.EqualTo("Upgrade the Beach Bar for more seats."));
        }

        [Test]
        public void AnUnstaffedMainQueueRecommendsMovingAWorker()
        {
            var report = WaveResultFeedback.Build(new[] { Outcome(BuildingId.Restaurant, 12, 300, 45, unstaffed: 280) },
                Grace, 2, false, Name, new MainQueueIssue(BuildingId.Restaurant, true));

            Assert.That(report.Review, Does.Contain("nobody was there"));
            Assert.That(report.Tip, Is.EqualTo("Move a Worker to the Restaurant before the next wave."));
        }

        [Test]
        public void ASmoothWavePraisesTheResortAndKeepsThePlan()
        {
            var perfect = Build(5, true, Outcome(BuildingId.Reception, 12, 0, 0), Outcome(BuildingId.Restaurant, 12, 12, 3));
            Assert.That(perfect.Review, Does.Contain("Perfect stay"));
            Assert.That(perfect.Tip, Does.Contain("Same plan"));
            foreach (var line in perfect.Services)
                Assert.That(line.HadProblems, Is.False);

            var good = Build(4, false, Outcome(BuildingId.Reception, 12, 12, 3));
            Assert.That(good.Review, Does.Contain("Quick service"));
        }

        [Test]
        public void TheReportIsBuiltFromARealWaveResult()
        {
            var config = EconomyTestFixtures.Config();
            using (var runtime = new ResortProgressionRuntime(config, new TestProgressionPersistence()))
            {
                Assert.That(runtime.TryStartWave(), Is.True);
                runtime.Waves.Advance(10000d);
                var result = runtime.CurrentWaveResult;
                Assert.That(result, Is.Not.Null);

                var report = WaveResultFeedback.FromResult(result, config.PatienceGrace, Name);

                var served = 0;
                foreach (var line in report.Services)
                    served += line.ServedUnits;
                Assert.That(served, Is.EqualTo(result.ServedUnits), "Every served guest appears under one service.");
                Assert.That(report.Services.Count, Is.EqualTo(result.Waiting.Count));
                if (result.MainQueue.HasValue)
                    Assert.That(report.Tip, Does.Contain(Name(result.MainQueue.Value.BuildingId)));
            }
        }

        private static WaveResultFeedback Build(params ServiceOutcome[] outcomes)
        {
            return Build(3, false, outcomes);
        }

        private static WaveResultFeedback Build(int stars, bool perfect, params ServiceOutcome[] outcomes)
        {
            return WaveResultFeedback.Build(outcomes, Grace, stars, perfect, Name);
        }

        private static ServiceOutcome Outcome(BuildingId id, int served, double total, double max, double capacity = 0d, double unstaffed = 0d)
        {
            return new ServiceOutcome(id, served, total, max, capacity, unstaffed);
        }

        private static ServiceResultStatus Status(WaveResultFeedback report, BuildingId id)
        {
            foreach (var line in report.Services)
                if (line.BuildingId == id)
                    return line.Status;
            Assert.Fail("No line for " + id);
            return default;
        }

        private static string Name(BuildingId id)
        {
            switch (id)
            {
                case BuildingId.BeachBar: return "Beach Bar";
                default: return id.ToString();
            }
        }
    }
}
