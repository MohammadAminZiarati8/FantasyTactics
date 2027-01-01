using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

[assembly: InternalsVisibleTo("Game.BattleInput.Tests")]

namespace Game.View
{
    // One session lasts until every pointer has lifted, including contacts owned by UI.
    internal sealed class BattleGestures
    {
        private enum Mode { Pending, Pan, Pinch, Suppressed }

        private readonly Dictionary<int, Vector2> contacts = new();
        private readonly float holdSeconds;
        private float dragSquared;
        private Mode mode;
        private Vector2 origin;
        private double began;
        private int first, second;

        public event Action<Vector2> Tap, Hold;
        public event Action<Vector2, Vector2> Pan;
        public event Action<Vector2, float> Zoom;
        public bool IsBusy => contacts.Count != 0;

        public BattleGestures(float dragPixels, float holdSeconds)
        {
            SetDragThreshold(dragPixels);
            this.holdSeconds = holdSeconds;
        }

        public void SetDragThreshold(float pixels)
        {
            Suppress();
            dragSquared = pixels * pixels;
        }

        public void Begin(int id, Vector2 point, double time, bool blocked)
        {
            if (!contacts.TryAdd(id, point)) return;
            if (contacts.Count == 1)
            {
                first = id;
                origin = point;
                began = time;
                mode = Mode.Pending;
            }
            else if (contacts.Count == 2 && mode != Mode.Suppressed && id >= 0 && first >= 0)
            {
                second = id;
                // Finger events arrive one at a time. Keep their initial midpoint fixed
                // so a symmetric pinch doesn't pan as the two samples arrive.
                origin = (contacts[first] + point) * .5f;
                mode = Mode.Pinch;
            }
            else Suppress();
            if (blocked) Suppress();
        }

        public void Move(int id, Vector2 point, bool blocked)
        {
            if (!contacts.TryGetValue(id, out var previous)) return;
            if (blocked) Suppress();
            contacts[id] = point;
            if (mode == Mode.Pending && (point - origin).sqrMagnitude >= dragSquared)
            {
                mode = Mode.Pan;
                previous = origin;
            }
            if (point == previous) return;
            if (mode == Mode.Pan) Pan?.Invoke(previous, point);
            if (mode != Mode.Pinch) return;
            var other = contacts[id == first ? second : first];
            float before = Vector2.Distance(previous, other);
            float after = Vector2.Distance(point, other);
            if (before >= 1 && after >= 1 && before != after)
                Zoom?.Invoke(origin, after / before);
        }

        public void Tick(double time)
        {
            if (mode != Mode.Pending || !IsBusy || time - began < holdSeconds) return;
            Suppress();
            Hold?.Invoke(origin);
        }

        public void End(int id, Vector2 point, double time, bool blocked)
        {
            if (!contacts.ContainsKey(id)) return;
            Move(id, point, blocked);
            Tick(time);
            bool tapped = mode == Mode.Pending;
            Suppress();
            contacts.Remove(id);
            if (tapped) Tap?.Invoke(point);
        }

        public void Suppress() => mode = Mode.Suppressed;
        public void Reset() => contacts.Clear();
    }
}
