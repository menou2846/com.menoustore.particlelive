using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace LyricParticleLive
{
    // GPU-integrated lyrics (Phase B1 PoC), Unity-independent half 2/2: turns a LyricPerformance export plan into
    // merged mesh arrays + glyph data texels. Reuses the legacy layout rules of LyricTimelineBuilder.Build (advance, stagger,
    // layout, per-character style) and the CharacterScatter tile/seed scheme, but creates no GameObject / Mesh / Material per glyph.
    // The LyricSong / LyricLine objects are only read (lines are cloned before SyncCharacters).

    public struct LyricGpuGlyphMetrics
    {
        public float advance, minX, maxX, minY, maxY;                       // 64px font units (CharacterInfo)
        public Vector2 uvBottomLeft, uvBottomRight, uvTopLeft, uvTopRight;  // final atlas UVs (region remap already applied)
        public bool hasImage;                                               // glyphWidth != 0 && glyphHeight != 0
    }

    public interface ILyricGpuFontSource
    {
        // planTrack = index in LyricPerformanceExportPlan.tracks. False = the font cannot provide this character.
        bool TryGet(int planTrack, int line, char c, out LyricGpuGlyphMetrics metrics);
    }

    public sealed class LyricGpuGroup
    {
        public string name;
        public readonly List<LyricGpuGlyph> glyphs = new List<LyricGpuGlyph>();
        public Vector3[] vertices;          // mesh-local (glyph centre = origin, mesh units)
        public Vector2[] uv;                // atlas UV
        public Vector3[] centerAndId;       // tile centre xy (mesh units), glyph id in the data texture
        public Vector3[] seeds;             // tile scatter direction (same System.Random scheme as the legacy MakeMesh)
        public int[] indices;
        public float[] texels;              // glyphs * TexelsPerGlyph * 4 floats (RGBA per texel)
        public bool HasVisual { get { foreach (var g in glyphs) if (g.visual != null) return true; return false; } }
        public bool HasDust { get { foreach (var g in glyphs) if (g.visual != null && g.visual.UsesDust) return true; return false; } }
        public bool HasBoost { get { foreach (var g in glyphs) if (g.visual != null && g.visual.UsesBoost) return true; return false; } }
        public bool HasMotion2 { get { foreach (var g in glyphs) if (g.UsesMotion2) return true; return false; } }
        public int TexelsPerGlyph { get { return BaseTexels + (HasMotion2 ? LyricGpuFormat.MotionTexels : 0); } }
        public int BaseTexels { get { return HasBoost ? LyricGpuFormat.TexelsPerGlyphBoost : HasDust ? LyricGpuFormat.TexelsPerGlyphDust : HasVisual ? LyricGpuFormat.TexelsPerGlyphVisual : LyricGpuFormat.TexelsPerGlyph; } }   // data texture width
        public Vector3 boundsMin, boundsMax;
        public int VertexCount { get { return vertices == null ? 0 : vertices.Length; } }
        public int TriangleCount { get { return indices == null ? 0 : indices.Length / 3; } }
    }

    public sealed class LyricGpuLayoutResult
    {
        public readonly List<LyricGpuGlyph> glyphs = new List<LyricGpuGlyph>();
        public readonly List<LyricGpuGroup> groups = new List<LyricGpuGroup>();
        public readonly List<string> warnings = new List<string>();
        public float duration;
        public int trackCount;
    }

    public static class LyricGpuLayout
    {
        public static LyricGpuLayoutResult Build(LyricPerformanceExportPlan plan, ILyricGpuFontSource fonts, LyricGpuBuildOptions options)
        {
            if (plan == null || !plan.IsValid) throw new InvalidOperationException(plan == null ? "出力計画がありません。" : string.Join("\n", plan.errors.ToArray()));
            if (fonts == null) throw new ArgumentNullException("fonts");
            options = options ?? new LyricGpuBuildOptions();
            options.Validate();
            var result = new LyricGpuLayoutResult { duration = plan.duration, trackCount = plan.tracks.Count };
            var warned = new HashSet<string>();
            var typography = LyricTypographyContext.Create(plan, options.typography);   // null = no free layout: the legacy path below runs untouched
            var visual = LyricVisualContext.Create(options.visual);                      // null = no colour / glow / outline: the legacy drawing

            for (int pt = 0; pt < plan.tracks.Count; pt++)
            {
                var tp = plan.tracks[pt];
                var song = tp.track.song;
                song.Validate();
                for (int li = 0; li < song.lines.Count; li++)
                    LayoutLine(result, warned, pt, tp, song, li, fonts, options, typography, visual);
            }
            if (result.glyphs.Count == 0) throw new InvalidOperationException("表示できる文字がありません。");
            var echoes = StoredEchoes(plan, options);
            if (echoes.Count > 0) AddEchoes(result, echoes);
            Group(result, plan, options);
            return result;
        }

        // 2.1 Phase 2B: the build option list plus the copies saved on the typography lines (track index -> plan slot; a skipped track adds nothing).
        static List<LyricEchoCopy> StoredEchoes(LyricPerformanceExportPlan plan, LyricGpuBuildOptions options)
        {
            var list = new List<LyricEchoCopy>();
            if (options.echoes != null) list.AddRange(options.echoes);
            if (options.typography == null || options.typography.lines == null) return list;
            foreach (var l in options.typography.lines)
            {
                if (l == null || !l.HasEcho) continue;
                int pt = plan.tracks.FindIndex(t => t.trackIndex == l.trackIndex);
                if (pt < 0) continue;
                for (int n = 0; n < l.echoes.Count && n < LyricEchoCopy.MaxCopies; n++)
                    if (l.echoes[n] != null) { var c = l.echoes[n].Copy(); c.track = pt; c.line = l.lineIndex; list.Add(c); }
            }
            return list;
        }

        // 2.1 Phase 2A: faint copies of finished glyphs (typography already baked). Same motion and exit as the main line, a later start,
        // no flash / boosts / mid-line burst. Inserted first so they are drawn behind the main text in the same mesh.
        static void AddEchoes(LyricGpuLayoutResult result, List<LyricEchoCopy> echoes)
        {
            var copies = new List<LyricGpuGlyph>();
            foreach (var e in echoes)
            {
                if (e == null) continue;
                var src = result.glyphs.FindAll(x => x.planTrack == e.track && x.line == e.line);
                if (src.Count == 0) continue;
                Vector3 lo = src[0].rest, hi = lo;
                foreach (var g in src) { lo = Vector3.Min(lo, g.rest); hi = Vector3.Max(hi, g.rest); }
                var c = (lo + hi) * .5f;
                foreach (var g in src)
                {
                    var k = g.Clone(); k.echo = true;
                    k.rest = c + (g.rest - c) * e.scale + e.offset / g.trackScale;
                    k.scale = g.scale * e.scale;
                    k.start = Mathf.Min(g.start + e.delay, g.end - .1f);
                    k.color.a = g.color.a * Mathf.Clamp01(e.alpha);
                    k.rebuildStart = 0; k.rebuildSeconds = 0;
                    if (g.visual != null) { k.visual = g.visual.Clone(); k.visual.flash = 0; k.visual.arriveBoost = k.visual.burstBoost = k.visual.exitBoost = k.visual.stateDust = 0; }
                    copies.Add(k);
                }
            }
            result.glyphs.InsertRange(0, copies);
        }

        static LyricLine CloneLine(LyricLine source)
        {
            return new LyricLine
            {
                text = source.text, start = source.start, end = source.end,
                characters = source.characters == null ? new List<LyricCharacter>() : new List<LyricCharacter>(source.characters),
                customStyle = source.customStyle, style = source.style,
                spacing = source.spacing, stagger = source.stagger, staggerOrder = source.staggerOrder
            };
        }

        static CharacterStyle StyleOf(LyricSong song, LyricLine line, int i)
        {
            return line.characters[i].custom ? line.characters[i].style.Copy() : song.LineStyle(line);
        }

        static bool Finite(float f) { return !float.IsNaN(f) && !float.IsInfinity(f); }

        // Same checks as LyricTimelineBuilder.ValidateStyle (private there).
        static void ValidateStyle(CharacterStyle s)
        {
            float[] values = { s.height, s.proportions.x, s.proportions.y, s.offset.x, s.offset.y, s.offset.z, s.rotation.x, s.rotation.y, s.rotation.z,
                s.exitDirection.x, s.exitDirection.y, s.exitDirection.z, s.move.x, s.move.y, s.move.z, s.delay, s.endOffset, s.enter, s.scatterTime, s.scatterDistance, s.drift, s.brightness,
                s.curveA.x, s.curveA.y, s.curveA.z, s.curveB.x, s.curveB.y, s.curveB.z, s.pathRotation.x, s.pathRotation.y, s.pathRotation.z, s.radius, s.turns, s.entryDistance, s.jitter, s.frequency, s.glitch, s.warp, s.pathStrength,
                s.entryOffset.x, s.entryOffset.y, s.entryOffset.z, s.entrySpin.x, s.entrySpin.y, s.entrySpin.z, s.entryScale, s.pulseAt, s.pulseTime, s.pulseScale, s.exitStagger };
            foreach (var v in values) if (!Finite(v)) throw new InvalidOperationException("文字サイズは1mm以上、縦横倍率・時間は正の数、散る距離は0以上にしてください。");
            if (s.height < .001f || s.proportions.x <= 0 || s.proportions.y <= 0 || s.enter <= 0 || s.scatterTime <= 0 || s.scatterDistance < 0)
                throw new InvalidOperationException("文字サイズは1mm以上、縦横倍率・時間は正の数、散る距離は0以上にしてください。");
        }

        static void LayoutLine(LyricGpuLayoutResult result, HashSet<string> warned, int pt, LyricExportTrackPlan tp, LyricSong song, int li,
            ILyricGpuFontSource fonts, LyricGpuBuildOptions options, LyricTypographyContext typography, LyricVisualContext visual)
        {
            var line = CloneLine(song.lines[li]);
            line.SyncCharacters();
            int count = line.text.Length;
            var metrics = new LyricGpuGlyphMetrics[count];
            for (int ci = 0; ci < count; ci++)
                if (!fonts.TryGet(pt, li, line.text[ci], out metrics[ci]))
                    throw new InvalidOperationException("トラック「" + tp.track.name + "」" + (li + 1) + "行目のフォントで表示できない文字: " + line.text[ci]);

            float spacing = line.customStyle ? line.spacing : song.spacing, stagger = line.customStyle ? line.stagger : song.stagger;
            float width = 0;
            for (int ci = 0; ci < count; ci++)
            {
                var s = StyleOf(song, line, ci); ValidateStyle(s);
                width += metrics[ci].advance / LyricGpuFormat.Pixels * s.height * s.proportions.x;
                if (ci + 1 < count) width += spacing;
            }
            float x = -width / 2;
            int staggerOrder = line.customStyle ? line.staggerOrder : song.staggerOrder;
            float gap = Mathf.Min(stagger, Mathf.Max(0, line.end - line.start - song.LineStyle(line).enter) / Mathf.Max(1, count - 1));
            float exitGap = LyricMotion.ExitGap(song.LineStyle(line).exitStagger, count);   // Motion 2.0: the characters leave one after another (0 = together, as before)
            var vis = visual == null ? null : visual.Entry(tp.trackIndex, li);
            if (vis != null) LyricVisualContext.CheckChars(vis, count, tp.track.name + " " + (li + 1) + "行目：");
            var typo = typography == null ? null : PrepareTypography(result, warned, typography, tp, song, line, li, metrics, spacing);

            for (int ci = 0; ci < count; ci++)
            {
                char c = line.text[ci]; var m = metrics[ci]; var s = StyleOf(song, line, ci);
                float centerX = (m.minX + m.maxX) / (LyricGpuFormat.Pixels * 2), centerY = (m.minY + m.maxY) / (LyricGpuFormat.Pixels * 2);
                var rest = new Vector3(x + centerX * s.height * s.proportions.x, centerY * s.height * s.proportions.y, 0) + s.offset;
                if (song.layout != 0)
                {
                    float fraction = (float)ci / Mathf.Max(1, count - 1);
                    float angle = song.layout == 2 ? Mathf.Lerp(-70, 70, fraction) * Mathf.Deg2Rad : (float)ci / Mathf.Max(1, count) * Mathf.PI * 2;
                    Vector3 arranged = song.layout == 2 ? new Vector3(Mathf.Sin(angle), Mathf.Cos(angle) - 1, 0) : new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0);
                    arranged = arranged * song.layoutRadius; if (song.layout == 3) arranged.z = (fraction - .5f) * song.layoutRadius * 2;
                    rest = LyricGpuEval.RotateEuler(song.layoutRotation, arranged) + s.offset;
                }
                if (typo != null) rest = typo.flow.offsets[ci] + s.offset;   // D3A: the flow (horizontal / vertical, emphasis) replaces the legacy cursor
                x += m.advance / LyricGpuFormat.Pixels * s.height * s.proportions.x + spacing;
                if (char.IsWhiteSpace(c) || !m.hasImage) continue;

                float start = line.start + LyricMotion.StaggerSlot(ci, count, staggerOrder) * gap + s.delay, end = line.end + s.endOffset + LyricMotion.StaggerSlot(ci, count, staggerOrder) * exitGap;
                if (start < 0 || end <= start) throw new InvalidOperationException((li + 1) + "行目「" + c + "」の終了は開始より後、開始は0以上にしてください。");
                Warn(result, warned, tp, li, s);

                var g = new LyricGpuGlyph
                {
                    planTrack = pt, line = li, character = ci, ch = c,
                    rest = rest, scale = new Vector3(s.height * s.proportions.x, s.height * s.proportions.y, s.height),
                    rotation = s.rotation, move = s.move, exitDirection = s.exitDirection, pathRotation = s.pathRotation,
                    distance = s.scatterDistance / s.height,
                    start = start + tp.timeOffset, end = end + tp.timeOffset, enter = s.enter, scatterTime = s.scatterTime, timeOffset = tp.timeOffset,
                    entrance = LyricGpuFormat.EntranceSupported(s.entrance) ? s.entrance : 3,
                    exit = s.exit, path = LyricGpuFormat.PathSupported(s.path) ? s.path : 0,
                    assembleOnEnter = s.assembleOnEnter, scatterWithExit = s.scatterWithExit,
                    radius = s.radius, turns = s.turns, pathStrength = s.pathStrength, entryDistance = s.entryDistance,
                    drift = s.drift, jitter = s.jitter, frequency = s.frequency,
                    trackOffset = tp.positionOffset, trackScale = tp.scale,
                    color = new Color(s.color.r * s.brightness, s.color.g * s.brightness, s.color.b * s.brightness, s.color.a),
                    div = options.divisions > 0 ? options.divisions : song.divisions,
                    meshW = (m.maxX - m.minX) / LyricGpuFormat.Pixels, meshH = (m.maxY - m.minY) / LyricGpuFormat.Pixels, metrics = m,
                    entryOffset = s.entryOffset, entrySpin = s.entrySpin, entryScale = Mathf.Clamp(s.entryScale, .01f, 8f),
                    enterEase = Mathf.Clamp(s.enterEase, 0, LyricMotion.EnterEaseNames.Length - 1), exitEase = Mathf.Clamp(s.exitEase, 0, LyricMotion.ExitEaseNames.Length - 1)
                };
                if (s.pulseTime > 0 && s.pulseScale != 1)
                {
                    // the emphasis never starts before the glyph has arrived and is over when it starts to leave
                    g.pulseStart = Mathf.Max(g.start + Mathf.Min(g.enter, g.end - g.start), g.start + s.pulseAt);
                    g.pulseSeconds = Mathf.Min(s.pulseTime, g.end - g.pulseStart); g.pulseScale = Mathf.Clamp(s.pulseScale, .2f, 4f);
                    if (g.pulseSeconds < .03f) { g.pulseSeconds = 0; g.pulseScale = 1; }
                }
                if (!LyricGpuFormat.ExitSupported(g.exit)) g.exit = 1;
                if (typo != null) { g.scale = g.scale * typo.emphasis[ci]; LyricTypographyContext.Bake(g, typo); }
                if (vis != null && LyricVisualContext.Apply(g, vis, s.color, s.brightness)) Once(result, warned, tp, li, "glowEnd", "発光終了が文字の消失完了より後になっているため、消失完了に合わせました");
                RebuildWindow(g, options);
                if (vis != null && vis.burstAt >= 0) RebuildWindow(g, new LyricGpuBuildOptions { rebuildAtFraction = vis.burstAt, rebuildSeconds = vis.burstSeconds });   // D3B-3: this line's own burst
                result.glyphs.Add(g);
            }
        }

        // D3A: measures the line with its character emphasis, flows it (horizontal / vertical) and composes it on the stage.
        static LyricTypographyLine PrepareTypography(LyricGpuLayoutResult result, HashSet<string> warned, LyricTypographyContext typography, LyricExportTrackPlan tp,
            LyricSong song, LyricLine line, int li, LyricGpuGlyphMetrics[] metrics, float spacing)
        {
            var entry = typography.Entry(tp.trackIndex, li);
            if (entry == null) return null;
            int count = line.text.Length;
            var emphasis = new float[count]; for (int i = 0; i < count; i++) emphasis[i] = 1;
            foreach (var e in entry.emphasis) if (e != null) emphasis[e.index] = e.scale;
            if (entry.spacingOverride) spacing = entry.charSpacing;
            bool vertical = LyricTypographyParams.IsVertical(entry.preset);
            var chars = new LyricFlowChar[count];
            var sensitive = new List<char>();
            for (int i = 0; i < count; i++)
            {
                var s = StyleOf(song, line, i); ValidateStyle(s);
                var m = metrics[i]; float k = emphasis[i];
                chars[i] = new LyricFlowChar
                {
                    advance = m.advance / LyricGpuFormat.Pixels * s.height * s.proportions.x * k, cellW = s.height * s.proportions.x * k, cellH = s.height * s.proportions.y * k,
                    inkCx = (m.minX + m.maxX) / (LyricGpuFormat.Pixels * 2) * s.height * s.proportions.x * k, inkCy = (m.minY + m.maxY) / (LyricGpuFormat.Pixels * 2) * s.height * s.proportions.y * k
                };
                if (vertical && !char.IsWhiteSpace(line.text[i]) && LyricTypographyFlow.IsVerticalSensitive(line.text[i]) && !sensitive.Contains(line.text[i])) sensitive.Add(line.text[i]);
                if (k > LyricTypographyParams.SoftEmphasis) Once(result, warned, tp, li, "emph" + i, "強調文字 " + (i + 1) + " の倍率 " + k.ToString("0.##") + " は大きいため、隣の文字との大きさの差が目立ちます（間隔は倍率に合わせて広げています）");
            }
            if (sensitive.Count > 0) Once(result, warned, tp, li, "vertical", "縦書きV1は句読点・長音・括弧・英数字（" + new string(sensitive.ToArray()) + "）を回転・位置補正せず、そのまま1文字1マスで縦に並べます");
            if (song.layout != 0) Once(result, warned, tp, li, "songlayout", "Typography Layoutを使う行では、曲の「配置（円弧・円など）」設定は使いません");
            return typography.Prepare(entry, chars, spacing, tp.scale, tp.positionOffset, emphasis);
        }

        // Mid-life burst window: starts at `fraction` of the line (never before the entrance has finished) and is cut to end by the line end.
        public static void RebuildWindow(LyricGpuGlyph g, LyricGpuBuildOptions options)
        {
            g.rebuildStart = 0; g.rebuildSeconds = 0;
            if (!(options.rebuildAtFraction >= 0) || !(options.rebuildSeconds > 0)) return;
            float lo = g.start + Mathf.Min(g.enter, g.end - g.start);
            float s = Mathf.Max(lo, g.start + options.rebuildAtFraction * (g.end - g.start));
            float d = Mathf.Min(options.rebuildSeconds, g.end - s);
            if (d < .05f) return;
            g.rebuildStart = s; g.rebuildSeconds = d;
        }

        static void Warn(LyricGpuLayoutResult result, HashSet<string> warned, LyricExportTrackPlan tp, int line, CharacterStyle s)
        {
            if (!LyricGpuFormat.EntranceSupported(s.entrance)) Once(result, warned, tp, line, "entrance" + s.entrance, "登場「" + Name(CharacterStyle.EntranceNames, s.entrance) + "」はGPU方式未対応のため「その場でフェード」で代替");
            if (!LyricGpuFormat.PathSupported(s.path)) Once(result, warned, tp, line, "path" + s.path, "移動経路ID " + s.path + " はGPU方式未対応のため直線移動で代替");
            if (!LyricGpuFormat.ExitSupported(s.exit)) Once(result, warned, tp, line, "exit" + s.exit, "退場ID " + s.exit + " はGPU方式未対応のため「フェードアウト」で代替");
            if (s.glitch != 0) Once(result, warned, tp, line, "glitch", "RGBずれ(glitch)はGPU方式未対応のため無視");
            if (s.warp != 0) Once(result, warned, tp, line, "warp", "歪み(warp)はGPU方式未対応のため無視");
            if (s.background) Once(result, warned, tp, line, "background", "文字背景はGPU方式未対応のため無視");
        }

        static string Name(string[] names, int id) { return id >= 0 && id < names.Length ? names[id] : id.ToString(); }

        static void Once(LyricGpuLayoutResult result, HashSet<string> warned, LyricExportTrackPlan tp, int line, string key, string text)
        {
            string id = tp.objectName + "/" + (line + 1) + "/" + key;
            if (warned.Add(id)) result.warnings.Add(tp.objectName + " " + (line + 1) + "行目: " + text);
        }

        // ---- grouping, mesh arrays, data texels, bounds -------------------------------------------------------------------------

        static void Group(LyricGpuLayoutResult result, LyricPerformanceExportPlan plan, LyricGpuBuildOptions options)
        {
            var byKey = new Dictionary<string, LyricGpuGroup>();
            foreach (var g in result.glyphs)
            {
                string tn = plan.tracks[g.planTrack].objectName;
                string key = options.grouping == LyricGpuGrouping.Single ? "Lyrics"
                    : options.grouping == LyricGpuGrouping.PerTrack ? tn : tn + "_Line" + g.line.ToString("D3");
                LyricGpuGroup group;
                if (!byKey.TryGetValue(key, out group)) { group = new LyricGpuGroup { name = key }; byKey[key] = group; result.groups.Add(group); }
                g.group = result.groups.IndexOf(group); g.idInGroup = group.glyphs.Count;
                group.glyphs.Add(g);
            }
            foreach (var group in result.groups)
            {
                if (group.glyphs.Count > LyricGpuFormat.MaxGlyphsPerGroup)
                    throw new InvalidOperationException("1つのRendererにまとめられる文字数（" + LyricGpuFormat.MaxGlyphsPerGroup + "）を超えました。グルーピングを「トラック別」または「行別」にしてください。");
                long vertices = 0;
                foreach (var g in group.glyphs) vertices += (long)g.div * g.div * 4;
                if (vertices > LyricGpuFormat.MaxVerticesPerGroup)
                    throw new InvalidOperationException("頂点数が" + LyricGpuFormat.MaxVerticesPerGroup + "を超えます。分割数を下げるか、グルーピングを分けてください。");
                BuildMesh(group);
                BuildTexels(group);
                BuildBounds(group);
            }
        }

        // Mirrors LyricTimelineBuilder.MakeMesh: tile loops y then x, 4 vertices per tile, one random direction per tile from
        // System.Random(line * 10007 + character). Only difference: tile centre carries the glyph id instead of a per-glyph mesh.
        static void BuildMesh(LyricGpuGroup group)
        {
            int vertexTotal = 0;
            foreach (var g in group.glyphs) vertexTotal += g.div * g.div * 4;
            group.vertices = new Vector3[vertexTotal]; group.uv = new Vector2[vertexTotal];
            group.centerAndId = new Vector3[vertexTotal]; group.seeds = new Vector3[vertexTotal];
            group.indices = new int[vertexTotal / 4 * 6];
            int v = 0, ix = 0;
            foreach (var g in group.glyphs)
            {
                var m = g.metrics; int div = g.div;
                var rng = new System.Random(g.line * 10007 + g.character);
                for (int y = 0; y < div; y++)
                    for (int x = 0; x < div; x++)
                    {
                        float ax = (float)x / div, bx = (float)(x + 1) / div, ay = (float)y / div, by = (float)(y + 1) / div;
                        float qw = g.QuadW, qh = g.QuadH;   // == meshW / meshH unless the glyph has a halo (then the quad reaches pad further out on every side)
                        float cx = ((ax + bx) / 2 - .5f) * qw, cy = ((ay + by) / 2 - .5f) * qh;
                        var direction = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1);
                        float[] xs = { ax, bx, bx, ax }, ys = { ay, ay, by, by };
                        int first = v;
                        for (int k = 0; k < 4; k++)
                        {
                            group.vertices[v] = new Vector3((xs[k] - .5f) * qw, (ys[k] - .5f) * qh, 0);
                            // inside the glyph rectangle the uv is the legacy one; the halo padding extrapolates it (the shader never samples outside the rectangle)
                            group.uv[v] = g.pad > 0 ? Bilerp(m, (xs[k] - .5f) * qw / g.meshW + .5f, (ys[k] - .5f) * qh / g.meshH + .5f) : Bilerp(m, xs[k], ys[k]);
                            group.centerAndId[v] = new Vector3(cx, cy, g.idInGroup);
                            group.seeds[v] = direction;
                            v++;
                        }
                        group.indices[ix++] = first; group.indices[ix++] = first + 1; group.indices[ix++] = first + 2;
                        group.indices[ix++] = first; group.indices[ix++] = first + 2; group.indices[ix++] = first + 3;
                    }
            }
        }

        // Vector2.Lerp(Lerp(bottomLeft, bottomRight, x), Lerp(topLeft, topRight, x), y) of the legacy mesh.
        static Vector2 Bilerp(LyricGpuGlyphMetrics m, float x, float y)
        {
            float bx = m.uvBottomLeft.x + (m.uvBottomRight.x - m.uvBottomLeft.x) * x, by = m.uvBottomLeft.y + (m.uvBottomRight.y - m.uvBottomLeft.y) * x;
            float tx = m.uvTopLeft.x + (m.uvTopRight.x - m.uvTopLeft.x) * x, ty = m.uvTopLeft.y + (m.uvTopRight.y - m.uvTopLeft.y) * x;
            return new Vector2(bx + (tx - bx) * y, by + (ty - by) * y);
        }

        static void BuildTexels(LyricGpuGroup group)
        {
            // stride = the width without the Motion 2.0 texels (they follow at the end of each row); row = the whole row
            bool motion2 = group.HasMotion2;
            int stride = group.BaseTexels * 4, row = group.TexelsPerGlyph * 4;
            group.texels = new float[group.glyphs.Count * row];
            foreach (var g in group.glyphs)
            {
                WriteTexels(g, group.texels, g.idInGroup * row);
                if (stride > LyricGpuFormat.TexelsPerGlyph * 4) WriteVisualTexels(g, group.texels, g.idInGroup * row + LyricGpuFormat.TexelsPerGlyph * 4);
                if (stride > LyricGpuFormat.TexelsPerGlyphVisual * 4) WriteDustTexels(g, group.texels, g.idInGroup * row + LyricGpuFormat.TexelsPerGlyphVisual * 4);
                if (stride > LyricGpuFormat.TexelsPerGlyphDust * 4) WriteBoostTexels(g, group.texels, g.idInGroup * row + LyricGpuFormat.TexelsPerGlyphDust * 4);
                if (motion2) WriteMotionTexels(g, group.texels, g.idInGroup * row + stride);
            }
        }

        public static void WriteTexels(LyricGpuGlyph g, float[] d, int o)
        {
            int flags = (g.assembleOnEnter ? LyricGpuFormat.FlagAssemble : 0) | (g.scatterWithExit ? LyricGpuFormat.FlagScatterWithExit : 0);
            float[] t =
            {
                g.rest.x, g.rest.y, g.rest.z, g.distance,
                g.scale.x, g.scale.y, g.scale.z, g.character,
                g.start, g.end, g.enter, g.scatterTime,
                g.rotation.x, g.rotation.y, g.rotation.z, g.entrance,
                g.move.x, g.move.y, g.move.z, g.path,
                g.exitDirection.x, g.exitDirection.y, g.exitDirection.z, g.exit,
                g.radius, g.turns, g.pathStrength, g.entryDistance,
                g.drift, g.jitter, g.frequency, flags,
                g.pathRotation.x, g.pathRotation.y, g.pathRotation.z, g.line,
                g.trackOffset.x, g.trackOffset.y, g.trackOffset.z, g.trackScale,
                g.color.r, g.color.g, g.color.b, g.color.a,
                g.rebuildStart, g.rebuildSeconds, 0, 0
            };
            Array.Copy(t, 0, d, o, t.Length);
        }

        // Motion Engine 2.0: the MotionTexels texels at the end of the row (see LyricGpuFormat).
        public static void WriteMotionTexels(LyricGpuGlyph g, float[] d, int o)
        {
            float[] t =
            {
                g.entryOffset.x, g.entryOffset.y, g.entryOffset.z, g.enterEase + 8 * g.exitEase,
                g.pulseStart, g.pulseSeconds, g.pulseScale, 0,
                g.entrySpin.x, g.entrySpin.y, g.entrySpin.z, g.entryScale,
                0, 0, 0, 0
            };
            Array.Copy(t, 0, d, o, t.Length);
        }

        // Texels 12..17 of the glyph (see LyricGpuFormat). A glyph without a visual gets the neutral values: the shader then draws it like the legacy path.
        public static void WriteVisualTexels(LyricGpuGlyph g, float[] d, int o)
        {
            var v = g.visual ?? new LyricGpuVisual();
            var m = g.metrics;
            float[] t =
            {
                v.glow, v.core, v.halo, v.haloWidth,
                v.coreWhite, v.fillOpacity, v.outlineWidth, LyricGlowEval.PackStyle(v),
                v.outlineColor.r, v.outlineColor.g, v.outlineColor.b, LyricGlowEval.PackPadFar(g.pad, g.visual),
                v.glowDelay, v.glowIn, v.glowEnd, v.glowOut,
                v.flash, v.flashSeconds, g.meshW, g.meshH,
                m.uvBottomRight.x - m.uvBottomLeft.x, m.uvBottomRight.y - m.uvBottomLeft.y, m.uvTopLeft.x - m.uvBottomLeft.x, m.uvTopLeft.y - m.uvBottomLeft.y
            };
            Array.Copy(t, 0, d, o, t.Length);
        }

        // Texel 20 (D3B-3). Neutral zeros without a visual.
        public static void WriteBoostTexels(LyricGpuGlyph g, float[] d, int o)
        {
            var v = g.visual ?? new LyricGpuVisual();
            float[] t = { v.arriveBoost, v.burstBoost, v.exitBoost, v.stateDust };
            Array.Copy(t, 0, d, o, t.Length);
        }

        // Texels 18..19 (D3B-2). Neutral zeros without a visual.
        public static void WriteDustTexels(LyricGpuGlyph g, float[] d, int o)
        {
            var v = g.visual ?? new LyricGpuVisual();
            float[] t = { v.sparkle, v.sparkleSize, v.sparkleSpeed, v.sparkleReach, v.dissolve, v.dissolveEdge, v.dissolveDrift, v.mist };
            Array.Copy(t, 0, d, o, t.Length);
        }

        // Conservative box that contains every vertex at every time (frustum culling must never drop a visible glyph).
        // displacement of the glyph origin + (half quad diagonal + scatter reach) * largest scale * margin, all times the track scale.
        static void BuildBounds(LyricGpuGroup group)
        {
            bool first = true;
            foreach (var g in group.glyphs)
            {
                float move = g.move.magnitude;
                float path = g.path == 4 ? move + 2 * g.radius * Mathf.Max(1, g.pathStrength) : g.path == 2 || g.path == 3 ? move + 2 * g.radius : move;
                float entrance = g.entrance == 0 ? .3f : g.entrance == 1 || g.entrance == 5 || g.entrance == 6 ? .5f : g.entrance == 4 ? .8f : g.entrance == 7 ? .2f
                    : g.entrance == 8 ? 1.75f * g.entryDistance : g.entrance == LyricMotion.EntranceFly ? 1.3f * g.entryOffset.magnitude : 0;   // |Direction| <= sqrt(3); flyIn: overshoot / bounce stay inside 1.3 x
                float exit = g.exit == 3 ? .7f : g.exit == 4 || g.exit == 7 || g.exit == 8 ? .8f : g.exit == 6 ? 1.2f : g.exit == 9 ? g.exitDirection.magnitude : 0;
                float displacement = path + entrance + exit + g.drift + g.jitter * 1.75f;
                float local = (Mathf.Sqrt(g.QuadW * g.QuadW + g.QuadH * g.QuadH) / 2 + g.distance * 1.8f) * Mathf.Max(g.scale.x, Mathf.Max(g.scale.y, g.scale.z)) * 1.5f
                    * Mathf.Max(1, Mathf.Max(g.entrance == LyricMotion.EntranceFly ? g.entryScale : 1, g.pulseSeconds > 0 ? g.pulseScale : 1));
                float reach = (displacement + local) * g.trackScale;
                var c = g.trackOffset + g.rest * g.trackScale;
                var lo = new Vector3(c.x - reach, c.y - reach, c.z - reach); var hi = new Vector3(c.x + reach, c.y + reach, c.z + reach);
                if (first) { group.boundsMin = lo; group.boundsMax = hi; first = false; }
                else
                {
                    group.boundsMin = new Vector3(Mathf.Min(group.boundsMin.x, lo.x), Mathf.Min(group.boundsMin.y, lo.y), Mathf.Min(group.boundsMin.z, lo.z));
                    group.boundsMax = new Vector3(Mathf.Max(group.boundsMax.x, hi.x), Mathf.Max(group.boundsMax.y, hi.y), Mathf.Max(group.boundsMax.z, hi.z));
                }
            }
        }
    }

    // Counts that can be derived without Unity. Real asset sizes / Animation bindings are measured by LyricGpuMeasure (Editor, needs Unity).
    public sealed class LyricGpuMetrics
    {
        public string label;
        public bool estimated;                  // true = computed from the layout (not read back from generated assets)
        public int tracks, glyphs, renderers, materials, meshes, vertices, triangles;
        public int dataTextures;
        public long dataTextureBytes, atlasBytes;   // atlasBytes: measured only (depends on the font)
        public int animationBindings, animationKeyframes;
        public int assetFiles, metaFiles;

        public static LyricGpuMetrics Gpu(LyricGpuLayoutResult r)
        {
            int groups = r.groups.Count;
            var m = new LyricGpuMetrics { label = "GPU統合方式", estimated = true, tracks = r.trackCount, glyphs = r.glyphs.Count, renderers = groups, materials = groups, meshes = groups, dataTextures = groups };
            foreach (var g in r.groups) { m.vertices += g.VertexCount; m.triangles += g.TriangleCount; m.dataTextureBytes += (long)g.glyphs.Count * g.TexelsPerGlyph * 16; }
            // per group: material._SongTime (2 keys) + m_Enabled (2 keys, stepped). Particle event curves are not included.
            m.animationBindings = groups * 2; m.animationKeyframes = groups * 4;
            // atlas.png + per group (mesh, data, material) + prefab, anim, controller, SETUP, events, report; folder(1)
            m.assetFiles = 1 + groups * 3 + 6; m.metaFiles = m.assetFiles + 1;
            return m;
        }

        // What the legacy per-glyph export (LyricPerformanceExporter, PR #6 base) produces for the SAME layout, before LyricCurveOptimizer.
        // Keyframes are therefore an upper bound. Real values must be read back in Unity (LyricGpuMeasure).
        public static LyricGpuMetrics LegacyEstimate(LyricPerformanceExportPlan plan, LyricGpuLayoutResult r)
        {
            var m = new LyricGpuMetrics { label = "従来方式（1文字1Renderer）", estimated = true, tracks = r.trackCount, glyphs = r.glyphs.Count };
            m.renderers = m.materials = m.meshes = r.glyphs.Count;
            foreach (var g in r.glyphs) { m.vertices += g.div * g.div * 4; m.triangles += g.div * g.div * 2; }
            m.animationBindings = 6 * r.trackCount; m.animationKeyframes = 12 * r.trackCount;   // per-track Visual position/rotation (constant)
            foreach (var g in r.glyphs)
            {
                var song = plan.tracks[g.planTrack].track.song;
                int fps = Math.Max(1, song.bakeFPS); float dur = plan.tracks[g.planTrack].songDuration;
                float start = g.start - g.timeOffset, end = g.end - g.timeOffset, scatter = g.scatterTime;
                float from = Mathf.Max(0, start), to = Mathf.Min(dur, end + scatter);
                var times = new SortedSet<float> { 0, dur };
                foreach (float t in new[] { from, Mathf.Min(end, start + g.enter), end, to }) if (t >= 0 && t <= dur) times.Add(t);
                for (int f = Mathf.CeilToInt(from * fps); f <= Mathf.FloorToInt(to * fps); f++) times.Add((float)f / fps);
                int enabledKeys = 1 + (start > 0 && start < dur ? 1 : 0) + (end + scatter > 0 && end + scatter <= dur ? 1 : 0);
                m.animationBindings += 15 + 1 + 10;
                m.animationKeyframes += 15 * times.Count + enabledKeys + 10 * 2;
            }
            // files: mesh + material per glyph, atlas per track, anim, controller, prefab, SETUP. folders: root + per track (track, Characters).
            m.assetFiles = 2 * r.glyphs.Count + r.trackCount + 4;
            m.metaFiles = m.assetFiles + 1 + 2 * r.trackCount;
            return m;
        }

        public static string Format(LyricGpuMetrics a, LyricGpuMetrics b)
        {
            var sb = new StringBuilder();
            sb.Append("項目\t" + a.label + (a.estimated ? "（算出）" : "（実測）") + "\t" + b.label + (b.estimated ? "（算出）" : "（実測）") + "\n");
            Row(sb, "トラック数", a.tracks, b.tracks); Row(sb, "文字数", a.glyphs, b.glyphs);
            Row(sb, "Renderer数", a.renderers, b.renderers); Row(sb, "Material数", a.materials, b.materials); Row(sb, "Mesh数", a.meshes, b.meshes);
            Row(sb, "頂点数", a.vertices, b.vertices); Row(sb, "三角形数", a.triangles, b.triangles);
            Row(sb, "Animation Binding数", a.animationBindings, b.animationBindings); Row(sb, "キーフレーム数", a.animationKeyframes, b.animationKeyframes);
            Row(sb, "アセットファイル数(.meta除く)", a.assetFiles, b.assetFiles); Row(sb, "メタ/フォルダー数", a.metaFiles, b.metaFiles);
            Row(sb, "Glyph Dataテクスチャ(個)", a.dataTextures, b.dataTextures); Row(sb, "Glyph Dataテクスチャ(byte)", a.dataTextureBytes, b.dataTextureBytes);
            Row(sb, "Glyph Atlas(byte, 実測のみ)", a.atlasBytes, b.atlasBytes);
            return sb.ToString();
        }

        static void Row(StringBuilder sb, string name, long a, long b) { sb.Append(name + "\t" + a + "\t" + b + "\n"); }
    }
}
