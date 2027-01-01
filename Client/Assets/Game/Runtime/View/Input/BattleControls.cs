using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Game.View
{
    internal readonly struct BattleLayout
    {
        public readonly Rect Left, Right, Auto, Move, View;

        public BattleLayout(float width, float height, Rect safe, float dpi)
        {
            float side = Mathf.Min(safe.width, safe.height);
            float size = Mathf.Clamp(.3f * dpi, side * .105f, side * .17f);
            float pad = side * .025f;
            float y = safe.center.y - size / 2;
            Left = new Rect(safe.xMin + pad, y, size, size);
            Right = new Rect(safe.xMax - pad - size, y, size, size);
            Auto = new Rect(Right.x, safe.yMax - pad - size, size, size);
            Move = new Rect(Right.x, safe.yMin + pad, size, size);
            View = Rect.MinMaxRect(Left.xMax / width, safe.yMin / height,
                Right.xMin / width, safe.yMax / height);
        }
    }

    internal sealed class BattleControls
    {
        private readonly RectTransform root, left, right, auto, move;
        private readonly Text label, moveLabel;
        private readonly CameraButton face;
        private bool? displayedAutoFocus;
        private bool? displayedMovement;

        public BattleControls(Transform parent, Action<int> rotate, Action toggle, Action movement)
        {
            var canvas = new GameObject("Camera Controls", typeof(Canvas), typeof(GraphicRaycaster));
            canvas.transform.SetParent(parent, false);
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            root = (RectTransform)canvas.transform;
            if (!EventSystem.current)
            {
                var events = new GameObject("Battle Events", typeof(EventSystem), typeof(InputSystemUIInputModule));
                events.transform.SetParent(parent, false);
                events.GetComponent<InputSystemUIInputModule>().actionsAsset = InputSystem.actions;
            }
            left = MakeButton("Rotate Left", -1, () => rotate(-1));
            right = MakeButton("Rotate Right", 1, () => rotate(1));
            auto = MakeButton("Auto Focus", 0, () => toggle());
            face = auto.GetComponent<CameraButton>();
            label = MakeLabel(auto);
            move = MakeButton("Movement Preview", 0, () => movement());
            moveLabel = MakeLabel(move);
        }

        private static Text MakeLabel(RectTransform button)
        {
            var label = new GameObject("State", typeof(Text)).GetComponent<Text>();
            label.rectTransform.SetParent(button, false);
            label.rectTransform.anchorMin = Vector2.one * .1f;
            label.rectTransform.anchorMax = Vector2.one * .9f;
            label.rectTransform.sizeDelta = Vector2.zero;
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.alignment = TextAnchor.MiddleCenter;
            label.fontStyle = FontStyle.Bold;
            label.raycastTarget = false;
            return label;
        }

        private RectTransform MakeButton(string name, int direction, UnityEngine.Events.UnityAction click)
        {
            var obj = new GameObject(name, typeof(CameraButton), typeof(Button));
            var graphic = obj.GetComponent<CameraButton>();
            graphic.Direction = direction;
            var rect = graphic.rectTransform;
            rect.SetParent(root, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            var button = obj.GetComponent<Button>();
            button.targetGraphic = graphic;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colours = button.colors;
            colours.normalColor = colours.selectedColor = new Color(.92f, .92f, .92f);
            colours.pressedColor = new Color(.55f, .66f, .7f);
            button.colors = colours;
            button.onClick.AddListener(click);
            return rect;
        }

        public void SetLayout(BattleLayout layout)
        {
            Place(left, layout.Left);
            Place(right, layout.Right);
            Place(auto, layout.Auto);
            Place(move, layout.Move);
            moveLabel.fontSize = Mathf.RoundToInt(layout.Move.height * .17f);
            label.fontSize = Mathf.RoundToInt(layout.Auto.height * .205f);
        }

        private static void Place(RectTransform control, Rect rect)
        {
            control.anchoredPosition = rect.position;
            control.sizeDelta = rect.size;
        }

        public void SetAutoFocus(bool enabled)
        {
            if (displayedAutoFocus == enabled) return;
            displayedAutoFocus = enabled;
            face.color = enabled ? Color.white : new Color(.55f, .65f, .75f);
            label.text = enabled ? "AUTO\nON" : "AUTO\nOFF";
            label.color = enabled ? CameraButton.Gold : Color.white;
        }

        public void SetMovement(bool available, bool previewing)
        {
            if (move.gameObject.activeSelf != available) move.gameObject.SetActive(available);
            if (displayedMovement == previewing) return;
            displayedMovement = previewing;
            moveLabel.text = previewing ? "CANCEL" : "MOVE";
            moveLabel.color = previewing ? CameraButton.Gold : new Color32(143, 228, 255, 255);
        }

        public void Show(bool show) => root.gameObject.SetActive(show);
    }
}
