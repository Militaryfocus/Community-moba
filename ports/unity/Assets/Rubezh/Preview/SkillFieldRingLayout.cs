using System;
using System.Numerics;

namespace Rubezh.Preview
{
    // Geometry policy shared by the Unity scene builder and headless tests.
    // Diameter is one world unit before scaling to the simulation radius.
    public static class SkillFieldRingLayout
    {
        public const int Segments = 48;
        public const float OuterRadius = .5f;
        public const float InnerRadius = .445f;

        public static float Opacity(bool active) => active ? .85f : .52f;

        public static (Vector2[] Vertices, int[] Indices) Create()
        {
            var vertices = new Vector2[Segments * 2];
            var indices = new int[Segments * 6];
            for (int i = 0; i < Segments; i++)
            {
                float angle = 2f * MathF.PI * i / Segments;
                var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                int current = 2 * i;
                int next = 2 * ((i + 1) % Segments);
                vertices[current] = direction * OuterRadius;
                vertices[current + 1] = direction * InnerRadius;
                int at = i * 6;
                indices[at] = current;
                indices[at + 1] = next;
                indices[at + 2] = current + 1;
                indices[at + 3] = current + 1;
                indices[at + 4] = next;
                indices[at + 5] = next + 1;
            }
            return (vertices, indices);
        }
    }
}
