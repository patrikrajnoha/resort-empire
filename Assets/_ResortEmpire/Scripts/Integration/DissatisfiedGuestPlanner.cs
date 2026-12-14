using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Progression;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>How many unhappy guests to show leaving from one building after a wave.</summary>
    public readonly struct GuestDeparture
    {
        public GuestDeparture(BuildingId buildingId, int count)
        {
            BuildingId = buildingId;
            Count = count;
        }

        public BuildingId BuildingId { get; }
        public int Count { get; }
    }

    /// <summary>
    /// Presentation-only plan for guests who visibly leave the resort after a wave. A guest is
    /// dissatisfied when the wave's own satisfaction formula scored their wait below full marks,
    /// so the departures match the final results. The plan never changes scores or rewards.
    /// </summary>
    public static class DissatisfiedGuestPlanner
    {
        /// <summary>Counts dissatisfied guests per building from the wave's completion records.</summary>
        public static Dictionary<BuildingId, int> CountDissatisfied(
            IReadOnlyList<NeedCompletionRecord> records,
            Func<double, double> unitScore)
        {
            if (records == null) throw new ArgumentNullException(nameof(records));
            if (unitScore == null) throw new ArgumentNullException(nameof(unitScore));

            var counts = new Dictionary<BuildingId, int>();
            foreach (var record in records)
            {
                if (unitScore(record.WaitingDuration) >= 100d)
                    continue;

                counts.TryGetValue(record.BuildingId, out var count);
                counts[record.BuildingId] = count + 1;
            }

            return counts;
        }

        /// <summary>
        /// Scales the dissatisfied counts down to at most <paramref name="maxVisible"/> walkers, keeping
        /// each building's share (largest remainder) and showing at least one for every building that
        /// had unhappy guests while room remains. Ordered by building, so the result is stable.
        /// </summary>
        public static List<GuestDeparture> Plan(IReadOnlyDictionary<BuildingId, int> dissatisfied, int maxVisible)
        {
            if (dissatisfied == null) throw new ArgumentNullException(nameof(dissatisfied));

            var buildings = new List<BuildingId>();
            var total = 0;
            foreach (var pair in dissatisfied)
            {
                if (pair.Value <= 0)
                    continue;
                buildings.Add(pair.Key);
                total += pair.Value;
            }

            buildings.Sort();
            var result = new List<GuestDeparture>();
            if (total == 0 || maxVisible <= 0)
                return result;

            var budget = Math.Min(total, maxVisible);
            var shares = new int[buildings.Count];
            var remainders = new double[buildings.Count];
            var assigned = 0;
            for (var index = 0; index < buildings.Count; index++)
            {
                var exact = (double)dissatisfied[buildings[index]] * budget / total;
                shares[index] = (int)Math.Floor(exact);
                remainders[index] = exact - shares[index];
                assigned += shares[index];
            }

            // Every building with unhappy guests gets one walker before any building gets extras.
            for (var index = 0; index < buildings.Count && assigned < budget; index++)
            {
                if (shares[index] > 0)
                    continue;
                shares[index] = 1;
                remainders[index] = -1d;
                assigned++;
            }

            while (assigned < budget)
            {
                var best = -1;
                for (var index = 0; index < buildings.Count; index++)
                {
                    if (shares[index] >= dissatisfied[buildings[index]])
                        continue;
                    if (best < 0 || remainders[index] > remainders[best])
                        best = index;
                }

                if (best < 0)
                    break;
                shares[best]++;
                remainders[best] = -1d;
                assigned++;
            }

            for (var index = 0; index < buildings.Count; index++)
            {
                if (shares[index] > 0)
                    result.Add(new GuestDeparture(buildings[index], shares[index]));
            }

            return result;
        }

        /// <summary>Convenience overload using the economy's own unit score.</summary>
        public static List<GuestDeparture> Plan(
            IReadOnlyList<NeedCompletionRecord> records,
            ProgressionConfig config,
            int maxVisible)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            var calculator = new WaveRewardCalculator(config);
            return Plan(CountDissatisfied(records, calculator.CalculateUnitScore), maxVisible);
        }
    }
}
