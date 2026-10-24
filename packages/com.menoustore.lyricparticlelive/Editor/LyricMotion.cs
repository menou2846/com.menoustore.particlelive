using UnityEngine;

namespace LyricParticleLive
{
    // Pure motion math shared by LyricTimelineBuilder (Build/Evaluate) and the direction planner.
    public static class LyricMotion
    {
        public const int PathHelix = 4;
        public static readonly string[] StaggerOrderNames = { "先頭の文字から", "最後の文字から" };

        // Position of a character within the stagger sequence. Order 0 = reading order (the original behaviour).
        // Reverse only permutes the same start times, so the line's overall start/end are unchanged.
        public static int StaggerSlot(int index, int count, int order)
        {
            return order == 1 ? count - 1 - index : index;
        }

        // Displacement from the rest position for the 3D helix path (path == PathHelix).
        // The character advances along `move` while orbiting that axis with radius * strength.
        // With no move direction the helix runs along +Z. progress 0 gives zero displacement.
        public static Vector3 Helix(Vector3 move, float radius, float strength, float turns, float progress)
        {
            var axis = move.sqrMagnitude > 1e-8f ? move.normalized : new Vector3(0, 0, 1);
            var reference = Mathf.Abs(axis.y) < .99f ? new Vector3(0, 1, 0) : new Vector3(1, 0, 0);
            var side = Vector3.Cross(axis, reference).normalized;
            var lift = Vector3.Cross(axis, side);
            float angle = progress * turns * Mathf.PI * 2;
            float orbit = radius * strength;
            return move * progress + (side * (Mathf.Cos(angle) - 1) + lift * Mathf.Sin(angle)) * orbit;
        }
    }
}
