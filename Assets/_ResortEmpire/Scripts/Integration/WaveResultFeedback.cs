using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Progression;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>How one service performed during a completed wave.</summary>
    public enum ServiceResultStatus
    {
        /// <summary>No guest waited longer than the patience grace: full satisfaction.</summary>
        Great = 0,
        /// <summary>The average guest was within the grace, but some guests waited longer.</summary>
        Busy = 1,
        /// <summary>The average guest waited past the grace and no Worker was serving.</summary>
        NoWorker = 2,
        /// <summary>The average guest waited past the grace because every seat was taken.</summary>
        Full = 3
    }

    /// <summary>The wave's main queue and whether it waited mostly without a Worker.</summary>
    public readonly struct MainQueueIssue
    {
        public MainQueueIssue(BuildingId buildingId, bool unstaffed)
        {
            BuildingId = buildingId;
            Unstaffed = unstaffed;
        }

        public BuildingId BuildingId { get; }
        public bool Unstaffed { get; }
    }

    /// <summary>One service's waiting data from the wave result, free of save-data types.</summary>
    public readonly struct ServiceOutcome
    {
        public ServiceOutcome(BuildingId buildingId, int servedUnits, double totalWait, double maxWait,
            double capacityWait, double unstaffedWait)
        {
            BuildingId = buildingId;
            ServedUnits = Math.Max(0, servedUnits);
            TotalWait = Math.Max(0d, totalWait);
            MaxWait = Math.Max(0d, maxWait);
            CapacityWait = Math.Max(0d, capacityWait);
            UnstaffedWait = Math.Max(0d, unstaffedWait);
        }

        public BuildingId BuildingId { get; }
        public int ServedUnits { get; }
        public double TotalWait { get; }
        public double MaxWait { get; }
        public double CapacityWait { get; }
        public double UnstaffedWait { get; }
        public double AverageWait => ServedUnits == 0 ? 0d : TotalWait / ServedUnits;
    }

    public readonly struct ServiceResultLine
    {
        public ServiceResultLine(BuildingId buildingId, int servedUnits, double averageWait, ServiceResultStatus status)
        {
            BuildingId = buildingId;
            ServedUnits = servedUnits;
            AverageWait = averageWait;
            Status = status;
        }

        public BuildingId BuildingId { get; }
        public NeedType NeedType => BuildingNeedMapping.GetNeedType(BuildingId);
        public int ServedUnits { get; }
        public double AverageWait { get; }
        public ServiceResultStatus Status { get; }
        public bool HadProblems => Status != ServiceResultStatus.Great;
    }

    /// <summary>
    /// Player-facing service feedback for the Wave Complete screen. It only reads the wave result
    /// and the economy's patience grace, the same threshold the satisfaction score uses, so the
    /// feedback can never disagree with the stars, satisfaction or rewards.
    /// </summary>
    public sealed class WaveResultFeedback
    {
        private WaveResultFeedback(IReadOnlyList<ServiceResultLine> services, string review, string tip)
        {
            Services = services;
            Review = review;
            Tip = tip;
        }

        /// <summary>Every service that had guests this wave, in building order.</summary>
        public IReadOnlyList<ServiceResultLine> Services { get; }
        /// <summary>A short guest quote that reflects the wave's best or worst moment.</summary>
        public string Review { get; }
        /// <summary>One concrete recommendation for the next wave.</summary>
        public string Tip { get; }

        public static WaveResultFeedback FromResult(WaveResult result, double patienceGrace, Func<BuildingId, string> buildingName)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            var outcomes = new List<ServiceOutcome>(result.Waiting.Count);
            foreach (var wait in result.Waiting)
                outcomes.Add(new ServiceOutcome(wait.BuildingId, wait.ServedUnits, wait.TotalWait, wait.MaxWait,
                    wait.CapacityWait, wait.UnstaffedWait));
            var main = result.MainQueue;
            MainQueueIssue? issue = main.HasValue
                ? new MainQueueIssue(main.Value.BuildingId, main.Value.UnstaffedWait >= main.Value.CapacityWait)
                : (MainQueueIssue?)null;
            return Build(outcomes, patienceGrace, result.Stars, result.Perfect, buildingName, issue);
        }

        /// <param name="mainQueue">The wave's main queue as the result reports it. When present, the tip
        /// addresses it, so the recommendation matches the warning and any upgrade offer.</param>
        public static WaveResultFeedback Build(IReadOnlyList<ServiceOutcome> outcomes, double patienceGrace, int stars,
            bool perfect, Func<BuildingId, string> buildingName, MainQueueIssue? mainQueue = null)
        {
            if (outcomes == null) throw new ArgumentNullException(nameof(outcomes));
            if (buildingName == null) throw new ArgumentNullException(nameof(buildingName));
            if (double.IsNaN(patienceGrace) || patienceGrace < 0d)
                throw new ArgumentOutOfRangeException(nameof(patienceGrace));

            var ordered = new List<ServiceOutcome>(outcomes);
            ordered.RemoveAll(outcome => outcome.ServedUnits == 0);
            ordered.Sort((left, right) => left.BuildingId.CompareTo(right.BuildingId));

            var services = new List<ServiceResultLine>(ordered.Count);
            ServiceOutcome? worst = null;
            ServiceResultStatus worstStatus = ServiceResultStatus.Great;
            foreach (var outcome in ordered)
            {
                var status = Classify(outcome, patienceGrace);
                services.Add(new ServiceResultLine(outcome.BuildingId, outcome.ServedUnits, outcome.AverageWait, status));
                if (status == ServiceResultStatus.Great)
                    continue;
                if (!worst.HasValue || Severity(status) > Severity(worstStatus)
                    || (Severity(status) == Severity(worstStatus) && outcome.AverageWait > worst.Value.AverageWait))
                {
                    worst = outcome;
                    worstStatus = status;
                }
            }

            string review;
            string tip;
            if (!worst.HasValue)
            {
                review = perfect || stars >= 5
                    ? "“Perfect stay! We'll tell all our friends.”"
                    : "“Quick service everywhere. What a lovely resort!”";
                tip = "Same plan next wave: every service kept up.";
            }
            else
            {
                var name = buildingName(worst.Value.BuildingId);
                switch (worstStatus)
                {
                    case ServiceResultStatus.NoWorker:
                        review = "“We waited at the " + name + ", but nobody was there to serve us.”";
                        tip = "Move a Worker to the " + name + " before the next wave.";
                        break;
                    case ServiceResultStatus.Full:
                        review = "“The " + name + " was packed. We waited ages.”";
                        tip = "Upgrade the " + name + " for more seats.";
                        break;
                    default:
                        review = "“Lovely stay, but the " + name + " was a little slow.”";
                        tip = "Watch the " + name + " queue next wave.";
                        break;
                }
            }

            if (mainQueue.HasValue)
            {
                var queueName = buildingName(mainQueue.Value.BuildingId);
                tip = mainQueue.Value.Unstaffed
                    ? "Move a Worker to the " + queueName + " before the next wave."
                    : "Upgrade the " + queueName + " for more seats.";
            }

            return new WaveResultFeedback(services.AsReadOnly(), review, tip);
        }

        private static ServiceResultStatus Classify(ServiceOutcome outcome, double grace)
        {
            if (outcome.MaxWait <= grace)
                return ServiceResultStatus.Great;
            if (outcome.AverageWait <= grace)
                return ServiceResultStatus.Busy;
            if (outcome.UnstaffedWait > outcome.CapacityWait)
                return ServiceResultStatus.NoWorker;
            return outcome.CapacityWait > 0d ? ServiceResultStatus.Full : ServiceResultStatus.Busy;
        }

        private static int Severity(ServiceResultStatus status)
        {
            switch (status)
            {
                case ServiceResultStatus.NoWorker:
                case ServiceResultStatus.Full:
                    return 2;
                case ServiceResultStatus.Busy:
                    return 1;
                default:
                    return 0;
            }
        }
    }
}
