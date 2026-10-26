using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LyricParticleLive
{
    // Music & Lyrics AI Director (Phase C1A), half 2/3a: turns a motion profile id + energy into ordinary lyricparticlelive.direction/1 operations.
    // Nothing new is invented here: every value goes through the existing DirectionField whitelist and its ranges, and is applied (diffed, undone,
    // timing-checked) by LyricDirectionPlanner. A profile only sets absolute values, so applying the same plan twice changes nothing the second time.
    public static class LyricMoodMotion
    {
        public const int MaxVariation = 3;
        public const float DepthRange = .3f; // metres: depth -1..1 maps to offset.z -0.3..0.3 (x / y are kept as they are)

        static float Lerp(float a, float b, float e) { return a + (b - a) * e; }

        static DirectionField Field(string name)
        {
            var f = LyricDirectionSchema.AllFields.FirstOrDefault(x => x.Name == name);
            if (f == null) throw new InvalidOperationException("演出項目「" + name + "」がありません。");
            return f;
        }

        static DirectionOp Num(string name, params float[] n)
        {
            var f = Field(name);
            foreach (float v in n)
                if (float.IsNaN(v) || float.IsInfinity(v) || v < f.Min || v > f.Max) throw new InvalidOperationException("内部エラー: 「" + name + "」の値 " + v + " が範囲外です。");
            return new DirectionOp { Field = f, Numbers = n };
        }
        static DirectionOp Flag(string name, bool value) { return new DirectionOp { Field = Field(name), Bool = value }; }
        static DirectionOp Id(string name, string id)
        {
            var f = Field(name); int i = Array.IndexOf(f.Ids, id);
            if (i < 0) throw new InvalidOperationException("内部エラー: 「" + name + "」に未対応のID「" + id + "」があります。");
            return new DirectionOp { Field = f, EnumIndex = i };
        }

        // Motion id used when the AI gives none: calm -> hush (afterglow in an outro), energetic chorus / climax -> bloom, tense bridge -> tension.
        public static string DefaultMotion(MoodSection s)
        {
            if (s.IsCalm) return s.Kind == "outro" ? "afterglow" : "hush";
            if (s.Kind == "chorus" || s.Kind == "climax" || s.Energy >= LyricMoodSchema.AccentEnergy) return "bloom";
            if ((s.Kind == "preChorus" || s.Kind == "bridge") && s.Energy >= .4f) return "tension";
            return "float";
        }

        // Operations for one line. `current` is the line's resolved style (only used to keep offset.x / offset.y when a depth is given).
        // Returns an empty list for "none".
        public static List<DirectionOp> Profile(string motion, float energy, CharacterStyle current, bool hasDepth, float depth, float[] color, int variation = 0)
        {
            float e = energy < 0 ? 0 : energy > 1 ? 1 : energy;
            int v = variation < 0 ? 0 : variation > MaxVariation ? MaxVariation : variation; // repeat number of a chorus (0 = first): opens the helix wider, floats a little more
            var ops = new List<DirectionOp>();
            switch (motion)
            {
                case "none": break;
                case "hush": // quiet and fragile: slow fade, almost no drift, dimmer
                    ops.Add(Id("entrance", "fadeIn")); ops.Add(Id("exit", "fadeOut")); ops.Add(Flag("scatterWithExit", false)); ops.Add(Flag("assembleOnEnter", false));
                    ops.Add(Num("enter", Lerp(.9f, .6f, e))); ops.Add(Num("scatterTime", 1f)); ops.Add(Num("drift", Lerp(.02f, .04f, e)));
                    ops.Add(Num("brightness", Lerp(.8f, 1.1f, e))); ops.Add(Num("stagger", Lerp(.09f, .07f, e)));
                    ops.Add(Num("glitch", 0)); ops.Add(Num("jitter", 0)); ops.Add(Num("warp", 0));
                    break;
                case "float": // gentle: rises from below and drifts away upwards
                    ops.Add(Id("entrance", "riseFromBelow")); ops.Add(Id("exit", "riseAway")); ops.Add(Flag("scatterWithExit", false)); ops.Add(Flag("assembleOnEnter", false));
                    ops.Add(Num("enter", Lerp(.7f, .5f, e))); ops.Add(Num("scatterTime", .9f)); ops.Add(Num("drift", Lerp(.04f, .08f, e) + .01f * v));
                    ops.Add(Num("brightness", Lerp(1.1f, 1.6f, e))); ops.Add(Num("stagger", Lerp(.07f, .05f, e)));
                    ops.Add(Num("glitch", 0)); ops.Add(Num("jitter", 0)); ops.Add(Num("warp", 0));
                    break;
                case "tension": // uneasy: warped entrance, shivering, receding exit
                    ops.Add(Id("entrance", "unwarp")); ops.Add(Id("exit", "recedeDepth")); ops.Add(Flag("scatterWithExit", false)); ops.Add(Flag("assembleOnEnter", false));
                    ops.Add(Num("enter", Lerp(.5f, .35f, e))); ops.Add(Num("scatterTime", .8f)); ops.Add(Num("drift", .03f));
                    ops.Add(Num("jitter", Lerp(.004f, .02f, e))); ops.Add(Num("frequency", Lerp(8f, 12f, e)));
                    ops.Add(Num("glitch", Lerp(.05f, .3f, e))); ops.Add(Num("warp", Lerp(0f, .15f, e)));
                    ops.Add(Num("brightness", Lerp(1.2f, 1.9f, e))); ops.Add(Num("stagger", .04f));
                    break;
                case "bloom": // release: gather in 3D, open into a helix, scatter wide
                    ops.Add(Id("entrance", "assemble3D")); ops.Add(Flag("assembleOnEnter", true)); ops.Add(Num("entryDistance", Lerp(.8f, 1.4f, e) + .2f * v));
                    ops.Add(Id("exit", "scatter")); ops.Add(Flag("scatterWithExit", true));
                    ops.Add(Num("enter", Lerp(.6f, .8f, e))); ops.Add(Num("scatterTime", Lerp(.8f, 1.1f, e))); ops.Add(Num("scatterDistance", Lerp(.5f, 1f, e) + .1f * v));
                    ops.Add(Id("path", "helix")); ops.Add(Num("radius", Lerp(.05f, .12f, e) + .03f * v)); ops.Add(Num("turns", 1 + v)); ops.Add(Num("pathStrength", 1));
                    ops.Add(Num("move", 0, Lerp(.05f, .12f, e), 0));
                    ops.Add(Num("brightness", Lerp(1.8f, 2.8f, e))); ops.Add(Num("stagger", .05f));
                    ops.Add(Num("glitch", 0)); ops.Add(Num("jitter", 0)); ops.Add(Num("warp", 0));
                    break;
                case "afterglow": // lingering: slow fade, long tail, dim
                    ops.Add(Id("entrance", "fadeIn")); ops.Add(Id("exit", "fadeOut")); ops.Add(Flag("scatterWithExit", false)); ops.Add(Flag("assembleOnEnter", false));
                    ops.Add(Num("enter", Lerp(1f, .7f, e))); ops.Add(Num("scatterTime", Lerp(1.4f, 1f, e))); ops.Add(Num("drift", .02f));
                    ops.Add(Num("brightness", Lerp(.7f, 1f, e))); ops.Add(Num("stagger", .09f));
                    ops.Add(Num("glitch", 0)); ops.Add(Num("jitter", 0)); ops.Add(Num("warp", 0));
                    break;
                default: throw new InvalidOperationException("内部エラー: 未対応の演出プロファイル「" + motion + "」");
            }
            if (hasDepth && current != null) ops.Add(Num("offset", current.offset.x, current.offset.y, depth * DepthRange));
            if (color != null) ops.Add(Num("color", color[0], color[1], color[2], color[3]));
            return ops;
        }
    }
}
