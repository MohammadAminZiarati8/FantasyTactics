using System;
using System.Collections.Generic;
using Game.App;
using UnityEngine;

namespace Game.View
{
    [Serializable]
    internal sealed class BattleCameraSettings
    {
        [Range(20, 85)] public float Inclination = 45;
        [Range(1, 180)] public int RotationStep = 90;
        [Min(.05f)] public float RotationSeconds = .28f;
        [Range(.5f, 1)] public float MinZoom = .8f;
        [Range(1, 5)] public float MaxZoom = 3;
        [Min(.05f)] public float FocusSeconds = .32f;
        [Range(0, .3f)] public float FocusMargin = .1f;
        public bool AutoFocus = true;
    }

    public sealed class BattleCamera
    {
        private readonly Camera camera;
        private readonly BattleCameraSettings settings;
        private readonly BattlefieldGrid grid;
        private readonly Plane plane;
        private readonly float horizontal, vertical, lift, distance;
        private Vector3 pivot, focusStart, focusEnd;
        private Rect view;
        private float zoom = 1, rotationTime, focusTime;
        private readonly Queue<int> queuedSteps = new();
        private int yaw, rotationDirection;
        private bool focusing, automatic, autoFocus;

        public bool AutoFocus
        {
            get => autoFocus;
            set
            {
                autoFocus = value;
                if (!value && automatic) focusing = false;
            }
        }

        internal bool ManualControl { get; set; }
        internal bool Rotating => rotationDirection != 0;

