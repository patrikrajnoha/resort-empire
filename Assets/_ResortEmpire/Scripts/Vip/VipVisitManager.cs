using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ResortEmpire.Gameplay.Vip
{
    /// <summary>
    /// Runs the lifecycle of optional VIP visits. It is kept apart from the regular wave state machine
    /// and from aggregate guest needs. Request processing reports finished requests through
    /// <see cref="TryRecordRequestCompleted"/>. The manager changes only its own state. The owner
    /// persists <see cref="Capture"/> and rolls back with <see cref="Restore"/> when saving fails.
    /// </summary>
    public sealed class VipVisitManager
    {
        private readonly VipContentConfig content;
        private readonly VipVisitRules rules;
        private readonly string profileId;
        private VipVisitSaveData data;

        public VipVisitManager(VipContentConfig content, VipVisitRules rules, string profileId, VipVisitSaveData saved)
        {
            this.content = (content ?? throw new ArgumentNullException(nameof(content))).Copy();
            (rules ?? throw new ArgumentNullException(nameof(rules))).Validate(this.content);
            this.rules = rules.Copy();
            if (string.IsNullOrWhiteSpace(profileId)) throw new ArgumentException("A profile id is required.", nameof(profileId));
            this.profileId = profileId;
            data = Load(saved);
        }

        public VipVisitStatus Status => data.Current.Status;
        public string LastError { get; private set; }

        /// <summary>The current visit, or null when no visit is offered or running.</summary>
        public VipVisitSnapshot Current => Status == VipVisitStatus.None
            ? null
            : new VipVisitSnapshot(data.Current, content.Get(data.Current.GuestType),
                rules.OfferExpiresAfterWaves > 0 ? data.Current.OfferedAtWave + rules.OfferExpiresAfterWaves : 0);

        /// <summary>The final data of a completed visit, or null.</summary>
        public VipVisitResult Result => Status == VipVisitStatus.Completed ? new VipVisitResult(Current) : null;

        public IReadOnlyList<VipVisitRecord> History => data.History.Select(record => record.Copy()).ToArray();

        public VipVisitSaveData Capture() => data.Copy();

        /// <summary>Replaces the state. Used to roll back a change that could not be saved.</summary>
        public void Restore(VipVisitSaveData state) => data = Load(state);

        /// <summary>
        /// Creates an offer, brings back a postponed offer, or expires an unanswered one. Only the
        /// claimed-wave count matters, never wave demand. Returns true when the state changed.
        /// An offer never starts a visit by itself.
        /// </summary>
        public bool RefreshAvailability(int claimedWaves)
        {
            if (claimedWaves < 0) throw new ArgumentOutOfRangeException(nameof(claimedWaves));
            var current = data.Current;
            switch (current.Status)
            {
                case VipVisitStatus.None:
                    if (claimedWaves < Math.Max(rules.FirstOfferAfterWave, data.NextOfferWave)) return false;
                    var number = data.VisitsCreated + 1;
                    data.VisitsCreated = number;
                    data.Current = new VipVisitData
                    {
                        VisitId = VisitId(number),
                        Number = number,
                        GuestType = rules.GuestOrder[data.GuestOrderIndex % rules.GuestOrder.Length],
                        Status = VipVisitStatus.Available,
                        OfferedAtWave = claimedWaves
                    };
                    data.GuestOrderIndex = (data.GuestOrderIndex + 1) % rules.GuestOrder.Length;
                    return true;
                case VipVisitStatus.Available:
                    if (rules.OfferExpiresAfterWaves == 0 || claimedWaves - current.OfferedAtWave < rules.OfferExpiresAfterWaves) return false;
                    Close(VipVisitOutcome.Expired, claimedWaves);
                    return true;
                case VipVisitStatus.Postponed:
                    if (claimedWaves < current.AvailableAgainAtWave) return false;
                    current.Status = VipVisitStatus.Available;
                    current.OfferedAtWave = claimedWaves;
                    current.AvailableAgainAtWave = 0;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Accepts the offer and prepares its requests. Accepting a second time is rejected.</summary>
        public bool TryAccept(string visitId)
        {
            if (!IsCurrent(visitId, VipVisitStatus.Available, "Only an available VIP visit can be accepted.")) return false;
            var guest = content.Get(data.Current.GuestType);
            data.Current.Requests = guest.Requests
                .Select(request => new VipRequestProgressData { RequestId = request.Id })
                .ToArray();
            data.Current.ArrivalElapsed = 0;
            data.Current.VisitElapsed = 0;
            data.Current.Status = guest.ArrivalNoticeSeconds > 0 ? VipVisitStatus.Arriving : VipVisitStatus.Active;
            return Succeed();
        }

        /// <summary>Maybe later: hides the offer until the configured number of waves has been claimed.</summary>
        public bool TryPostpone(string visitId, int claimedWaves)
        {
            if (!IsCurrent(visitId, VipVisitStatus.Available, "Only an available VIP visit can be postponed.")) return false;
            data.Current.Status = VipVisitStatus.Postponed;
            data.Current.AvailableAgainAtWave = claimedWaves + rules.PostponeWaves;
            return Succeed();
        }

        /// <summary>Declines the offer. Nothing the player already earned changes.</summary>
        public bool TryDecline(string visitId, int claimedWaves)
        {
            if (!IsCurrent(visitId, VipVisitStatus.Available, "Only an available VIP visit can be declined.")) return false;
            Close(VipVisitOutcome.Declined, claimedWaves);
            return Succeed();
        }

        /// <summary>
        /// Moves the arrival notice and visit timers forward. When the visit time runs out, the visit
        /// completes with whatever requests are done. Returns true when the status changed.
        /// </summary>
        public bool Advance(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0) return false;
            var current = data.Current;
            var guest = current.Status == VipVisitStatus.None ? null : content.Get(current.GuestType);
            var changed = false;
            if (current.Status == VipVisitStatus.Arriving)
            {
                var remaining = guest.ArrivalNoticeSeconds - current.ArrivalElapsed;
                if (seconds < remaining)
                {
                    current.ArrivalElapsed += seconds;
                    return false;
                }
                current.ArrivalElapsed = guest.ArrivalNoticeSeconds;
                current.Status = VipVisitStatus.Active;
                seconds -= remaining;
                changed = true;
            }
            if (current.Status == VipVisitStatus.Active && seconds > 0)
            {
                current.VisitElapsed = Math.Min(guest.VisitDurationSeconds, current.VisitElapsed + seconds);
                if (current.VisitElapsed >= guest.VisitDurationSeconds)
                {
                    Complete(VipVisitEndReason.TimeExpired);
                    changed = true;
                }
            }
            return changed;
        }

        /// <summary>Records a finished request from request processing. Each request can finish only once.</summary>
        public bool TryRecordRequestCompleted(string visitId, string requestId, double quality)
        {
            if (!IsCurrent(visitId, VipVisitStatus.Active, "VIP requests can only be completed during an active visit.")) return false;
            if (double.IsNaN(quality) || quality < 0 || quality > 1) return Fail("VIP request quality must be between 0 and 1.");
            var request = data.Current.Requests.FirstOrDefault(progress => string.Equals(progress.RequestId, requestId, StringComparison.Ordinal));
            if (request == null) return Fail($"This VIP visit has no request '{requestId}'.");
            if (request.Completed) return Fail($"VIP request '{requestId}' is already completed.");
            request.Completed = true;
            request.Quality = quality;
            return Succeed();
        }

        /// <summary>Ends an active visit. Unfinished requests do not prevent this.</summary>
        public bool TryFinish(string visitId)
        {
            if (!IsCurrent(visitId, VipVisitStatus.Active, "Only an active VIP visit can be finished.")) return false;
            Complete(VipVisitEndReason.Finished);
            return Succeed();
        }

        /// <summary>Closes a completed visit after its result has been shown, so the next visit can be offered.</summary>
        public bool TryCloseResult(string visitId, int claimedWaves)
        {
            if (!IsCurrent(visitId, VipVisitStatus.Completed, "Only a completed VIP visit result can be closed.")) return false;
            Close(VipVisitOutcome.Completed, claimedWaves);
            return Succeed();
        }

        private void Complete(VipVisitEndReason reason)
        {
            data.Current.Status = VipVisitStatus.Completed;
            data.Current.EndReason = reason;
        }

        private void Close(VipVisitOutcome outcome, int claimedWaves)
        {
            data.History.Add(new VipVisitRecord { VisitId = data.Current.VisitId, GuestType = data.Current.GuestType, Outcome = outcome });
            data.NextOfferWave = claimedWaves + rules.WavesBetweenVisits;
            data.Current = new VipVisitData();
        }

        private bool IsCurrent(string visitId, VipVisitStatus required, string message)
        {
            if (data.Current.Status == VipVisitStatus.None || !string.Equals(data.Current.VisitId, visitId, StringComparison.Ordinal))
                return Fail("This VIP visit is no longer current.");
            return data.Current.Status == required || Fail(message);
        }

        private bool Succeed() { LastError = null; return true; }
        private bool Fail(string message) { LastError = message; return false; }
        private string VisitId(int number) => profileId + ":vip:" + number;

        /// <summary>
        /// Checks restored state. Corrupt data throws <see cref="InvalidDataException"/>. If a saved visit no
        /// longer matches the VIP content (a content update changed its requests), the visit is closed
        /// as <see cref="VipVisitOutcome.ContentChanged"/>. The save stays loadable and nothing completes.
        /// </summary>
        private VipVisitSaveData Load(VipVisitSaveData saved)
        {
            var state = saved?.Copy() ?? new VipVisitSaveData();
            state.History ??= new List<VipVisitRecord>();
            state.Current ??= new VipVisitData();
            state.Current.Requests ??= Array.Empty<VipRequestProgressData>();

            Check(state.VisitsCreated >= 0 && state.NextOfferWave >= 0 && state.GuestOrderIndex >= 0, "Invalid VIP visit counters.");
            state.GuestOrderIndex %= rules.GuestOrder.Length;
            var closedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var record in state.History)
                Check(record != null && !string.IsNullOrEmpty(record.VisitId) && closedIds.Add(record.VisitId)
                    && record.Outcome != VipVisitOutcome.Unset && Enum.IsDefined(typeof(VipVisitOutcome), record.Outcome),
                    "Invalid VIP visit history.");

            var current = state.Current;
            Check(Enum.IsDefined(typeof(VipVisitStatus), current.Status), "Unknown VIP visit status.");
            if (current.Status == VipVisitStatus.None)
            {
                state.Current = new VipVisitData();
                Check(closedIds.Count <= state.VisitsCreated, "VIP visit history does not match the visit counter.");
                return state;
            }

            Check(current.Number >= 1 && current.Number <= state.VisitsCreated && current.VisitId == VisitId(current.Number)
                && !closedIds.Contains(current.VisitId) && closedIds.Count < state.VisitsCreated, "The saved VIP visit id is invalid.");
            Check(content.Guests.Any(guest => guest.Type == current.GuestType), "The saved VIP visit references an unknown VIP type.");
            Check(Finite(current.ArrivalElapsed) && Finite(current.VisitElapsed) && current.ArrivalElapsed >= 0 && current.VisitElapsed >= 0,
                "Invalid VIP visit timers.");
            var guestDefinition = content.Get(current.GuestType);

            if (current.Status == VipVisitStatus.Available || current.Status == VipVisitStatus.Postponed)
            {
                Check(current.Requests.Length == 0 && current.ArrivalElapsed == 0 && current.VisitElapsed == 0
                    && current.EndReason == VipVisitEndReason.None && current.OfferedAtWave >= 0 && current.AvailableAgainAtWave >= 0,
                    "An offered VIP visit has started progress.");
                return state;
            }

            Check(current.Requests.All(request => request != null && Finite(request.Quality) && request.Quality >= 0 && request.Quality <= 1
                && (request.Completed || request.Quality == 0)), "Invalid VIP request progress.");
            var expected = guestDefinition.Requests.Select(request => request.Id);
            if (!current.Requests.Select(request => request.RequestId).SequenceEqual(expected, StringComparer.Ordinal))
            {
                state.History.Add(new VipVisitRecord { VisitId = current.VisitId, GuestType = current.GuestType, Outcome = VipVisitOutcome.ContentChanged });
                state.Current = new VipVisitData();
                return state;
            }

            // A content update may shorten the timers, so clamp them instead of rejecting the save.
            current.ArrivalElapsed = Math.Min(current.ArrivalElapsed, guestDefinition.ArrivalNoticeSeconds);
            current.VisitElapsed = Math.Min(current.VisitElapsed, guestDefinition.VisitDurationSeconds);
            switch (current.Status)
            {
                case VipVisitStatus.Arriving:
                    Check(current.VisitElapsed == 0 && current.EndReason == VipVisitEndReason.None, "An arriving VIP visit has started.");
                    break;
                case VipVisitStatus.Active:
                    Check(current.EndReason == VipVisitEndReason.None, "An active VIP visit already has an end reason.");
                    break;
                case VipVisitStatus.Completed:
                    Check(current.EndReason != VipVisitEndReason.None && Enum.IsDefined(typeof(VipVisitEndReason), current.EndReason),
                        "A completed VIP visit has no end reason.");
                    break;
            }
            return state;
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }
    }
}
