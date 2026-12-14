using ResortEmpire.Gameplay;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    public sealed partial class GuestQueueVisualizer
    {
        private enum WaitingGesture
        {
            None,
            Peek,
            UseProp,
            Talk,
            Fan,
            Fidget
        }

        private static readonly WaitingGesture[] RegularGestures =
        {
            WaitingGesture.Peek, WaitingGesture.UseProp, WaitingGesture.Talk, WaitingGesture.Fan
        };

        private static readonly WaitingGesture[] BeachBarGestures =
        {
            WaitingGesture.Fan, WaitingGesture.Peek, WaitingGesture.UseProp, WaitingGesture.Talk
        };

        private void AdvanceWaitingGesture(QueueView view, float deltaTime)
        {
            var line = view.Line;
            if (line.Count == 0)
            {
                ResetWaitingGestures(view);
                return;
            }

            if (view.Gesture != WaitingGesture.None)
            {
                view.GestureTime += deltaTime;
                if (view.GestureTime < GestureDuration(view)
                    && IsSettled(view.GestureActor)
                    && (view.GesturePartner == null || IsSettled(view.GesturePartner)))
                    return;

                ClearGesture(view);
                view.GestureDelay = 0.9f;
                return;
            }

            view.GestureDelay -= deltaTime;
            if (view.GestureDelay > 0f)
                return;

            var front = line[0];
            if (!front.HasFidgeted && IsSettled(front) && IsFrontGuestOutsidePatienceGrace(view.BuildingId))
            {
                front.HasFidgeted = true;
                view.GestureActor = front;
                view.Gesture = WaitingGesture.Fidget;
                return;
            }

            for (var offset = 0; offset < line.Count; offset++)
            {
                var index = (view.NextActor + offset) % line.Count;
                var actor = line[index];
                if (!IsSettled(actor))
                    continue;

                view.NextActor = (index + 1) % line.Count;
                var gestures = view.BuildingId == BuildingId.BeachBar ? BeachBarGestures : RegularGestures;
                view.Gesture = gestures[view.NextGesture];
                view.NextGesture = (view.NextGesture + 1) % gestures.Length;
                view.GestureActor = actor;

                if (view.Gesture == WaitingGesture.Talk)
                {
                    var neighbour = index + 1 < line.Count ? index + 1 : index - 1;
                    if (neighbour >= 0 && IsSettled(line[neighbour]))
                        view.GesturePartner = line[neighbour];
                    else
                        view.Gesture = WaitingGesture.Peek;
                }

                if (view.Gesture == WaitingGesture.Peek)
                    view.PeekOffset = FindPeekOffset(actor);
                return;
            }
        }

        private static bool IsSettled(QueueGuest guest) =>
            !guest.Leaving && guest.Alpha >= 0.98f && (guest.Position - guest.Target).sqrMagnitude <= 0.0001f;

        private Vector2 FindPeekOffset(QueueGuest guest)
        {
            var forward = guest.FacingTarget - guest.Position;
            var sideways = forward.sqrMagnitude > 0.01f
                ? new Vector2(-forward.y, forward.x).normalized
                : Vector2.right;
            var offset = sideways * 7f;
            if (IsClearOfBuildings(guest.Position + offset))
                return offset;
            return IsClearOfBuildings(guest.Position - offset) ? -offset : Vector2.zero;
        }

        private static bool ChecksPhone(BuildingId building) =>
            building == BuildingId.Reception || building == BuildingId.BeachBar;

        private static float GestureDuration(QueueView view)
        {
            switch (view.Gesture)
            {
                case WaitingGesture.Peek: return 1.25f;
                case WaitingGesture.UseProp: return ChecksPhone(view.BuildingId) ? TouristActivityView.PhoneDuration : TouristActivityView.PhotoDuration;
                case WaitingGesture.Talk: return 1.65f;
                case WaitingGesture.Fan: return TouristActivityView.FanDuration;
                case WaitingGesture.Fidget: return 1.4f;
                default: return 1f;
            }
        }

        private static void ApplyWaitingGesture(QueueView view, QueueGuest guest, ref Vector2 offset, ref float tilt, ref float facing)
        {
            var prop = TouristPropActivity.None;
            var time = 0f;
            if (view != null && (view.GestureActor == guest || view.GesturePartner == guest))
            {
                time = view.GestureTime;
                var progress = time / GestureDuration(view);
                var envelope = Mathf.Sin(progress * Mathf.PI);
                switch (view.Gesture)
                {
                    case WaitingGesture.Peek:
                        offset += view.PeekOffset * envelope;
                        tilt = (view.PeekOffset.x < 0f ? 8f : -8f) * envelope;
                        break;
                    case WaitingGesture.UseProp:
                        prop = ChecksPhone(view.BuildingId) ? TouristPropActivity.CheckPhone : TouristPropActivity.TakePhoto;
                        break;
                    case WaitingGesture.Talk:
                        var isActor = view.GestureActor == guest;
                        var other = isActor ? view.GesturePartner : view.GestureActor;
                        var direction = other.Position.x - guest.Position.x;
                        facing = Mathf.Abs(direction) > 0.01f ? Mathf.Sign(direction) : isActor ? 1f : -1f;
                        var nod = Mathf.Sin(time * 13f + (isActor ? 0f : Mathf.PI)) * envelope;
                        tilt = 5f * nod;
                        offset.y += 1.6f * nod;
                        break;
                    case WaitingGesture.Fan:
                        prop = TouristPropActivity.Fan;
                        break;
                    case WaitingGesture.Fidget:
                        var shift = Mathf.Sin(progress * 4f * Mathf.PI) * envelope;
                        offset.x += 3f * shift;
                        offset.y += 1.8f * Mathf.Abs(shift);
                        tilt = -9f * shift;
                        break;
                }
            }

            guest.ActivityView?.ShowQueueProp(prop, time, guest.Alpha);
        }

        private static void ClearGesture(QueueView view)
        {
            view.Gesture = WaitingGesture.None;
            view.GestureActor = null;
            view.GesturePartner = null;
            view.GestureTime = 0f;
        }

        private static void ResetWaitingGestures(QueueView view)
        {
            ClearGesture(view);
            view.GestureDelay = 0.45f + (int)view.BuildingId * 0.22f;
            view.NextGesture = 0;
            view.NextActor = 0;
        }
    }
}
