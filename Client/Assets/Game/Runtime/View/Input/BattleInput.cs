using System;
using System.Collections.Generic;
using Game.App;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.InputSystem.LowLevel;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace Game.View
{
    [DisallowMultipleComponent]
    public sealed class BattleInput : MonoBehaviour
    {
        [SerializeField, Min(1)] private float dragPixelsAt720p = 10;
        [SerializeField, Min(.1f)] private float holdSeconds = .5f;
        [SerializeField, Range(.02f, .5f)] private float wheelZoom = .15f;

        private const int MouseId = -1;
        private BattlefieldPresenter battlefield;
        private int previewRange;
        private BattleCamera rig;
        private BattleControls controls;
        private BattleGestures gestures;
        private InputAction click, point;
        private readonly List<RaycastResult> hits = new();
        private PointerEventData pointer;
        private Vector2Int size;
        private ScreenOrientation orientation;
        private Rect safe;
        private CellPosition? pressed;
        private bool manualThisFrame;

        public event Action<CellPosition> CellTapped, CellHeld;
        public CellPosition? SelectedCell => battlefield ? battlefield.SelectedCell : null;

        public void Connect(BattlefieldPresenter presenter, int movementRange = 0)
        {
            battlefield = presenter;
            previewRange = movementRange;
        }

        private void Awake()
        {
            controls = new BattleControls(transform, Rotate, ToggleAutoFocus, ToggleMovement);
            controls.Show(false);
        }

        private void OnEnable()
        {
            EnhancedTouchSupport.Enable();
            Touch.onFingerDown += FingerDown;
            Touch.onFingerMove += FingerMove;
            Touch.onFingerUp += FingerUp;
            click = InputSystem.actions.FindAction("UI/Click", true);
            point = InputSystem.actions.FindAction("UI/Point", true);
            click.performed += MouseButton;
            point.performed += MouseMove;
        }

        private void OnDisable()
        {
            Touch.onFingerDown -= FingerDown;
            Touch.onFingerMove -= FingerMove;
            Touch.onFingerUp -= FingerUp;
            EnhancedTouchSupport.Disable();
            click.performed -= MouseButton;
            point.performed -= MouseMove;
            gestures?.Reset();
            if (rig != null) rig.ManualControl = false;
            controls.Show(false);
            rig = null;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) gestures?.Reset();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) gestures?.Reset();
        }

        private bool LayoutChanged => size.x != Screen.width || size.y != Screen.height ||
            orientation != Screen.orientation || safe != Screen.safeArea;

        private void Update()
        {
            var current = battlefield ? battlefield.CameraRig : null;
            bool changed = current != rig;
            if (changed)
            {
                gestures?.Reset();
                rig = current;
                gestures = null;
                controls.Show(rig != null);
            }
            if (rig == null) return;
            if (Screen.width <= 0 || Screen.height <= 0 || Screen.safeArea.width <= 0 || Screen.safeArea.height <= 0)
            {
                gestures?.Suppress();
                return;
            }
            if (gestures == null || LayoutChanged) Layout();
            controls.SetAutoFocus(rig.AutoFocus);
            controls.SetMovement(previewRange > 0 && battlefield.HasActive, battlefield.Movement != null);

            var mouse = Mouse.current;
            if (mouse != null)
            {
                float wheel = mouse.scroll.ReadValue().y;
                var position = mouse.position.ReadValue();
                if (wheel != 0 && !Blocked(position))
                {
                    gestures.Suppress();
                    Manual();
                    rig.Zoom(position, Mathf.Pow(1 + wheelZoom, Mathf.Sign(wheel)));
                }
            }

            gestures.Tick(InputState.currentTime);
            rig.ManualControl = gestures.IsBusy || manualThisFrame;
            manualThisFrame = false;
            rig.Tick(Time.unscaledDeltaTime);
        }

        private void Layout()
        {
            size = new Vector2Int(Screen.width, Screen.height);
            safe = Screen.safeArea;
            orientation = Screen.orientation;
            var layout = new BattleLayout(size.x, size.y, safe, Screen.dpi);
            controls.SetLayout(layout);
            rig.SetView(layout.View);
            float threshold = dragPixelsAt720p * safe.height / 720;
            if (gestures != null)
            {
                // Keep tracking held pointers through landscape flips until all have lifted.
                gestures.SetDragThreshold(threshold);
                return;
            }
            gestures = new BattleGestures(threshold, holdSeconds);
            gestures.Pan += rig.Pan;
            gestures.Zoom += rig.Zoom;
            gestures.Tap += p => Dispatch(p, false);
            gestures.Hold += p => Dispatch(p, true);
        }

        private void Dispatch(Vector2 p, bool held)
        {
            if (!pressed.HasValue || !rig.TryPick(p, out var cell) || !pressed.Value.Equals(cell)) return;
            if (held) CellHeld?.Invoke(cell);
            else if (battlefield.MarkCell(cell)) CellTapped?.Invoke(cell);
        }

        private void ToggleMovement()
        {
            if (!Ready || LayoutChanged || previewRange <= 0 || !battlefield.HasActive) return;
            gestures.Suppress();
            if (battlefield.Movement == null) battlefield.BeginMovement(previewRange);
            else battlefield.CancelMovement();
        }

        private void Rotate(int direction)
        {
            if (!Ready || LayoutChanged) return;
            gestures.Suppress();
            Manual();
            rig.Rotate(direction);
        }

        private void ToggleAutoFocus()
        {
            if (!Ready || LayoutChanged) return;
            gestures.Suppress();
            rig.AutoFocus = !rig.AutoFocus;
        }

        private void Manual()
        {
            manualThisFrame = true;
            rig.ManualControl = true;
            rig.StopFocus();
        }

        // Raycast the event position directly. The UI module's cached pointer can still
        // describe the previous frame during Input System callbacks.
        private bool Blocked(Vector2 p)
        {
            if (!safe.Contains(p) || rig.Rotating || LayoutChanged) return true;
            var events = EventSystem.current;
            if (!events) return false;
            pointer ??= new PointerEventData(events);
            pointer.position = p;
            events.RaycastAll(pointer, hits);
            return hits.Count != 0;
        }

        private bool Ready => gestures != null && rig != null && battlefield && rig == battlefield.CameraRig;

        private void Down(int id, Vector2 p, double time)
        {
            if (!Ready) return;
            bool blocked = Blocked(p);
            if (!blocked)
            {
                Manual();
                pressed = rig.TryPick(p, out var cell) ? cell : null;
            }
            gestures.Begin(id, p, time, blocked);
        }

        private void MouseButton(InputAction.CallbackContext context)
        {
            if (!Ready || context.control.device is not Mouse mouse) return;
            var p = mouse.position.ReadValue();
            if (context.ReadValueAsButton()) Down(MouseId, p, context.time);
            else gestures.End(MouseId, p, context.time, Blocked(p) || mouse.scroll.ReadValue().y != 0);
        }

        private void MouseMove(InputAction.CallbackContext context)
        {
            if (!Ready || !gestures.IsBusy || context.control.device is not Mouse mouse || !mouse.leftButton.isPressed)
                return;
            var p = mouse.position.ReadValue();
            gestures.Move(MouseId, p, Blocked(p));
        }

        private void FingerDown(Finger finger)
        {
            var touch = finger.currentTouch;
            Down(touch.touchId, touch.screenPosition, touch.time);
        }

        private void FingerMove(Finger finger)
        {
            if (!Ready) return;
            var touch = finger.currentTouch;
            gestures.Move(touch.touchId, touch.screenPosition, Blocked(touch.screenPosition));
        }

        private void FingerUp(Finger finger)
        {
            if (!Ready) return;
            var touch = finger.currentTouch;
            gestures.End(touch.touchId, touch.screenPosition, touch.time,
                touch.phase == UnityEngine.InputSystem.TouchPhase.Canceled || Blocked(touch.screenPosition));
        }
    }
}
