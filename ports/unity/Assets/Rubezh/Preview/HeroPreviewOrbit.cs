using System;

namespace Rubezh.Preview
{
    // Pure input state for the 3D inspection view. Owns only a single pointer
    // and never affects match movement or camera. One preview-width drag = 360°.
    internal sealed class HeroPreviewOrbit
    {
        private int? pointer;
        private float lastX, width;
        internal float Yaw { get; private set; }
        internal bool Active => pointer.HasValue;
        internal bool Owns(int id) => pointer == id;

        internal bool Begin(int id, float x, float previewWidth, bool inside)
        {
            if (Active || !inside || !Finite(x) || !Finite(previewWidth) || previewWidth <= 0f)
                return false;
            pointer = id;
            lastX = x;
            width = previewWidth;
            return true;
        }

        internal bool Move(int id, float x)
        {
            if (!Owns(id) || !Finite(x)) return false;
            // Keep the angular state bounded even after repeated full turns.
            double delta = ((double)x - lastX) / width * 360d;
            double wrapped = (Yaw + delta) % 360d;
            Yaw = (float)(wrapped < 0d ? wrapped + 360d : wrapped);
            if (Yaw >= 360f) Yaw = 0f;
            lastX = x;
            return true;
        }

        internal void End(int id)
        {
            if (Owns(id)) Cancel();
        }

        internal void Cancel() => pointer = null;
        internal void Reset()
        {
            Cancel();
            Yaw = 0f;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
