using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace LyricParticleLive
{
    // AI Director V2 (Phase 2), Unity-independent: turns a ShowCompositePlan into a readable account of WHAT the AI is staging and WHEN
    // (timeline of the values that will really be applied), kept apart from the AI's own prose (notes / interpretation), which is shown as such.
    // Every row is built from planned values, never from the AI's text, so a description cannot claim something that is not applied.
    public sealed class ShowPreviewRow
    {
        public bool HasTime; public float Start, End;
        public string Track, Area, Text, Source = "explicit";
    }

    public sealed class ShowPreview
    {
        public string AiNotes;                                             // the AI's own words: not a setting
        public readonly List<string> Interpretation = new List<string>();  // the AI's reading of the song (mood): never a fact
        public readonly List<ShowPreviewRow> Timeline = new List<ShowPreviewRow>();
        public readonly List<ShowPreviewRow> Global = new List<ShowPreviewRow>();
    }

    public static class LyricShowPreview
    {
        static readonly string[] PresetLabel = { "標準配置", "頭上", "左", "右", "左右交互", "縦書き（左）", "縦書き（右）", "斜め", "巨大な背景文字", "手前で強調", "重ね配置" };
        static readonly string[] SideLabel = { "", "左寄り", "右寄り" };
        static readonly string[] DepthLabel = { "", "手前", "中景", "背景" };
        static readonly string[] EffectLabel = { "波紋（Ripple）", "魔法陣（Magic Circle）" };
        static readonly Dictionary<string, string> FieldLabel = new Dictionary<string, string>
        {
            { "entrance", "入場" }, { "exit", "退場" }, { "path", "経路" }, { "radius", "半径" }, { "turns", "回転数" }, { "pathStrength", "経路の強さ" }, { "stagger", "時間差" },
            { "staggerOrder", "順序" }, { "move", "移動" }, { "rotation", "回転" }, { "offset", "位置" }, { "height", "大きさ" }, { "color", "色" }, { "brightness", "明るさ" },
            { "delay", "遅延" }, { "enter", "登場時間" }, { "glitch", "グリッチ" }, { "warp", "歪み" }, { "jitter", "揺れ" }, { "drift", "漂い" }, { "spacing", "文字間" },
            { "scatterTime", "飛散時間" }, { "scatterDistance", "飛散距離" }, { "assembleOnEnter", "集合して登場" }, { "scatterWithExit", "散って退場" },
            { "glow", "Glow" }, { "core", "Core" }, { "halo", "Halo" }, { "haloWidth", "Halo幅" }, { "coreWhite", "白い芯" }, { "flash", "Flash" }, { "sparkle", "きらめき" },
            { "dissolve", "Dissolve" }, { "mist", "Mist" }, { "arriveBoost", "集合HDR" }, { "burstBoost", "破裂HDR" }, { "exitBoost", "退場HDR" }, { "stateDust", "状態粒" },
            { "outlineWidth", "輪郭幅" }, { "opacity", "不透明度" }, { "style", "スタイル" }, { "coreBoost", "Core加算" }, { "boostMultiplier", "ブースト倍率" },
            { "entryOffset", "飛来の開始位置" }, { "entrySpin", "飛来時の回転" }, { "entryScale", "飛来時の大きさ" }, { "enterEase", "登場の動き方" }, { "exitEase", "退場の動き方" },
            { "pulseAt", "強調の時刻" }, { "pulseTime", "強調の長さ" }, { "pulseScale", "強調の倍率" }, { "exitStagger", "退場の時間差" }, { "sharpness", "輪郭のシャープさ" }, { "bodyLimit", "文字本体の明るさ上限" },
            { "count", "粒数" }, { "size", "粒の大きさ" }, { "lifetime", "寿命" }, { "speed", "速さ" }, { "hdr", "HDR" }, { "inkPoints", "Ink点数" }, { "inkRadius", "Gather開始距離" }
        };

        static string F(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        static string Label(string name) { string l; return FieldLabel.TryGetValue(name, out l) ? l : name; }

        static string TrackLabel(int index, LyricTrack t) { return "トラック" + index + "「" + t.name + "」"; }
        static string Short(string s) { s = s ?? ""; return s.Length > 14 ? s.Substring(0, 14) + "…" : s; }

        static string Ops(IEnumerable<DirectionOp> ops)
        {
            var parts = new List<string>();
            foreach (var o in ops)
            {
                string v;
                switch (o.Field.Kind)
                {
                    case DirectionFieldKind.Enum: v = o.Field.Ids[o.EnumIndex]; break;
                    case DirectionFieldKind.Bool: v = o.Bool ? "ON" : "OFF"; break;
                    default: v = string.Join(",", o.Numbers.Select(F).ToArray()); break;
                }
                parts.Add(Label(o.Field.Name) + " " + v);
            }
            return string.Join("、", parts.ToArray());
        }

        static string Ops(IEnumerable<ShowOp> ops)
        {
            var parts = new List<string>();
            foreach (var o in ops)
            {
                string v;
                switch (o.Field.Kind)
                {
                    case ShowFieldKind.Enum: v = o.Id; break;
                    case ShowFieldKind.Bool: v = o.Bool ? "ON" : "OFF"; break;
                    case ShowFieldKind.Color: v = "#" + string.Concat(o.Numbers.Take(3).Select(x => ((int)Math.Round(x * 255)).ToString("X2")).ToArray()); break;
                    default: v = string.Join(",", o.Numbers.Select(F).ToArray()); break;
                }
                parts.Add(Label(o.Field.Name) + " " + v);
            }
            return string.Join("、", parts.ToArray());
        }

        public static ShowPreview Build(ShowCompositePlan plan, ShowTargets live)
        {
            var pv = new ShowPreview { AiNotes = plan.Doc == null ? null : plan.Doc.Notes };
            if (plan.Doc == null || plan.Show == null || live == null || live.Performance == null) return pv;
            var perf = live.Performance; var doc = plan.Doc; var show = plan.Show;
            Func<int, LyricTrack> track = i => i >= 0 && i < perf.tracks.Count ? perf.tracks[i] : null;
            Func<int, int, float[]> span = (ti, li) =>
            {
                var t = track(ti); if (t == null || !t.song || li < 0 || li >= t.song.lines.Count) return null;
                var l = t.song.lines[li]; return new[] { l.start + t.timeOffset, l.end + t.timeOffset };
            };
            Func<string, bool> changed = scopePart => plan.Changes.Any(c => c.Scope.Contains(scopePart));

            if (plan.Mood != null)
            {
                pv.Interpretation.AddRange(plan.Mood.InterpretationLines);
                foreach (var s in plan.Mood.Sections)
                    pv.Timeline.Add(new ShowPreviewRow
                    {
                        HasTime = true, Start = s.Section.Start, End = s.Section.End, Area = "mood", Source = "mood",
                        Text = "【方針】" + (string.IsNullOrEmpty(s.Section.Label) ? (s.Section.Kind ?? "区間") : s.Section.Label) + "（energy " + F(s.Section.Energy) + (s.Section.IsCalm ? "・静か" : "") + "）: 動き " + s.Motion + (s.Accent ? "、粒子アクセントあり" : "")
                    });
            }

            // typography
            foreach (var e in doc.TypographyLines)
            {
                var t = track(e.Track); var l = show.Typography == null ? null : show.Typography.Find(e.Track, e.Line);
                if (t == null || l == null || !changed(TrackLabel(e.Track, t) + " 行" + e.Line)) continue;
                var sb = new StringBuilder();
                sb.Append(PresetLabel[(int)l.preset]);
                var extra = new List<string>();
                if (l.side != LyricSide.Auto) extra.Add(SideLabel[(int)l.side]);
                if (l.depth != LyricDepthLayer.Auto) extra.Add(DepthLabel[(int)l.depth]);
                if (l.scale != 1 || l.scaleOverride) extra.Add((l.scaleOverride ? "大きさ " : "×") + F(l.scale));
                if (l.positionOverride) extra.Add("位置 (" + F(l.position.x) + "," + F(l.position.y) + "," + F(l.position.z) + ")");
                if (l.rotationOverride) extra.Add("回転 (" + F(l.rotation.x) + "," + F(l.rotation.y) + "," + F(l.rotation.z) + ")");
                if (l.spacingOverride) extra.Add("文字間 " + F(l.charSpacing) + "m");
                if (extra.Count > 0) sb.Append("（").Append(string.Join("・", extra.ToArray())).Append("）");
                var emph = e.Chars.Select(c => "「" + c.Char + "」×" + F(l.emphasis.Where(x => x.index == c.Index).Select(x => x.scale).DefaultIfEmpty(1).First())).ToArray();
                if (emph.Length > 0) sb.Append("、重要文字 ").Append(string.Join(" ", emph));
                if (e.Echo != null) sb.Append(l.HasEcho ? "、残像（Echo）" + l.echoes.Count + "個" : "、残像（Echo）なし");
                Add(pv, span(e.Track, e.Line), t.name, "typography", "「" + Short(t.song.lines[e.Line].text) + "」を" + sb);
            }
            if (doc.Stage.Count > 0 && changed("ステージ")) pv.Global.Add(new ShowPreviewRow { Area = "typography", Text = "ステージ: " + Ops(doc.Stage) });

            // visual
            foreach (var e in doc.VisualLines)
            {
                var t = track(e.Track);
                if (t == null || !changed(TrackLabel(e.Track, t) + " 行" + e.Line)) continue;
                var text = Ops(e.Ops);
                var chars = e.Chars.Select(c => "「" + c.Char + "」 " + Ops(c.Ops)).ToArray();
                Add(pv, span(e.Track, e.Line), t.name, "visual", "「" + Short(t.song.lines[e.Line].text) + "」の発光: " + (text.Length == 0 ? "（行の値は変更なし）" : text) + (chars.Length > 0 ? " ／ 文字別: " + string.Join(" ／ ", chars) : ""));
            }

            // direction (the merged document each song is applied with)
            foreach (var kv in show.MergedDirections)
            {
                int ti = -1; for (int i = 0; i < perf.tracks.Count; i++) if (perf.tracks[i] != null && perf.tracks[i].song == kv.Key) { ti = i; break; }
                var t = track(ti);
                if (t == null || !plan.Directions.Any(d => d.Song == kv.Key && d.Plan.Changes.Count > 0)) continue;
                string src = plan.Changes.Any(c => c.Area == "direction" && c.Scope.StartsWith(TrackLabel(ti, t), StringComparison.Ordinal) && c.Source != "mood") ? "explicit" : "mood";
                if (kv.Value.Common.Count > 0) pv.Global.Add(new ShowPreviewRow { Track = t.name, Area = "direction", Source = src, Text = "全体の動き: " + Ops(kv.Value.Common) });
                foreach (var dl in kv.Value.Lines)
                {
                    var parts = new List<string>();
                    if (dl.Ops.Count > 0) parts.Add(Ops(dl.Ops));
                    foreach (var c in dl.Chars) parts.Add("「" + c.Char + "」 " + Ops(c.Ops));
                    if (parts.Count == 0) continue;
                    Add(pv, span(ti, dl.Index), t.name, "direction", "「" + Short(dl.Text) + "」の動き: " + string.Join(" ／ ", parts.ToArray()), src);
                }
            }

            // particles
            var p = doc.Particles;
            if (doc.HasParticles)
            {
                if (p.InkDensity >= 0) pv.Global.Add(new ShowPreviewRow { Area = "particles", Text = "文字のInkから生まれるHDR粒子（" + LyricShowFields.DensityIds[p.InkDensity] + "）に切り替え" });
                if (p.Budget != null) pv.Global.Add(new ShowPreviewRow { Area = "particles", Text = "粒子イベントの量: " + p.Budget });
                foreach (var l in p.Layers) pv.Global.Add(new ShowPreviewRow { Area = "particles", Text = "レイヤー「" + l.Layer + "」: " + Ops(l.Ops) });
                foreach (var a in p.Accents)
                    pv.Timeline.Add(new ShowPreviewRow { HasTime = true, Start = a.Start, End = a.End, Area = "particles", Text = (string.IsNullOrEmpty(a.Layer) ? "全レイヤー" : "レイヤー「" + a.Layer + "」") + "のHDR粒子を ×" + F(a.HdrBoost) + " に強調" });
            }
            else if (plan.Changes.Any(c => c.Area == "particles"))
                pv.Global.Add(new ShowPreviewRow { Area = "particles", Source = "mood", Text = "粒子の方針（mood/1）: " + plan.Changes.Count(c => c.Area == "particles") + " 件の設定変更" });

            // spatial fx (only the events this document wrote)
            if (doc.HasSpatial && show.SpatialEvents != null)
                foreach (var ev in show.SpatialEvents.Where(x => !string.IsNullOrEmpty(x.aiKey) && x.aiKey.StartsWith(LyricShowPlanner.SpatialKeyPrefix, StringComparison.Ordinal)))
                {
                    float start = ev.start, dur = ev.duration; var t = ev.anchor == LyricSpatialFxAnchor.Absolute ? null : track(ev.trackIndex);
                    if (t != null)
                    {
                        var s = span(ev.trackIndex, ev.lineIndex);
                        if (s != null) { start = (ev.anchor == LyricSpatialFxAnchor.LineStart ? s[0] : s[1]) + ev.start; if (ev.matchLineLength) dur = s[1] - s[0]; }
                    }
                    pv.Timeline.Add(new ShowPreviewRow
                    {
                        HasTime = true, Start = start, End = start + dur, Area = "spatialFx", Track = t == null ? null : t.name,
                        Text = EffectLabel[(int)ev.type] + " 半径 " + F(ev.radius) + "m・強度 " + F(ev.intensity) + "・位置 (" + F(ev.position.x) + "," + F(ev.position.y) + "," + F(ev.position.z) + ")"
                    });
                }

            pv.Timeline.Sort((a, b) => a.Start.CompareTo(b.Start));
            return pv;
        }

        static void Add(ShowPreview pv, float[] span, string track, string area, string text, string source = "explicit")
        {
            pv.Timeline.Add(new ShowPreviewRow { HasTime = span != null, Start = span == null ? 0 : span[0], End = span == null ? 0 : span[1], Track = track, Area = area, Text = text, Source = source });
        }

        public static string Time(ShowPreviewRow r)
        {
            return r.HasTime ? F(r.Start) + "〜" + F(r.End) + "秒" : "—";
        }
    }
}
