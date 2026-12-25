#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Simulation
{
    // Presentation input state, independent of Android touch and Unity rendering.
    internal sealed class MinimapCamera
    {
        private readonly Vector2 half;
        private readonly Vector2[] lanes;
        private int? owner;
        private uint choice;
        private Vector2 origin;
        private bool released, dragged;
        public Vector2? Focus { get; private set; }

        public MinimapCamera(Vector2 halfExtent, float[] laneX) : this(halfExtent, Array.ConvertAll(laneX, x => new Vector2(x, 0))) { }

        public MinimapCamera(Vector2 halfExtent, Vector2[] laneCenters)
        {
            if (!(halfExtent.X > 0f) || !(halfExtent.Y > 0f) ||
                float.IsInfinity(halfExtent.X + halfExtent.Y))
                throw new ArgumentOutOfRangeException(nameof(halfExtent));
            half = halfExtent;
            lanes = (Vector2[])laneCenters.Clone();
        }

        public Vector2 Project(Vector2 world) => new Vector2((world.X / half.X + 1f) * .5f,
            (1f - world.Y / half.Y) * .5f);

        public Vector2 Unproject(Vector2 unit)
        {
            unit = Vector2.Clamp(unit, Vector2.Zero, Vector2.One);
            return new Vector2(unit.X * 2f - 1f, 1f - unit.Y * 2f) * half;
        }

        public int? Pointer => owner;
        public bool Owns(int id) => owner == id;
        public bool Begin(int id, Vector2 unit, uint blessingDeadline)
        {
            if (owner.HasValue || unit.X < 0f || unit.X > 1f || unit.Y < 0f || unit.Y > 1f)
                return false;
            owner = id;
            origin = unit;
            choice = blessingDeadline;
            released = dragged = false;
            if (choice == 0) Focus = Unproject(unit);
            return true;
        }

        public void Move(int id, Vector2 unit, Vector2 pixelsPerUnit, float slop)
        {
            if (!Owns(id) || released) return;
            if (choice == 0) Focus = Unproject(unit);
            else if (((unit - origin) * pixelsPerUnit).LengthSquared() > slop * slop) dragged = true;
        }

        public int End(int id, Vector2 unit, Vector2 pixelsPerUnit, float slop, uint blessingDeadline, bool canceled)
        {
            if (!Owns(id)) return -1;
            if (!canceled) Move(id, unit, pixelsPerUnit, slop);
            owner = null;
            if (canceled && choice == 0) Focus = null;
            if (released || canceled || dragged || choice == 0 || choice != blessingDeadline ||
                unit.X < 0f || unit.X > 1f || unit.Y < 0f || unit.Y > 1f) return -1;
            var world = Unproject(unit);
            int closest = -1;
            float best = float.PositiveInfinity;
            for (int i = 0; i < lanes.Length; i++)
            {
                float distance = Vector2.DistanceSquared(lanes[i], world);
                if (distance >= best) continue;
                best = distance;
                closest = i;
            }
            return closest;
        }

        // Preserve a deliberate overview while the player uses a second
        // finger on the joystick. Movement resumes normal follow after release.
        public void FollowOnMovement()
        {
            if (owner.HasValue && choice == 0 && !released) return;
            FollowHero();
        }

        public void FollowHero()
        {
            Focus = null;
            released = owner.HasValue;
        }
    }
}
