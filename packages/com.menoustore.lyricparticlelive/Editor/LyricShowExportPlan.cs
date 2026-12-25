using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace LyricParticleLive
{
    // AI Director V2 (Phase 3), Unity-independent half of the integrated Prefab output: the pre-export check, the options handed to the GPU build,
    // the live-space placement of the Spatial FX child, the merge of the Spatial FX AnimationClip curves into the one shared clip, and the read-back
    // checks. The Unity half (LyricShowExporter) only calls the existing exporters and moves data; every decision that can be wrong is here and tested.
    public sealed class ShowExportInput
    {
        public LyricPerformance Performance;
        public LyricTypographySettings Typography;
        public LyricVisualSettings Visual;
        public LyricParticleFusionSettings Fusion;
        public LyricSpatialFxSettings Spatial;
        public string BaseFolder = "Assets", PrefabName = "";
        public bool JsonProvided;               // an AI answer is in the window
        public ShowCompositePlan Pending;       // that answer planned against the CURRENT settings; null = not validated
    }

    public sealed class ShowExportCheck
    {
        public readonly List<string> Errors = new List<string>(), Warnings = new List<string>(), Notes = new List<string>();
        public string BaseFolder, PrefabName;
        public int Tracks, EnabledTracks, GlyphEstimate, TypographyLines, VisualLines, ParticleLayers, SpatialEvents;
        public bool CanExport { get { return Errors.Count == 0; } }
    }

    // One animation curve as the merge sees it (Payload carries the Unity AnimationCurve, the pure code never looks inside).
    public sealed class ShowCurve
    {
        public string Path, Property, TypeName;
        public float[] Times, Values;
        public object Payload;
        public string Key { get { return Path + "|" + TypeName + "|" + Property; } }
    }

    public static class LyricShowExportPlan
    {
        public const string SpatialChildName = "SpatialFx";

        // ---------- what is handed to the existing GPU build ----------
        // D3A / D3B settings go in exactly as selected (the same objects); nothing else is switched on or tuned here.
        public static LyricGpuBuildOptions GpuOptions(ShowExportInput i)
        {
            return new LyricGpuBuildOptions { typography = i.Typography, visual = i.Visual };
        }

        public static bool HasParticles(LyricParticleFusionSettings f) { return f != null && f.layers != null && f.layers.Any(l => l != null && l.enabled && l.count > 0); }
        public static bool HasSpatial(LyricSpatialFxSettings s) { return s != null && s.events != null && s.events.Any(e => e != null); }

        // ---------- pre-export check ----------
        public static ShowExportCheck Check(ShowExportInput i)
        {
            var c = new ShowExportCheck();
            if (i == null || i.Performance == null) { c.Errors.Add("LyricPerformance（曲・トラック構成）を選択してください。"); return c; }
            var perf = i.Performance;

            // output location / name
            try { c.BaseFolder = LyricExportPaths.NormalizeFolder(i.BaseFolder); }
            catch (Exception ex) { c.Errors.Add(ex.Message); }
            string name = (i.PrefabName ?? "").Trim();
            if (name.Length > 80) c.Errors.Add("Prefab名は80文字以内にしてください。");
            c.PrefabName = LyricExportNaming.Sanitize(name.Length == 0 ? perf.name : name, "LyricLive");

            // tracks
            var exportPlan = LyricPerformanceExportPlan.Create(perf);
            foreach (string e in exportPlan.errors) c.Errors.Add("LyricPerformance: " + e);
            c.Tracks = perf.tracks.Count; c.EnabledTracks = exportPlan.tracks.Count; c.GlyphEstimate = exportPlan.estimatedGlyphs;
            foreach (string s in exportPlan.skipped) c.Warnings.Add("出力しないトラック: " + s);

            // D3A / D3B: valid, for this performance, and every referenced track / line / character exists
            if (i.Typography != null)
            {
                foreach (string e in i.Typography.Validate()) c.Errors.Add("Typography設定: " + e);
                if (i.Typography.performance != null && i.Typography.performance != perf) c.Errors.Add("Typography設定は別のLyricPerformance（" + i.Typography.performance.name + "）用です。");
                c.TypographyLines = i.Typography.lines.Count(l => l != null && !l.IsDefault);
                foreach (var l in i.Typography.lines) if (l != null) CheckLine(c, perf, "Typography", l.trackIndex, l.lineIndex, l.emphasis == null ? null : l.emphasis.Where(x => x != null).Select(x => x.index));
                var echoLines = i.Typography.lines.Where(l => l != null && l.HasEcho).ToList();
                if (echoLines.Count > 0) c.Notes.Add("残像（Echo）: " + echoLines.Count + " 行・コピー " + echoLines.Sum(l => Math.Min(l.echoes.Count, LyricEchoCopy.MaxCopies)) + " 個（表示専用。独立プレビューのGPU表示でも確認できます）。");
                var st = i.Typography.stage;
                if (st != null && (Math.Abs(st.center.x) > 1e-4f || Math.Abs(st.center.y) > 1e-4f || Math.Abs(st.center.z) > 1e-4f))
                    c.Warnings.Add("TypographyのStage中心（" + F(st.center.x) + ", " + F(st.center.y) + ", " + F(st.center.z) + "）がライブ原点（0, 0, 0）と異なります。Spatial FXの位置はライブ原点基準で、Stage中心には追従しません。");
            }
            else c.Notes.Add("Typography設定なし: 従来の配置で出力します。");
            if (i.Visual != null)
            {
                foreach (string e in i.Visual.Validate()) c.Errors.Add("Visual設定: " + e);
                if (i.Visual.performance != null && i.Visual.performance != perf) c.Errors.Add("Visual設定は別のLyricPerformance（" + i.Visual.performance.name + "）用です。");
                if (i.Visual.typography != null && i.Visual.typography != i.Typography) c.Warnings.Add("Visual設定のTypography（" + i.Visual.typography.name + "）が、選択中のTypography設定と異なります。出力には選択中のTypography設定を使います。");
                c.VisualLines = i.Visual.lines.Count(l => l != null && !l.IsDefault);
                foreach (var l in i.Visual.lines) if (l != null) CheckLine(c, perf, "Visual", l.trackIndex, l.lineIndex, l.chars == null ? null : l.chars.Where(x => x != null).Select(x => x.index));
            }
            else c.Notes.Add("Visual設定なし: 従来の描画で出力します。");

            // Particle Fusion
            if (i.Fusion != null)
            {
                foreach (string e in i.Fusion.Validate()) c.Errors.Add("Particle Fusion設定: " + e);
                c.ParticleLayers = i.Fusion.layers.Count(l => l != null && l.enabled && l.count > 0);
                foreach (var l in i.Fusion.layers)
                    if (l != null && l.track >= exportPlan.tracks.Count) c.Errors.Add("レイヤー「" + l.name + "」のトラック番号 " + l.track + " は、出力されるトラック（" + exportPlan.tracks.Count + "本）の範囲外です。");
                if (c.ParticleLayers == 0) c.Notes.Add("Particle Fusion: 有効なレイヤーがないため、粒子は出力されません。");
            }
            else c.Notes.Add("Particle Fusion設定なし: 粒子は出力されません。");

            // Spatial FX
            if (HasSpatial(i.Spatial))
            {
                var sp = i.Spatial.Plan(perf);
                foreach (string e in sp.errors) c.Errors.Add("Spatial FX: " + e);
                foreach (string w in sp.warnings) c.Warnings.Add("Spatial FX: " + w);
                c.SpatialEvents = sp.events.Count;
                if (sp.errors.Count == 0 && exportPlan.IsValid && Math.Abs(sp.duration - exportPlan.duration) > 1e-3f)
                    c.Warnings.Add("Spatial FXの長さ（" + F(sp.duration) + "秒）が歌詞の長さ（" + F(exportPlan.duration) + "秒）と異なります。時間軸は同じ（_SongTime）で、短い方は先に非表示になります。");
            }
            else c.Notes.Add("Spatial FXなし。");

            // the AI answer: applied, not just previewed
            var p = i.Pending;
            if (!i.JsonProvided) c.Warnings.Add("AI回答JSONが入力されていないため、AI演出が適用済みかどうかは確認できません。現在の設定をそのまま出力します。");
            else if (p == null) c.Errors.Add("AI回答JSONが未検証です。「検証して差分をプレビュー」→「一括適用」を行ってください。");
            else if (p.Errors.Count > 0) foreach (string e in p.Errors) c.Errors.Add("AI演出の検証エラー: " + e);
            // Unapplied AI changes do not block: the current Performance / Song (incl. manual finishing) is what gets exported, and the
            // exporter never reads the answer or the preview copies. Applying stays the user's choice (it could overwrite manual finishing).
            else if (p.Changes.Count > 0)
                c.Warnings.Add("AI提案に未適用の変更が " + p.Changes.Count + " 件あります（" + string.Join("・", new[] { "direction", "typography", "visual", "particles", "spatialFx" }.Where(a => p.Count(a) > 0).Select(a => a + " " + p.Count(a)).ToArray()) + "）。このまま出力すると、現在の演出のみが出力されます（未適用のAI提案は含まれません）。");
            else
            {
                c.Notes.Add("AI演出はすべて適用済みです（再検証の差分 0）。");
                foreach (var u in p.Unapplied) c.Warnings.Add("AI回答のうち設定値にならない指定: " + u.What + "（" + u.Why + "）");
            }
            return c;
        }

        static void CheckLine(ShowExportCheck c, LyricPerformance perf, string who, int track, int line, IEnumerable<int> chars)
        {
            string at = who + "設定（トラック" + track + " / 行" + line + "）: ";
            if (track < 0 || track >= perf.tracks.Count || perf.tracks[track] == null || !perf.tracks[track].song) { c.Errors.Add(at + "存在しないトラックです。"); return; }
            var t = perf.tracks[track];
            if (line < 0 || line >= t.song.lines.Count) { c.Errors.Add(at + "存在しない行です（0〜" + (t.song.lines.Count - 1) + "）。"); return; }
            if (!t.enabled) c.Warnings.Add(at + "トラックが無効のため出力されません。");
            if (chars != null)
            {
                int len = (t.song.lines[line].text ?? "").Length;
                foreach (int ci in chars) if (ci >= len) c.Errors.Add(at + "文字 index " + ci + " が行の長さ（" + len + "）を超えています。");
            }
        }

        static string F(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        // Centre of the box around every glyph at rest, in performance space (= the GPU root's local space). The integrated export moves this
        // point to the Prefab origin; lyrics, particles and Spatial FX all shift by the same amount, so their relative layout is kept.
        public static Vector3 LyricCenter(IEnumerable<LyricGpuGlyph> glyphs)
        {
            bool any = false; Vector3 lo = Vector3.zero, hi = Vector3.zero;
            foreach (var g in glyphs)
            {
                if (g.echo) continue;   // Echo copies are decoration: the anchor stays the real lyric
                var c = g.trackOffset + g.rest * g.trackScale;
                if (!any) { lo = hi = c; any = true; }
                else { lo = Vector3.Min(lo, c); hi = Vector3.Max(hi, c); }
            }
            return any ? (lo + hi) * .5f : Vector3.zero;
        }

        // ---------- live space -> the GPU root ----------
        // GPU glyphs, particles and the Typography layout live in the root's local space (the root sits at the first track's stage position / rotation).
        // Spatial FX positions are written in LIVE space (the space the root lives in). The Spatial FX child therefore gets the inverse of the root's
        // transform, so that its world transform equals the live origin whatever the root's placement is (root * child = identity).
        public static void LiveToRoot(Vector3 rootPosition, Vector3 rootEuler, out Vector3 childPosition, out Vector3 childEuler)
        {
            var inv = LyricMat3.FromEuler(rootEuler).Transpose();
            childPosition = inv.Apply(new Vector3(-rootPosition.x, -rootPosition.y, -rootPosition.z));
            childEuler = inv.ToEuler();
        }

        // ---------- Spatial FX clip -> the shared clip ----------
        public static string FreeName(string wanted, IEnumerable<string> used)
        {
            var set = new HashSet<string>(used);
            if (!set.Contains(wanted)) return wanted;
            for (int n = 2; n < 1000; n++) if (!set.Contains(wanted + "_" + n)) return wanted + "_" + n;
            return wanted + "_x";
        }

        // Moves every curve of the Spatial FX clip from `fromChild` to `toChild` (path prefix) and returns them, ready to be added to the shared clip.
        // Nothing may be lost, renamed by accident or silently replaced: an unexpected path or a duplicate binding is an error.
        public static List<ShowCurve> MergeSpatialCurves(IList<ShowCurve> shared, IList<ShowCurve> spatial, string fromChild, string toChild, List<string> errors)
        {
            var result = new List<ShowCurve>();
            var taken = new HashSet<string>(shared.Select(c => c.Key));
            if (spatial.Count == 0) errors.Add("Spatial FXのクリップにカーブがありません。");
            foreach (var c in spatial)
            {
                string path;
                if (c.Path == fromChild) path = toChild;
                else if (c.Path.StartsWith(fromChild + "/", StringComparison.Ordinal)) path = toChild + c.Path.Substring(fromChild.Length);
                else { errors.Add("Spatial FXのクリップに想定外のパス「" + c.Path + "」があります。"); continue; }
                var m = new ShowCurve { Path = path, Property = c.Property, TypeName = c.TypeName, Times = c.Times, Values = c.Values, Payload = c.Payload };
                if (!taken.Add(m.Key)) { errors.Add("共通クリップに同じバインディング「" + m.Key + "」が既にあります。"); continue; }
                result.Add(m);
            }
            return result;
        }

        // Every binding path must point at an object of the saved prefab ("" = the root).
        public static List<string> UnresolvedPaths(IEnumerable<string> bindingPaths, ICollection<string> prefabPaths)
        {
            return bindingPaths.Where(p => !string.IsNullOrEmpty(p) && !prefabPaths.Contains(p)).Distinct().ToList();
        }

        // The common time axis: every material._SongTime curve is the time itself (0 -> duration, slope 1). Returns the problems and the end times.
        public static List<string> CheckSongTime(IEnumerable<ShowCurve> curves, List<float> ends)
        {
            var errors = new List<string>();
            foreach (var c in curves.Where(x => x.Property == "material._SongTime"))
            {
                if (c.Times.Length < 2) { errors.Add("「" + c.Path + "」の_SongTimeのキーが足りません。"); continue; }
                if (Math.Abs(c.Times[0]) > 1e-4f || Math.Abs(c.Values[0]) > 1e-4f) errors.Add("「" + c.Path + "」の_SongTimeが0秒から始まっていません。");
                for (int k = 0; k < c.Times.Length; k++)
                    if (Math.Abs(c.Values[k] - c.Times[k]) > 1e-3f) { errors.Add("「" + c.Path + "」の_SongTimeが時間と一致しません（" + F(c.Times[k]) + "秒で " + F(c.Values[k]) + "）。"); break; }
                ends.Add(c.Times[c.Times.Length - 1]);
            }
            return errors;
        }

        // ---------- report ----------
        public static string ReportText(ShowExportCheck c, ShowExportSummary s)
        {
            var sb = new StringBuilder();
            sb.Append("AI Director 統合Prefab 出力レポート\n\n");
            sb.Append("Prefab: " + s.PrefabPath + "\nフォルダー: " + s.Folder + "\nクリップ: " + s.ClipPath + "（ルートのAnimator 1つ・クリップ1つ）\n\n");
            sb.Append("[含まれるもの]\n");
            sb.Append("歌詞トラック " + c.EnabledTracks + " 本（推定 " + c.GlyphEstimate + " 文字） / GPU歌詞 Renderer " + s.GpuRenderers + " 個\n");
            sb.Append("Typography: " + (c.TypographyLines > 0 ? c.TypographyLines + " 行の設定" : "なし") + " / Visual: " + (c.VisualLines > 0 ? c.VisualLines + " 行の設定" : "なし") + "\n");
            sb.Append("Particle System " + s.ParticleSystems + " 個（有効レイヤー " + c.ParticleLayers + "） / Spatial FX " + s.SpatialEvents + " 件" + (s.SpatialEvents > 0 ? "（子オブジェクト「" + s.SpatialChild + "」）" : "") + "\n");
            sb.Append("Animationバインド " + s.Bindings + " 本 / 長さ " + F(s.Duration) + " 秒（共通時間軸 _SongTime）\n\n");
            if (c.Warnings.Count > 0) { sb.Append("[警告]\n"); foreach (string w in c.Warnings) sb.Append("- " + w + "\n"); sb.Append("\n"); }
            if (c.Notes.Count > 0) { sb.Append("[メモ]\n"); foreach (string n in c.Notes) sb.Append("- " + n + "\n"); sb.Append("\n"); }
            sb.Append("[未検証]\nUnity上の実描画・白飛び・VRChat実機の動作は未確認です。\n");
            return sb.ToString();
        }
    }

    public sealed class ShowExportSummary
    {
        public string Folder, PrefabPath, ClipPath, SpatialChild;
        public int GpuRenderers, ParticleSystems, SpatialEvents, Bindings;
        public float Duration;
    }
}
