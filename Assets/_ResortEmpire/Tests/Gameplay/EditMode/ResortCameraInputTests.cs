using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class ResortCameraInputTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject cameraObject;
        private Camera camera;
        private Component controller;
        private Type controllerType;
        private Touchscreen touchscreen;
        private InputSettings.UpdateMode previousUpdateMode;

        [SetUp]
        public void SetUp()
        {
            cameraObject = new GameObject("Camera input test");
            cameraObject.SetActive(false);
            camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 4f;
            camera.pixelRect = new Rect(0f, 0f, 200f, 200f);
            camera.aspect = 1f;
            controllerType = Type.GetType("ResortEmpire.ResortTouchCameraController, Assembly-CSharp", true);
            controller = cameraObject.AddComponent(controllerType);
            controllerType.GetField("targetCamera", PrivateInstance).SetValue(controller, camera);
            controllerType.GetField("targetZoomValue", PrivateInstance).SetValue(controller, 4f);
        }

        [TearDown]
        public void TearDown()
        {
            if (touchscreen != null)
            {
                InputSystem.RemoveDevice(touchscreen);
                InputSystem.settings.updateMode = previousUpdateMode;
            }

            UnityEngine.Object.DestroyImmediate(cameraObject);
        }

        [Test]
        public void ZoomWaitsForTheSimulatorViewport()
        {
            camera.pixelRect = new Rect(0f, 0f, 0f, 0f);
            Assert.That(controllerType.GetMethod("IsViewportReady", PrivateInstance).Invoke(controller, null), Is.False);
            controllerType.GetMethod("ZoomAroundScreenPoint").Invoke(controller, new object[] { 2f, Vector2.zero });
            Assert.That(TargetZoom(), Is.EqualTo(4f));

            camera.pixelRect = new Rect(0f, 0f, 200f, 200f);
            Assert.That(controllerType.GetMethod("IsViewportReady", PrivateInstance).Invoke(controller, null), Is.True);
            controllerType.GetMethod("ZoomAroundScreenPoint").Invoke(controller, new object[] { 2f, new Vector2(100f, 100f) });
            Assert.That(TargetZoom(), Is.EqualTo(2.5f));
        }

        [Test]
        public void KeyboardZoomStaysWithinConfiguredLimits()
        {
            camera.pixelRect = new Rect(0f, 0f, 200f, 200f);
            var previousMode = InputSystem.settings.updateMode;
            Keyboard keyboard = null;
            try
            {
                InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
                keyboard = InputSystem.AddDevice<Keyboard>();
                keyboard.MakeCurrent();
                InputSystem.ResetDevice(keyboard);
                Assert.That(keyboard.numpadPlusKey.wasPressedThisFrame, Is.False);
                Assert.That(keyboard.numpadMinusKey.wasPressedThisFrame, Is.False);
                PressZoomKey(keyboard, Key.NumpadPlus);
                var firstZoom = TargetZoom();
                Assert.That(firstZoom, Is.LessThan(4f));
                InputSystem.Update();
                controllerType.GetMethod("UpdateKeyboardInput", PrivateInstance).Invoke(controller, null);
                Assert.That(TargetZoom(), Is.EqualTo(firstZoom), "Holding the key must not continuously zoom.");

                for (var press = 0; press < 7; press++)
                    PressZoomKey(keyboard, Key.NumpadPlus);
                Assert.That(TargetZoom(), Is.EqualTo(2.5f));

                for (var press = 0; press < 12; press++)
                    PressZoomKey(keyboard, Key.NumpadMinus);
                Assert.That(TargetZoom(), Is.EqualTo(6.5f));
            }
            finally
            {
                if (keyboard != null)
                    InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.updateMode = previousMode;
            }
        }

        [Test]
        public void SlowPinchZoomsWithoutMovingItsStartingPivot()
        {
            BeginTouchInput();
            QueueTouch(1, TouchPhase.Began, 100f, 130f);
            QueueTouch(2, TouchPhase.Began, 160f, 130f);
            ReadTouches();
            Vector3 anchor = camera.ScreenToWorldPoint(new Vector3(130f, 130f, 1f));

            for (int step = 1; step <= 8; step++)
            {
                QueueTouch(1, TouchPhase.Moved, 100f + step, 130f + step);
                QueueTouch(2, TouchPhase.Moved, 160f + 2f * step, 130f + step);
                ReadTouches();
                Assert.That(Vector2.Distance(camera.WorldToScreenPoint(anchor), new Vector2(130f, 130f)),
                    Is.LessThan(0.001f));
            }

            Assert.That(camera.orthographicSize, Is.LessThan(4f));
        }

        [Test]
        public void MovingBothPinchFingersTogetherDoesNotPanOrZoom()
        {
            BeginTouchInput();
            QueueTouch(1, TouchPhase.Began, 100f, 130f);
            QueueTouch(2, TouchPhase.Began, 160f, 130f);
            ReadTouches();
            QueueTouch(1, TouchPhase.Moved, 125f, 150f);
            QueueTouch(2, TouchPhase.Moved, 185f, 150f);
            ReadTouches();

            Assert.That(camera.transform.position, Is.EqualTo(Vector3.zero));
            Assert.That(camera.orthographicSize, Is.EqualTo(4f));
        }

        [Test]
        public void DragTracksItsSampleImmediatelyAndStopsWhenHeldStillOrReleased()
        {
            BeginTouchInput();
            QueueTouch(1, TouchPhase.Began, 70f, 100f);
            ReadTouches();
            QueueTouch(1, TouchPhase.Moved, 90f, 100f);
            ReadTouches();
            float afterSample = camera.transform.position.x;
            Assert.That(afterSample, Is.EqualTo(-0.56f).Within(0.0001f));

            ReadTouches();
            Assert.That(camera.transform.position.x, Is.EqualTo(afterSample));

            QueueTouch(1, TouchPhase.Ended, 90f, 100f);
            ReadTouches();
            Assert.That(camera.transform.position.x, Is.EqualTo(afterSample));
            Assert.That(Field<Vector3>("targetCameraPosition").x, Is.EqualTo(afterSample));
        }

        [Test]
        public void OffCenterZoomKeepsTheWorldPointUnderTheCursor()
        {
            var screenAnchor = new Vector2(170f, 140f);
            Vector3 worldAnchor = camera.ScreenToWorldPoint(new Vector3(screenAnchor.x, screenAnchor.y, 1f));
            var zoom = controllerType.GetMethod("ZoomAroundScreenPoint");
            zoom.Invoke(controller, new object[] { 1.4f, screenAnchor });

            Assert.That(camera.orthographicSize, Is.LessThan(4f));
            Assert.That(Vector2.Distance(camera.WorldToScreenPoint(worldAnchor), screenAnchor), Is.LessThan(0.001f));
        }

        [Test]
        public void PinchScaleDependsOnDistanceTraveledRatherThanTheNumberOfSamples()
        {
            BeginTouchInput();
            QueueTouch(1, TouchPhase.Began, 70f, 100f);
            QueueTouch(2, TouchPhase.Began, 130f, 100f);
            ReadTouches();
            QueueTouch(1, TouchPhase.Moved, 50f, 100f);
            QueueTouch(2, TouchPhase.Moved, 150f, 100f);
            ReadTouches();
            float oneSampleSize = camera.orthographicSize;
            Assert.That(oneSampleSize, Is.LessThan(4f));

            QueueTouch(1, TouchPhase.Ended, 50f, 100f);
            QueueTouch(2, TouchPhase.Ended, 150f, 100f);
            ReadTouches();
            camera.orthographicSize = 4f;

            QueueTouch(3, TouchPhase.Began, 70f, 100f);
            QueueTouch(4, TouchPhase.Began, 130f, 100f);
            ReadTouches();
            for (int step = 1; step <= 4; step++)
            {
                QueueTouch(3, TouchPhase.Moved, 70f - 5f * step, 100f);
                QueueTouch(4, TouchPhase.Moved, 130f + 5f * step, 100f);
                ReadTouches();
            }

            Assert.That(camera.orthographicSize, Is.EqualTo(oneSampleSize).Within(0.0001f));
        }

        [Test]
        public void AddingReplacingAndLiftingPinchFingersRebasesTheGesture()
        {
            BeginTouchInput();
            QueueTouch(1, TouchPhase.Began, 70f, 100f);
            ReadTouches();
            QueueTouch(1, TouchPhase.Moved, 90f, 100f);
            ReadTouches();
            Assert.That(Field<Vector3>("targetCameraPosition").x, Is.EqualTo(-0.56f).Within(0.0001f));

            Vector3 beforeTransition = camera.transform.position;
            QueueTouch(2, TouchPhase.Began, 150f, 100f);
            ReadTouches();
            QueueTouch(2, TouchPhase.Ended, 150f, 100f);
            QueueTouch(3, TouchPhase.Began, 190f, 110f);
            ReadTouches();
            Assert.That(camera.orthographicSize, Is.EqualTo(4f));
            Assert.That(camera.transform.position, Is.EqualTo(beforeTransition));

            QueueTouch(1, TouchPhase.Ended, 90f, 100f);
            ReadTouches();
            Assert.That(camera.transform.position, Is.EqualTo(beforeTransition));
            QueueTouch(3, TouchPhase.Moved, 185f, 110f);
            ReadTouches();
            Assert.That(Field<Vector3>("targetCameraPosition").x, Is.EqualTo(beforeTransition.x + 0.2f).Within(0.0001f));

            Vector3 releasedAt = camera.transform.position;
            QueueTouch(3, TouchPhase.Ended, 185f, 110f);
            ReadTouches();
            controllerType.GetMethod("ApplyPanInertia", PrivateInstance).Invoke(controller, null);
            Assert.That(camera.transform.position, Is.EqualTo(releasedAt));
            Assert.That(Field<Vector3>("targetCameraPosition"), Is.EqualTo(releasedAt));
            Assert.That(Field<Vector3>("panVelocity"), Is.EqualTo(Vector3.zero));
            Assert.That(Field<float>("lastTapTime"), Is.LessThan(0f));
        }

        [Test]
        public void TouchPanStopsAtBoundsAndRespondsImmediatelyWhenReversed()
        {
            BeginTouchInput();
            SetField("worldBounds", new Bounds(Vector3.zero, new Vector3(10f, 10f, 1f)));
            SetField("hasWorldBounds", true);
            QueueTouch(1, TouchPhase.Began, 50f, 100f);
            ReadTouches();
            QueueTouch(1, TouchPhase.Moved, 150f, 100f);
            ReadTouches();
            Assert.That(Field<Vector3>("targetCameraPosition").x, Is.EqualTo(-1f).Within(0.0001f));
            Assert.That(camera.transform.position.x, Is.EqualTo(-1f).Within(0.0001f));
            ReadTouches();
            Assert.That(camera.transform.position.x, Is.EqualTo(-1f).Within(0.0001f));

            QueueTouch(1, TouchPhase.Moved, 140f, 100f);
            ReadTouches();
            Assert.That(Field<Vector3>("targetCameraPosition").x, Is.EqualTo(-0.6f).Within(0.0001f));
            Assert.That(camera.transform.position.x, Is.GreaterThan(-1f));
        }

        [Test]
        public void PinchRespectsBothZoomLimitsAndCanReverseAtEitherLimit()
        {
            BeginTouchInput();
            QueueTouch(1, TouchPhase.Began, 85f, 100f);
            QueueTouch(2, TouchPhase.Began, 115f, 100f);
            ReadTouches();

            QueueTouch(1, TouchPhase.Moved, 10f, 100f);
            QueueTouch(2, TouchPhase.Moved, 190f, 100f);
            ReadTouches();
            Assert.That(TargetZoom(), Is.EqualTo(2.5f));
            QueueTouch(1, TouchPhase.Moved, 20f, 100f);
            QueueTouch(2, TouchPhase.Moved, 180f, 100f);
            ReadTouches();
            Assert.That(TargetZoom(), Is.GreaterThan(2.5f));

            QueueTouch(1, TouchPhase.Moved, 97f, 100f);
            QueueTouch(2, TouchPhase.Moved, 103f, 100f);
            ReadTouches();
            Assert.That(TargetZoom(), Is.EqualTo(6.5f));
            QueueTouch(1, TouchPhase.Moved, 85f, 100f);
            QueueTouch(2, TouchPhase.Moved, 115f, 100f);
            ReadTouches();
            Assert.That(TargetZoom(), Is.LessThan(6.5f));
            Assert.That(camera.transform.position.magnitude, Is.LessThan(0.0001f));
        }

        [Test]
        public void ScrollTouchKeepsOwnershipAfterLeavingUiAndChangingFingerCount()
        {
            BeginTouchInput();
            var previousEventSystem = EventSystem.current;
            var ui = new GameObject("Scroll test", typeof(RectTransform), typeof(CameraTestEventSystem), typeof(ScrollRect));
            try
            {
                ui.AddComponent<CameraTestScrollRaycaster>();
                EventSystem.current = ui.GetComponent<EventSystem>();
                QueueTouch(1, TouchPhase.Began, 25f, 100f);
                ReadTouches();
                QueueTouch(1, TouchPhase.Moved, 80f, 100f);
                QueueTouch(2, TouchPhase.Began, 130f, 100f);
                ReadTouches();
                QueueTouch(2, TouchPhase.Moved, 170f, 100f);
                ReadTouches();
                QueueTouch(1, TouchPhase.Ended, 80f, 100f);
                ReadTouches();
                QueueTouch(2, TouchPhase.Moved, 185f, 100f);
                ReadTouches();
                Assert.That(camera.orthographicSize, Is.EqualTo(4f));
                Assert.That(camera.transform.position, Is.EqualTo(Vector3.zero));

                QueueTouch(2, TouchPhase.Ended, 185f, 100f);
                ReadTouches();
                QueueTouch(3, TouchPhase.Began, 100f, 100f);
                ReadTouches();
                QueueTouch(3, TouchPhase.Moved, 120f, 100f);
                ReadTouches();
                Assert.That(camera.transform.position.x, Is.LessThan(0f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(ui);
                if (previousEventSystem != null)
                    EventSystem.current = previousEventSystem;
            }
        }

        [Test]
        public void CanceledTouchesAndReleaseOutsideTapSlopDoNotRegisterATap()
        {
            BeginTouchInput();
            QueueTouch(1, TouchPhase.Began, 90f, 100f);
            ReadTouches();
            QueueTouch(1, TouchPhase.Canceled, 90f, 100f);
            ReadTouches();
            Assert.That(Field<float>("lastTapTime"), Is.LessThan(0f));
            QueueTouch(2, TouchPhase.Began, 90f, 100f);
            ReadTouches();
            QueueTouch(2, TouchPhase.Ended, 110f, 100f);
            ReadTouches();
            Assert.That(Field<float>("lastTapTime"), Is.LessThan(0f));

            QueueTouch(3, TouchPhase.Began, 90f, 100f);
            ReadTouches();
            QueueTouch(3, TouchPhase.Ended, 90f, 100f);
            ReadTouches();
            Assert.That(Field<float>("lastTapTime"), Is.GreaterThanOrEqualTo(0f));
        }

        [Test]
        public void ActiveWavePhaseChangesPreserveThePlayersZoom()
        {
            var transition = controllerType.GetMethod("HandleStateChanged", PrivateInstance);
            transition.Invoke(controller, new object[] { GamePhase.AWAITING_WAVE, GamePhase.WAVE_INCOMING });
            Assert.That(TargetZoom(), Is.EqualTo(4.5f));
            SetField("targetZoomValue", 3f);

            transition.Invoke(controller, new object[] { GamePhase.WAVE_INCOMING, GamePhase.WAVE_ACTIVE });
            Assert.That(TargetZoom(), Is.EqualTo(3f));
            transition.Invoke(controller, new object[] { GamePhase.WAVE_ACTIVE, GamePhase.WAVE_COMPLETE });
            Assert.That(TargetZoom(), Is.EqualTo(4f));
        }

        private void BeginTouchInput()
        {
            previousUpdateMode = InputSystem.settings.updateMode;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            touchscreen = InputSystem.AddDevice<Touchscreen>();
            touchscreen.MakeCurrent();
        }

        private void QueueTouch(int id, TouchPhase phase, float x, float y)
        {
            InputSystem.QueueStateEvent(touchscreen, new TouchState
            {
                touchId = id,
                phase = phase,
                position = new Vector2(x, y)
            });
        }

        private void ReadTouches()
        {
            InputSystem.Update();
            controllerType.GetMethod("UpdateTouchInput", PrivateInstance).Invoke(controller, null);
        }

        private void PressZoomKey(Keyboard keyboard, Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            controllerType.GetMethod("UpdateKeyboardInput", PrivateInstance).Invoke(controller, null);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            InputSystem.Update();
            Assert.That(Keyboard.current, Is.SameAs(keyboard));
            Assert.That(keyboard[key].isPressed, Is.True);
            controllerType.GetMethod("UpdateKeyboardInput", PrivateInstance).Invoke(controller, null);
        }

        private float TargetZoom() => Field<float>("targetZoomValue");
        private T Field<T>(string name) => (T)controllerType.GetField(name, PrivateInstance).GetValue(controller);
        private void SetField(string name, object value) => controllerType.GetField(name, PrivateInstance).SetValue(controller, value);
    }

    [ExecuteAlways]
    public sealed class CameraTestEventSystem : EventSystem { }

    [ExecuteAlways]
    public sealed class CameraTestScrollRaycaster : BaseRaycaster
    {
        public override Camera eventCamera => null;

        public override void Raycast(PointerEventData eventData, List<RaycastResult> results)
        {
            if (eventData.position.x < 50f)
                results.Add(new RaycastResult { gameObject = gameObject, module = this });
        }
    }
}
