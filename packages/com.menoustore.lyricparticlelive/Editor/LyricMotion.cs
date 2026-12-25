using UnityEngine;

namespace LyricParticleLive
{
    // Pure motion math shared by LyricTimelineBuilder (Build/Evaluate) and the direction planner.
    public static class LyricMotion
    {
        public const int PathHelix = 4;
        public static readonly string[] StaggerOrderNames = { "先頭の文字から", "最後の文字から", "中央の文字から外へ", "両端の文字から中央へ" };

        // Position of a character within the stagger sequence. Order 0 = reading order (the original behaviour).
        // Reverse only permutes the same start times, so the line's overall start/end are unchanged.
        // 3.0: 2 = from the centre outwards, 3 = from both ends inwards (two characters share a slot, so the line completes in about half the time).
        public static int StaggerSlot(int index, int count, int order)
        {
            if (order == 2 || order == 3)
            {
                int fromCenter = Mathf.FloorToInt(Mathf.Abs(index - (count - 1) / 2f) + .001f);
                return order == 2 ? fromCenter : Mathf.FloorToInt((count - 1) / 2f + .001f) - fromCenter;
            }
            return order == 1 ? count - 1 - index : index;
        }

        // ---- Motion Engine 2.0 (GPU lyric). GpuLyric.shader has the same functions with the same arithmetic. ----
        public const int EntranceFly = 14;              // CharacterStyle.entrance: the whole glyph flies in from rest + entryOffset
        public const float MaxExitSpread = 3;           // seconds: the characters of one line never leave further apart than this in total
        public static readonly string[] EnterEaseNames = { "自動（減速して止まる）", "加速（Ease In）", "減速（Ease Out）", "加速して減速（Ease In Out）", "一定速度（Linear）", "少し行き過ぎて戻る（Overshoot）", "軽く弾む（Bounce）" };
        public static readonly string[] ExitEaseNames = { "自動（一定速度）", "加速（Ease In）", "減速（Ease Out）", "加速して減速（Ease In Out）" };

        // 0..1 -> 0..1 (5 passes 1 by about 10 % before it settles, 6 touches 1 and rebounds a little). Every curve is exactly 1 at t = 1: the glyph stops at its rest position.
        public static float EnterEase(int id, float t)
        {
            if (id == 1) return t * t;
            if (id == 3) return t * t * (3 - 2 * t);
            if (id == 4) return t;
            if (id == 5) { float u = t - 1; return 1 + 2.70158f * u * u * u + 1.70158f * u * u; }
            if (id == 6) return 1 - Mathf.Abs(Mathf.Cos(t * 7.853981633974483f)) * (1 - t) * (1 - t) * (1 - t);
            return 1 - Mathf.Pow(1 - t, 3);
        }

        public static float ExitEase(int id, float t)
        {
            if (id == 1) return t * t;
            if (id == 2) return 1 - (1 - t) * (1 - t);
            if (id == 3) return t * t * (3 - 2 * t);
            return t;
        }

        // Seconds between two neighbouring exit slots, and the whole spread of a line of `count` characters.
        public static float ExitGap(float exitStagger, int count)
        {
            return exitStagger > 0 ? Mathf.Min(exitStagger, MaxExitSpread / Mathf.Max(1, count - 1)) : 0;
        }
        public static float ExitSpread(float exitStagger, int count) { return ExitGap(exitStagger, count) * Mathf.Max(0, count - 1); }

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
