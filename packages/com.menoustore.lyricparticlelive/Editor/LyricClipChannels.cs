using System;

namespace LyricParticleLive
{
    // Unity-independent rules for which of a glyph's animated channels have to be written to the AnimationClip.
    // A channel is only left out when the clip would write a value that the Prefab/Material already holds, so the
    // evaluated pose is unchanged before, during and after playback. Anything uncertain is kept.
    public sealed class LyricClipOptions
    {
        public bool dropFixedMaterial;      // material._Distance/_Color/_Background/_BackColor (never animated; already stored in the glyph's Material)
        public bool dropConstantShader;     // material._Opacity/_Scatter/_Glitch/_Warp/_Phase/_Glow that never leave their initial value (+ _Phase when _Warp is 0)
        public bool dropConstantTransform;  // Transform channels that never leave their initial pose (flat-mesh export only; the FBX Prefab has a different rest pose)

        // Exactly what MakeClip wrote before this option existed.
        public static LyricClipOptions Legacy { get { return new LyricClipOptions(); } }
        public static LyricClipOptions Lean { get { return new LyricClipOptions { dropFixedMaterial = true, dropConstantShader = true, dropConstantTransform = true }; } }
    }

    public sealed class LyricClipStats
    {
        public int glyphs, bindings, keys;
        public int droppedFixedMaterial, droppedConstantShader, droppedConstantTransform, droppedUnneededPhase;
        public int droppedKeysEstimate;   // constant curves count as 2 keys (what Linear() leaves), an unneeded _Phase as its raw samples
        public int DroppedBindings { get { return droppedFixedMaterial + droppedConstantShader + droppedConstantTransform + droppedUnneededPhase; } }
        public int BindingsBefore { get { return bindings + DroppedBindings; } }
        public int KeysBeforeEstimate { get { return keys + droppedKeysEstimate; } }
    }

    public sealed class LyricChannelPlan
    {
        public bool[] keep = new bool[LyricClipChannels.Count];
        public int droppedTransform, droppedShader, droppedPhase;
    }

    public static class LyricClipChannels
    {
        public const int Count = 15, TransformCount = 9;
        public const int Opacity = 9, Scatter = 10, Glitch = 11, Warp = 12, Phase = 13, Glow = 14;
        // Same order as the sample arrays: pos xyz, euler xyz, scale xyz, then the six shader channels.
        public static readonly string[] Properties = {
            "m_LocalPosition.x", "m_LocalPosition.y", "m_LocalPosition.z",
            "localEulerAnglesRaw.x", "localEulerAnglesRaw.y", "localEulerAnglesRaw.z",
            "m_LocalScale.x", "m_LocalScale.y", "m_LocalScale.z",
            "material._Opacity", "material._Scatter", "material._Glitch", "material._Warp", "material._Phase", "material._Glow" };

        // True only when every sample is exactly the initial value (NaN never counts as constant).
        public static bool IsConstant(float[] samples, float initial)
        {
            if (samples == null || samples.Length == 0) return false;
            for (int i = 0; i < samples.Length; i++) if (!(samples[i] == initial)) return false;
            return true;
        }

        // samples[channel][k]: the value MakeClip would key; initial[channel]: the value the Prefab/Material holds without animation.
        // transformStateMatches / shaderStateMatches: the caller verified the live Transform / Material really holds 'initial'.
        public static LyricChannelPlan Plan(float[][] samples, float[] initial, LyricClipOptions options, bool transformStateMatches, bool shaderStateMatches)
        {
            if (samples == null || initial == null || samples.Length != Count || initial.Length != Count) throw new ArgumentException("15 channels expected");
            options = options ?? LyricClipOptions.Legacy;
            var plan = new LyricChannelPlan();
            bool dropTransform = options.dropConstantTransform && transformStateMatches;
            bool dropShader = options.dropConstantShader && shaderStateMatches;
            for (int n = 0; n < Count; n++)
            {
                plan.keep[n] = true;
                bool constant = IsConstant(samples[n], initial[n]);
                if (n < TransformCount) { if (dropTransform && constant) { plan.keep[n] = false; plan.droppedTransform++; } }
                else if (dropShader && constant) { plan.keep[n] = false; plan.droppedShader++; }
            }
            // Position, Rotation and Scale are written as XYZ groups: Unity does not evaluate a component that has no curve
            // as the Prefab value once its sibling is animated (it can read 0). One animated component keeps all three.
            for (int g = 0; g < TransformCount; g += 3)
            {
                bool any = plan.keep[g] || plan.keep[g + 1] || plan.keep[g + 2];
                for (int k = g; any && k < g + 3; k++)
                    if (!plan.keep[k]) { plan.keep[k] = true; plan.droppedTransform--; }
            }
            // The shader reads _Phase only through _Warp (vertex wobble). With _Warp fixed at 0 the value cannot be seen.
            if (dropShader && plan.keep[Phase] && IsConstant(samples[Warp], 0f) && initial[Warp] == 0f) { plan.keep[Phase] = false; plan.droppedPhase++; }
            return plan;
        }

        // Value a player sees for a channel: the animated sample when the binding exists, otherwise what the Prefab/Material holds.
        public static float Effective(LyricChannelPlan plan, int channel, float animatedSample, float initial)
        {
            return plan.keep[channel] ? animatedSample : initial;
        }
    }
}
