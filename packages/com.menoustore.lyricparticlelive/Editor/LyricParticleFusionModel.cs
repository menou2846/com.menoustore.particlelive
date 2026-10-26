using System;
using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // Particle Fusion V1 (Phase B2), Unity-independent half 1/2: the DIRECTION data (what particle look is attached to which lyric event).
    // It is deliberately separate from the events (LyricGpuEvent: when / where) so that a future AI Director can pick or edit presets
    // without touching the event generation. Nothing here changes LyricSong / LyricPerformance or the GPU lyric output.

    public enum LyricParticleStyle
    {
        Dust,     // soft particles that drift slowly in the region
        Sparks,   // fast, short particles that fly outward from the region centre
        Gather,   // particles on the region shell that converge inward
        Flash     // a few large, short-lived soft glows
    }

    public enum LyricParticleGrouping
    {
        PerLayer,   // one emitter per layer (fewest Particle Systems)
        PerTrack,   // one emitter per layer and track (default)
        PerLine     // one emitter per layer, track and line (closest to the glyphs)
    }

    // Output size presets (Phase B3B). Full = every event (identical to B2.1). Balanced / Light thin events on purpose and record it.
    // Custom = the thinning list was edited by hand after (or without) applying a preset.
    public enum LyricParticleBudgetPreset
    {
        Full,
        Balanced,
        Light,
        Custom
    }

    // Deterministic, per-layer event thinning. All rules are plain functions of the event times / track / line / character order,
    // never of text analysis, so the same input and settings always give the same events (see LyricFusionBudget.Select).
    [Serializable]
    public class LyricLayerThinning
    {
        public string layer = "";       // LyricParticleLayer.name this entry belongs to
        public int keepEvery = 1;       // 1 = every event; N = every Nth event of each (track, line) in time order (the first is always kept); 0 = none
        public float minSpacing;        // seconds; an event closer than this to the previous kept event of the same layer and track is omitted (0 = off)
        public int maxPerLine;          // 0 = unlimited; otherwise at most this many per (track, line), spread evenly including first and last
        public float countScale = 1;    // multiplies the particles per burst, to keep the look when events are fewer

        public LyricLayerThinning Copy() { return (LyricLayerThinning)MemberwiseClone(); }
    }

    // A time range in which thinning is lifted (chorus, key phrases): every event of the layer inside it is kept, even if the preset removes the layer.
    [Serializable]
    public class LyricParticleAccent
    {
        public float start, end;        // seconds on the shared _SongTime axis, start <= time <= end
        public string layer = "";       // layer name; empty = every layer

        public LyricParticleAccent Copy() { return (LyricParticleAccent)MemberwiseClone(); }
    }

    // Where the particles of a layer are placed: at the position the trigger event itself reports, or where the same glyph is
    // when its entrance has finished (an Appear event is reported at the glyph's displaced entrance position, e.g. far behind it).
    public enum LyricParticleAnchor
    {
        Event,
        Assembled
    }

    // One particle look bound to one lyric event kind. Values are plain numbers so they can be edited in the Inspector.
    [Serializable]
    public class LyricParticleLayer
    {
        public string name = "Layer";
        public bool enabled = true;
        public LyricGpuEventKind trigger = LyricGpuEventKind.Appear;
        public int track = -1;                 // plan track index (order of the enabled tracks in the export); -1 = every track
        public LyricParticleStyle style = LyricParticleStyle.Dust;
        public LyricParticleAnchor anchor = LyricParticleAnchor.Event;
        public Color color = new Color(.7f, .9f, 1f, 1f);
        public float brightness = 1;           // multiplies the colour (HDR-ish glow)
        public int count = 6;                  // particles per event
        public float size = .03f;              // start size (m)
        public float sizeVariation = .5f;      // 0..1, smaller random size down to size * (1 - variation)
        public float lifetime = 1.2f;          // seconds (the maximum; the minimum is lifetime * (1 - lifetimeVariation))
        public float lifetimeVariation = .3f;
        public float speed = .1f;              // m/s, >= 0. Gather uses it inward.
        public float spread = 1;               // multiplies the region padding around the glyph events
        public float gravity;                  // Particle System gravity modifier (negative = rise)
        public bool stretch;                   // stretched billboard (sparks)

        public LyricParticleLayer Copy() { return (LyricParticleLayer)MemberwiseClone(); }
    }

    // Editor-side settings asset: the layers plus the emitter/timing policy. Lives in the Editor folder like LyricSong.
    public class LyricParticleFusionSettings : ScriptableObject
    {
        public const int MaxLayers = 16;
        public LyricParticleGrouping grouping = LyricParticleGrouping.PerTrack;
        public float regionPadding = .15f;      // m, added around the events of one activity window
        public float leadSeconds = .1f;         // an emitter is switched on this long before its first burst
        public float restartGap = .05f;         // activity windows closer than this are merged (an emitter needs one inactive moment to restart)
        public float mergeIdleGap;              // B3B: also merge windows separated by up to this many seconds of silence (0 = off, as in B2.1). A merged Particle System stays switched on, emitting nothing, while it waits; fewer systems.
        public int maxBurstsPerEmitter = 1000; // B3B: raised from 400 / 2000 so that Light can plan a full-length song; only affects newly created settings
        public int maxBurstsTotal = 4000;
        public int maxParticlesTotal = 3000;    // limit for the global peak of simultaneously alive particles
        public List<LyricParticleLayer> layers = new List<LyricParticleLayer>();

        // Output size (B3B). The defaults reproduce B2.1 exactly: no thinning, no accents.
        public LyricParticleBudgetPreset budgetPreset = LyricParticleBudgetPreset.Full;
        public List<LyricLayerThinning> thinning = new List<LyricLayerThinning>();
        public List<LyricParticleAccent> accents = new List<LyricParticleAccent>();
        public int softMaxParticleSystems = 64; // advice only: above this the plan warns and suggests a lighter preset, nothing is removed automatically

        public LyricParticleFusionSettings Clone()
        {
            var c = ScriptableObject.CreateInstance<LyricParticleFusionSettings>();
            c.name = name; c.grouping = grouping; c.regionPadding = regionPadding; c.leadSeconds = leadSeconds; c.restartGap = restartGap; c.mergeIdleGap = mergeIdleGap;
            c.maxBurstsPerEmitter = maxBurstsPerEmitter; c.maxBurstsTotal = maxBurstsTotal; c.maxParticlesTotal = maxParticlesTotal;
            c.budgetPreset = budgetPreset; c.softMaxParticleSystems = softMaxParticleSystems;
            foreach (var l in layers) c.layers.Add(l == null ? null : l.Copy());
            foreach (var t in thinning) c.thinning.Add(t == null ? null : t.Copy());
            foreach (var a in accents) c.accents.Add(a == null ? null : a.Copy());
            return c;
        }

        public static LyricParticleFusionSettings CreateDefault()
        {
            var s = ScriptableObject.CreateInstance<LyricParticleFusionSettings>();
            s.name = "ParticleFusionSettings";
            s.layers.AddRange(LyricParticlePresets.AppearDust());
            s.layers.AddRange(LyricParticlePresets.ScatterSparks());
            s.layers.AddRange(LyricParticlePresets.RebuildGlow());
            return s;
        }

        void ValidateBudget(List<string> errors)
        {
            if (!Enum.IsDefined(typeof(LyricParticleBudgetPreset), budgetPreset)) errors.Add("不明なプリセットです。");
            var names = new List<string>();
            foreach (var l in layers) if (l != null) names.Add(l.name);
            var seen = new List<string>();
            if (thinning == null) { errors.Add("間引き設定がありません。"); }
            else
                for (int i = 0; i < thinning.Count; i++)
                {
                    var t = thinning[i]; string p = "間引き" + (i + 1) + (t == null ? "" : "「" + t.layer + "」") + "：";
                    if (t == null) { errors.Add(p + "空です。"); continue; }
                    if (!names.Contains(t.layer)) errors.Add(p + "対応するレイヤーがありません。");
                    if (seen.Contains(t.layer)) errors.Add(p + "同じレイヤーの間引きが重複しています。");
                    seen.Add(t.layer);
                    if (t.keepEvery < 0 || t.keepEvery > 1000) errors.Add(p + "Keep Everyは0〜1000にしてください。");
                    if (!Finite(t.minSpacing) || t.minSpacing < 0 || t.minSpacing > 60) errors.Add(p + "Min Spacingは0〜60秒にしてください。");
                    if (t.maxPerLine < 0 || t.maxPerLine > 1000) errors.Add(p + "Max Per Lineは0〜1000にしてください。");
                    if (!Finite(t.countScale) || t.countScale <= 0 || t.countScale > 8) errors.Add(p + "Count Scaleは0より大きく8以下にしてください。");
                }
            if (accents == null) { errors.Add("アクセント範囲がありません。"); return; }
            for (int i = 0; i < accents.Count; i++)
            {
                var a = accents[i]; string p = "アクセント" + (i + 1) + "：";
                if (a == null) { errors.Add(p + "空です。"); continue; }
                if (!Finite(a.start) || !Finite(a.end) || a.start < 0 || !(a.end > a.start)) errors.Add(p + "開始は0以上、終了は開始より後にしてください。");
                if (!string.IsNullOrEmpty(a.layer) && !names.Contains(a.layer)) errors.Add(p + "対応するレイヤー「" + a.layer + "」がありません。");
            }
        }

        static bool Finite(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }

        // Every problem as a message; an empty list means the settings can be planned.
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (layers == null || layers.Count > MaxLayers) errors.Add("レイヤーは" + MaxLayers + "個までです。");
            if (!Finite(regionPadding) || regionPadding < 0 || regionPadding > 5) errors.Add("Region Paddingは0〜5mにしてください。");
            if (!Finite(leadSeconds) || leadSeconds < 0 || leadSeconds > 2) errors.Add("Lead Secondsは0〜2秒にしてください。");
            if (!Finite(restartGap) || restartGap < .02f || restartGap > 5) errors.Add("Restart Gapは0.02〜5秒にしてください。");
            if (maxBurstsPerEmitter < 1 || maxBurstsTotal < 1 || maxParticlesTotal < 1) errors.Add("イベント数・粒子数の上限は1以上にしてください。");
            if (!Finite(mergeIdleGap) || mergeIdleGap < 0 || mergeIdleGap > 60) errors.Add("Merge Idle Gapは0〜60秒にしてください。");
            if (softMaxParticleSystems < 1) errors.Add("Particle System数の目安は1以上にしてください。");
            if (layers == null) return errors;
            ValidateBudget(errors);
            for (int i = 0; i < layers.Count; i++)
            {
                var l = layers[i];
                string p = "レイヤー" + (i + 1) + (l == null ? "" : "「" + l.name + "」") + "：";
                if (l == null) { errors.Add(p + "空です。"); continue; }
                if (!Enum.IsDefined(typeof(LyricGpuEventKind), l.trigger)) errors.Add(p + "不明なイベントです。");
                if (!Enum.IsDefined(typeof(LyricParticleStyle), l.style)) errors.Add(p + "不明なスタイルです。");
                if (!Enum.IsDefined(typeof(LyricParticleAnchor), l.anchor)) errors.Add(p + "不明な位置基準です。");
                if (l.track < -1) errors.Add(p + "トラック番号は-1（全トラック）か0以上にしてください。");
                if (l.count < 0 || l.count > 500) errors.Add(p + "粒子数/イベントは0〜500にしてください。");
                if (!Finite(l.size) || l.size <= 0 || l.size > 2) errors.Add(p + "サイズは0より大きく2m以下にしてください。");
                if (!Finite(l.sizeVariation) || l.sizeVariation < 0 || l.sizeVariation > 1) errors.Add(p + "サイズばらつきは0〜1にしてください。");
                if (!Finite(l.lifetime) || l.lifetime <= 0 || l.lifetime > 10) errors.Add(p + "寿命は0より大きく10秒以下にしてください。");
                if (!Finite(l.lifetimeVariation) || l.lifetimeVariation < 0 || l.lifetimeVariation > 1) errors.Add(p + "寿命ばらつきは0〜1にしてください。");
                if (!Finite(l.speed) || l.speed < 0 || l.speed > 20) errors.Add(p + "速度は0〜20m/sにしてください。");
                if (!Finite(l.spread) || l.spread < 0 || l.spread > 10) errors.Add(p + "広がりは0〜10にしてください。");
                if (!Finite(l.gravity) || l.gravity < -2 || l.gravity > 2) errors.Add(p + "重力は-2〜2にしてください。");
                if (!Finite(l.brightness) || l.brightness < 0 || l.brightness > 8) errors.Add(p + "明るさは0〜8にしてください。");
                if (!Finite(l.color.r + l.color.g + l.color.b + l.color.a)) errors.Add(p + "色が不正です。");
            }
            return errors;
        }
    }

    // The three V1 looks. Each returns fresh layers (never shared), so a preset can be copied into a settings asset and edited freely.
    public static class LyricParticlePresets
    {
        // Appear Dust: soft light dust around the lyric when each glyph appears.
        public static List<LyricParticleLayer> AppearDust()
        {
            return new List<LyricParticleLayer>
            {
                new LyricParticleLayer { name = "AppearDust", trigger = LyricGpuEventKind.Appear, style = LyricParticleStyle.Dust,
                    anchor = LyricParticleAnchor.Assembled, color = new Color(.75f, .92f, 1f, 1f), brightness = 1, count = 5, size = .035f, sizeVariation = .6f, lifetime = 1.4f, lifetimeVariation = .4f,
                    speed = .06f, spread = 1.2f, gravity = -.02f }
            };
        }

        // Scatter Sparks: small fast sparks flying outward the moment the glyph scatters.
        public static List<LyricParticleLayer> ScatterSparks()
        {
            return new List<LyricParticleLayer>
            {
                new LyricParticleLayer { name = "ScatterSparks", trigger = LyricGpuEventKind.ScatterStart, style = LyricParticleStyle.Sparks,
                    color = new Color(1f, .85f, .5f, 1f), brightness = 1.5f, count = 8, size = .018f, sizeVariation = .5f, lifetime = .7f, lifetimeVariation = .4f,
                    speed = .9f, spread = 1.5f, gravity = .15f, stretch = true }
            };
        }

        // Rebuild Glow: particles converge while the glyph rebuilds, then a soft flash when it is complete.
        public static List<LyricParticleLayer> RebuildGlow()
        {
            return new List<LyricParticleLayer>
            {
                new LyricParticleLayer { name = "RebuildGather", trigger = LyricGpuEventKind.RebuildStart, style = LyricParticleStyle.Gather,
                    color = new Color(.6f, .8f, 1f, 1f), brightness = 1.2f, count = 6, size = .025f, sizeVariation = .5f, lifetime = .8f, lifetimeVariation = .2f,
                    speed = .35f, spread = 1.5f },
                new LyricParticleLayer { name = "RebuildFlash", trigger = LyricGpuEventKind.RebuildEnd, style = LyricParticleStyle.Flash,
                    color = new Color(1f, 1f, .9f, 1f), brightness = 2, count = 1, size = .22f, sizeVariation = .3f, lifetime = .4f, lifetimeVariation = 0,
                    speed = 0, spread = .6f }
            };
        }
    }
}