        internal BattleCamera(Camera camera, BattlefieldGrid grid, MeshRenderer[] renderers,
            BattleCameraSettings settings)
        {
            this.camera = camera;
            this.grid = grid;
            this.settings = settings;
            AutoFocus = settings.AutoFocus;
            pivot = grid.Root.position;
            plane = new Plane(grid.Root.up, pivot);

            // Project the same geometry into all four cardinal views. A single fit keeps
            // zoom stable through turns, including rectangular boards and tall features.
            var inverse = Quaternion.Inverse(grid.Root.rotation);
            float pitch = settings.Inclination * Mathf.Deg2Rad;
            float top = 0, bottom = 0, radius = 0;
            foreach (var renderer in renderers)
            {
                var bounds = renderer.bounds;
                for (int i = 0; i < 8; ++i)
                {
                    var corner = new Vector3((i & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (i & 2) == 0 ? bounds.min.y : bounds.max.y, (i & 4) == 0 ? bounds.min.z : bounds.max.z);
                    var local = inverse * (corner - pivot);
                    float extent = Mathf.Max(Mathf.Abs(local.x), Mathf.Abs(local.z));
                    horizontal = Mathf.Max(horizontal, extent);
                    float height = local.y * Mathf.Cos(pitch);
                    top = Mathf.Max(top, height + extent * Mathf.Sin(pitch));
                    bottom = Mathf.Min(bottom, height - extent * Mathf.Sin(pitch));
                    radius = Mathf.Max(radius, local.magnitude);
                }
            }
            vertical = (top - bottom) * .5f;
            lift = (top + bottom) * .5f;
            // Panning can put the pivot at the opposite corner from a visible renderer.
            distance = radius * 2 + camera.nearClipPlane + grid.CellSize;
            camera.farClipPlane = distance * 2;
            camera.orthographic = true;
            SetView(new Rect(0, 0, 1, 1));
        }

        internal void SetView(Rect normalizedArea)
        {
            view = normalizedArea;
            focusing = false;
            Apply();
        }

        private void Apply()
        {
            float angle = yaw + rotationDirection * settings.RotationStep *
                Mathf.SmoothStep(0, 1, rotationTime / settings.RotationSeconds);
            var rotation = grid.Root.rotation * Quaternion.Euler(settings.Inclination, angle, 0);
            float size = 1.08f * Mathf.Max(vertical / view.height, horizontal / (camera.aspect * view.width)) / zoom;
            camera.orthographicSize = size;
            var offset = new Vector3((.5f - view.center.x) * 2 * size * camera.aspect,
                lift + (.5f - view.center.y) * 2 * size, -distance);
            camera.transform.SetPositionAndRotation(pivot + rotation * offset, rotation);
        }

        internal void Tick(float seconds)
        {
            if (Rotating)
            {
                rotationTime += seconds;
                while (Rotating && rotationTime >= settings.RotationSeconds)
                {
                    yaw = (yaw + rotationDirection * settings.RotationStep + 360) % 360;
                    rotationTime -= settings.RotationSeconds;
                    rotationDirection = queuedSteps.Count == 0 ? 0 : queuedSteps.Dequeue();
                }
                Apply();
            }
            if (!focusing) return;
            focusTime += seconds;
            pivot = Vector3.Lerp(focusStart, focusEnd, Mathf.SmoothStep(0, 1, focusTime / settings.FocusSeconds));
            focusing = focusTime < settings.FocusSeconds;
            Apply();
        }

        internal void Rotate(int direction)
        {
            StopFocus();
            if (Rotating) queuedSteps.Enqueue(direction);
            else
            {
                rotationDirection = direction;
                rotationTime = 0;
            }
        }

        private Vector3 OnBoard(Vector2 point)
        {
            var ray = camera.ScreenPointToRay(point);
            plane.Raycast(ray, out float distanceAlongRay);
            return ray.GetPoint(distanceAlongRay);
        }

        internal Vector2 Project(Vector3 world) => camera.WorldToScreenPoint(world);
        internal float PixelsPerCell => grid.CellSize * camera.pixelHeight / (2 * camera.orthographicSize);

        public bool TryPick(Vector2 point, out CellPosition cell)
        {
            cell = default;
            return camera.pixelRect.Contains(point) && grid.TryWorldToCell(OnBoard(point), out cell);
        }

        private Vector3 Clamp(Vector3 point)
        {
            var local = grid.Root.InverseTransformPoint(point);
            float x = grid.Columns * grid.CellSize * .5f;
            float z = grid.Rows * grid.CellSize * .5f;
            return grid.Root.TransformPoint(new Vector3(Mathf.Clamp(local.x, -x, x), 0, Mathf.Clamp(local.z, -z, z)));
        }

        internal void Pan(Vector2 from, Vector2 to)
        {
            StopFocus();
            pivot = Clamp(pivot + OnBoard(from) - OnBoard(to));
            Apply();
        }

        internal void Zoom(Vector2 anchor, float factor)
        {
            StopFocus();
            float next = Mathf.Clamp(zoom * factor, settings.MinZoom, settings.MaxZoom);
            if (next == zoom) return;
            var fixedPoint = OnBoard(anchor);
            zoom = next;
            Apply();
            pivot = Clamp(pivot + fixedPoint - OnBoard(anchor));
            Apply();
        }

        internal void StopFocus() => focusing = false;

        internal void Focus(Bounds actor, bool onTurn)
        {
            if (Rotating || (onTurn && (!AutoFocus || ManualControl || (focusing && !automatic)))) return;
            StopFocus();
            // The orthographic projection of a world AABB is symmetric about its centre.
            var eye = camera.transform;
            float Extent(Vector3 axis) => Mathf.Abs(axis.x) * actor.extents.x +
                Mathf.Abs(axis.y) * actor.extents.y + Mathf.Abs(axis.z) * actor.extents.z;
            float height = 2 * camera.orthographicSize;
            var half = new Vector2(Extent(eye.right) / (height * camera.aspect), Extent(eye.up) / height);
            Vector2 centre = camera.WorldToViewportPoint(actor.center);
            var delta = centre - view.center;
            var available = view.size * .5f - half;
            if (!onTurn && Mathf.Abs(delta.x) <= available.x && Mathf.Abs(delta.y) <= available.y) return;
            available = Vector2.Max(Vector2.zero, available - view.size * settings.FocusMargin);
            var target = view.center + new Vector2(Mathf.Clamp(delta.x, -available.x, available.x),
                Mathf.Clamp(delta.y, -available.y, available.y));
            if (target == centre) return;
            focusStart = pivot;
            focusEnd = Clamp(pivot + OnBoard(camera.ViewportToScreenPoint(centre)) -
                OnBoard(camera.ViewportToScreenPoint(target)));
            automatic = onTurn;
            focusing = true;
            focusTime = 0;
        }
    }
}
