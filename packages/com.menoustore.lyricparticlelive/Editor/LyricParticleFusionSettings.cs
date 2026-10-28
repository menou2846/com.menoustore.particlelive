using System;
using System.Collections.Generic;
using UnityEngine;

namespace LyricParticleLive
{
    // Kept in its own file named after the class: Unity binds a ScriptableObject asset to the MonoScript of the file with the same name,
    // so a class living in a differently named file saves with m_Script 0 (Missing Script after reload).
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

        // D3B-4A comparison demo: only the HDR layers of the chosen look (None = no layers at all). Budget / grouping stay at their defaults.
        public static LyricParticleFusionSettings CreateHdrDemo(LyricParticleHdrDemo demo)
        {
            var s = ScriptableObject.CreateInstance<LyricParticleFusionSettings>();
            s.name = "ParticleFusionSettings_Hdr" + demo;
            s.layers.AddRange(LyricParticleHdrPresets.Layers(demo));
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
                if (!Finite(a.hdrBoost) || a.hdrBoost < 1 || a.hdrBoost > 8) errors.Add(p + "HDR Boostは1〜8にしてください。");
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
                if (!Enum.IsDefined(typeof(LyricParticleColorMode), l.colorMode)) errors.Add(p + "不明なカラーモードです。");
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
                if (!Finite(l.hdr) || l.hdr < 0 || l.hdr > LyricParticleHdr.MaxIntensity) errors.Add(p + "HDR強度は0〜" + LyricParticleHdr.MaxIntensity + "にしてください（0 = 従来のAdditive）。");
                if (!Enum.IsDefined(typeof(LyricParticleTiming), l.timing)) errors.Add(p + "不明なタイミングです。");
                if (!Finite(l.maxSpan) || l.maxSpan < 0 || l.maxSpan > 20) errors.Add(p + "Max Spanは0〜20mにしてください。");
                if (!Finite(l.drift.x + l.drift.y + l.drift.z) || l.drift.magnitude > 5) errors.Add(p + "Driftは大きさ5m/s以下にしてください。");
                LyricParticleHdr.ValidateLook(l, p, errors);
                if (l.inkPoints < 8 || l.inkPoints > 1024) errors.Add(p + "Ink Pointsは8〜1024にしてください。");
                if (!Finite(l.inkTimeTolerance) || l.inkTimeTolerance < 0 || l.inkTimeTolerance > 1) errors.Add(p + "Ink Time Toleranceは0〜1秒にしてください。");
                if (!Finite(l.inkRadius) || l.inkRadius < 0 || l.inkRadius > 2) errors.Add(p + "Ink Radiusは0〜2mにしてください。");
            }
            return errors;
        }
    }
}
