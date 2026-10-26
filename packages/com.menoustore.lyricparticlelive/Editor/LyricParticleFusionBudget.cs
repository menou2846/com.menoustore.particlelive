using System;
using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // Particle Fusion output size control (Phase B3B), Unity-independent.
    // Full keeps every event (B2.1 behaviour). Balanced / Light omit events ON PURPOSE with fixed rules; every omission is counted in the plan.
    // Nothing here looks at lyric text: the rules use only event time, track, line and character order, so they are deterministic and never
    // depend on word-boundary analysis. Nothing is removed automatically because a plan is "too big": that only produces advice.

    public static class LyricFusionBudget
    {
        // Decides which events of ONE layer are kept. Returns a flag per input event (same order as `events`); false = omitted by the preset.
        // thinning == null means "keep everything". Accent ranges keep every event of that layer inside them, whatever the thinning says.
        //   1. keepEvery  per (track, line) in time order: keeps indices 0, N, 2N ...  (0 = none)
        //   2. minSpacing per track: an event closer than minSpacing to the previously kept one is omitted
        //   3. maxPerLine per (track, line): at most that many, evenly spread, first and last kept
        public static bool[] Select(IList<LyricGpuEvent> events, string layerName, LyricLayerThinning thinning, IList<LyricParticleAccent> accents)
        {
            int n = events.Count;
            var keep = new bool[n];
            if (thinning == null) { for (int i = 0; i < n; i++) keep[i] = true; return keep; }

            var order = new List<int>(n);
            for (int i = 0; i < n; i++) order.Add(i);
            order.Sort(delegate (int a, int b)
            {
                var x = events[a]; var y = events[b];
                int c = x.time.CompareTo(y.time);
                if (c != 0) return c;
                c = x.line.CompareTo(y.line);
                if (c != 0) return c;
                c = x.character.CompareTo(y.character);
                if (c != 0) return c;
                c = x.planTrack.CompareTo(y.planTrack);
                return c != 0 ? c : a.CompareTo(b);
            });

            var exempt = new bool[n];
            if (accents != null)
                for (int i = 0; i < n; i++)
                    foreach (var a in accents)
                        if (a != null && events[i].time >= a.start && events[i].time <= a.end && (string.IsNullOrEmpty(a.layer) || a.layer == layerName)) { exempt[i] = true; break; }

            // 1. keepEvery
            var seq = new Dictionary<string, int>();
            foreach (int i in order)
            {
                string key = events[i].planTrack + "|" + events[i].line;
                int index; seq.TryGetValue(key, out index); seq[key] = index + 1;
                keep[i] = exempt[i] || (thinning.keepEvery > 0 && index % thinning.keepEvery == 0);
            }
            // 2. minSpacing
            if (thinning.minSpacing > 0)
            {
                var last = new Dictionary<int, float>();
                foreach (int i in order)
                {
                    if (!keep[i]) continue;
                    float t = events[i].time, previous;
                    if (!exempt[i] && last.TryGetValue(events[i].planTrack, out previous) && t - previous < thinning.minSpacing) { keep[i] = false; continue; }
                    last[events[i].planTrack] = t;
                }
            }
            // 3. maxPerLine
            if (thinning.maxPerLine > 0)
            {
                var perLine = new Dictionary<string, List<int>>(); var lineOrder = new List<string>();
                foreach (int i in order)
                {
                    if (!keep[i] || exempt[i]) continue;
                    string key = events[i].planTrack + "|" + events[i].line;
                    List<int> list;
                    if (!perLine.TryGetValue(key, out list)) { list = new List<int>(); perLine[key] = list; lineOrder.Add(key); }
                    list.Add(i);
                }
                foreach (var key in lineOrder)
                {
                    var list = perLine[key]; int m = list.Count, max = thinning.maxPerLine;
                    if (m <= max) continue;
                    var chosen = new HashSet<int>();
                    for (int j = 0; j < max; j++) chosen.Add(max == 1 ? 0 : (int)Math.Round(j * (double)(m - 1) / (max - 1)));
                    for (int k = 0; k < m; k++) if (!chosen.Contains(k)) keep[list[k]] = false;
                }
            }
            return keep;
        }

        public static LyricLayerThinning ThinningFor(LyricParticleFusionSettings s, string layerName)
        {
            if (s.thinning == null) return null;
            foreach (var t in s.thinning) if (t != null && t.layer == layerName) return t;
            return null;
        }

        // Particles per burst after the layer's countScale (never below 1, and equal to layer.count when there is no thinning entry).
        public static int ParticlesPerBurst(LyricParticleLayer layer, LyricLayerThinning thinning)
        {
            float scale = thinning == null ? 1 : thinning.countScale;
            return Math.Max(1, (int)Math.Round(layer.count * (double)scale));
        }
    }

    // The three presets. Applying one REWRITES the thinning list (and the grouping), so everything stays editable by hand afterwards;
    // editing the list does not change the stored preset name unless the caller marks it Custom.
    public static class LyricParticleBudgets
    {
        public static readonly string[] Names = { "Full（全イベント・B2.1と同等）", "Balanced（重複を整理）", "Light（Dust中心・少数のParticle System）", "Custom（手動調整）" };

        public static void Apply(LyricParticleFusionSettings s, LyricParticleBudgetPreset preset)
        {
            s.budgetPreset = preset;
            if (preset == LyricParticleBudgetPreset.Custom) return;
            s.thinning.Clear();
            s.grouping = LyricParticleGrouping.PerTrack;                       // English and Japanese keep their own regions in every preset
            s.mergeIdleGap = preset == LyricParticleBudgetPreset.Light ? 8f : 0f;   // Light lets one Particle System serve several nearby lines
            if (preset == LyricParticleBudgetPreset.Full) return;
            foreach (var layer in s.layers)
            {
                if (layer == null) continue;
                var t = EntryFor(layer, preset);
                if (t != null) s.thinning.Add(t);
            }
        }

        // The preset values, chosen by the layer's style (not its name), so renamed or added layers behave sensibly.
        static LyricLayerThinning EntryFor(LyricParticleLayer layer, LyricParticleBudgetPreset preset)
        {
            var t = new LyricLayerThinning { layer = layer.name };
            if (preset == LyricParticleBudgetPreset.Balanced)
            {
                switch (layer.style)
                {
                    case LyricParticleStyle.Dust: t.keepEvery = 2; t.countScale = 1.3f; break;                   // every second glyph, a bit more dust each
                    case LyricParticleStyle.Sparks: t.maxPerLine = 4; t.countScale = 1.5f; break;               // glyphs of a line scatter together: four bursts are enough
                    case LyricParticleStyle.Gather: t.keepEvery = 2; t.countScale = 1.5f; break;
                    default: t.keepEvery = 2; break;                                                             // Flash and any other style
                }
                return t;
            }
            // Light: Appear Dust only; the other layers are silent unless an accent range brings them back.
            if (layer.style == LyricParticleStyle.Dust) { t.keepEvery = 3; t.maxPerLine = 5; t.countScale = 1.8f; }
            else t.keepEvery = 0;
            return t;
        }

        // Light-weight helper for a chorus / key phrase: every layer keeps all its events inside [start, end].
        public static LyricParticleAccent AddAccent(LyricParticleFusionSettings s, float start, float end, string layer = "")
        {
            var a = new LyricParticleAccent { start = start, end = end, layer = layer ?? "" };
            s.accents.Add(a);
            return a;
        }
    }
}
