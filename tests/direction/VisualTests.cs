using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LyricParticleLive;
using UnityEngine;

// Phase D3B-1 Glow / Color / Outline: Unity-independent. Resolved values, data texels, quad padding, glow envelope on the song time, composition rules,
// coexistence with the typography layout, legacy compatibility, and static checks of the shader source. Shader compilation, real rendering and VRChat
// are NOT covered here (no Unity): the shader is only compared with the CPU reference by text.
static class VisualTests
{
    sealed class Fake : ILyricGpuFontSource
    {
        public bool TryGet(int t, int l, char c, out LyricGpuGlyphMetrics m)
        {
            m = new LyricGpuGlyphMetrics
            {
                advance = 40, minX = 3, maxX = 37, minY = -6, maxY = 38, hasImage = !char.IsWhiteSpace(c),
                uvBottomLeft = new Vector2(.1f, .1f), uvBottomRight = new Vector2(.2f, .1f), uvTopLeft = new Vector2(.1f, .3f), uvTopRight = new Vector2(.2f, .3f)
            };
            return true;
        }
    }

    static bool Near(float a, float b, float tol = 1e-4f) { return Math.Abs(a - b) <= tol * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))); }

    static LyricSong NewSong(params string[] texts)
    {
        var song = ScriptableObject.CreateInstance<LyricSong>();
        song.useWindowsFont = true; song.includeMusic = false; song.divisions = 4; song.height = .2f; song.brightness = 1.5f;
        float t = 0;
        foreach (var text in texts)
        {
            var line = new LyricLine { text = text, start = t, end = t + 3, customStyle = true, style = song.DefaultStyle(), spacing = song.spacing, stagger = .05f };
            line.style.enter = .5f; line.style.scatterTime = 1f; line.style.scatterDistance = .5f; line.style.brightness = 1.5f; line.style.color = new Color(.2f, .4f, .6f, .9f);
            line.SyncCharacters(); song.lines.Add(line); t += 5;
        }
        return song;
    }

    static LyricPerformance Perf(LyricSong en)
    {
        var p = ScriptableObject.CreateInstance<LyricPerformance>();
        var a = p.Add(en, LyricTrackRole.Original); a.positionOffset = Vector3.zero; a.scale = 1;
        return p;
    }

    static LyricGpuLayoutResult Build(LyricPerformance perf, LyricVisualSettings v, LyricTypographySettings t = null, LyricGpuGrouping grouping = LyricGpuGrouping.Single)
    {
        return LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(perf), new Fake(), new LyricGpuBuildOptions { visual = v, typography = t, grouping = grouping });
    }

    static LyricVisualSettings Settings(params LyricLineVisual[] lines)
    {
        var s = ScriptableObject.CreateInstance<LyricVisualSettings>();
        s.lines.AddRange(lines);
        return s;
    }

    static LyricLineVisual Glow(int line = 0, float glow = 1) { return new LyricLineVisual { trackIndex = 0, lineIndex = line, style = LyricGlyphStyle.Glow, glow = glow }; }

    static string Dump(LyricGpuLayoutResult r)
    {
        return string.Join("|", r.glyphs.Select(g => Program.Dump(g)).ToArray()) + "#" + string.Join("#", r.groups.Select(g =>
            string.Join(",", g.texels.Select(f => f.ToString("R")).ToArray()) + "/" + string.Join(",", g.vertices.Select(x => x.x.ToString("R") + ":" + x.y.ToString("R")).ToArray()) + "/" + string.Join(",", g.uv.Select(x => x.x.ToString("R") + ":" + x.y.ToString("R")).ToArray())).ToArray());
    }

    static bool Rejects(LyricLineVisual l)
    {
        var s = Settings(l);
        return s.Validate().Count > 0 && Throws(() => Build(Perf(NewSong("Hello World")), s));
    }
    static bool Throws(Action a) { try { a(); return false; } catch (InvalidOperationException) { return true; } }

    static void CompatibilityTests()
    {
        var perf = Perf(NewSong("Hello World", "Second line"));
        var legacy = Build(perf, null);
        var defaults = Build(perf, Settings(new LyricLineVisual { trackIndex = 0, lineIndex = 0 }, new LyricLineVisual { trackIndex = 0, lineIndex = 1 }));
        T.Ok(Dump(legacy) == Dump(defaults), "visual compat: all-default entries = byte-identical glyphs, texels, mesh and uv");
        T.Ok(legacy.groups[0].texels.Length == legacy.glyphs.Count * LyricGpuFormat.TexelsPerGlyph * 4 && legacy.groups[0].TexelsPerGlyph == 12 && !legacy.groups[0].HasVisual, "visual compat: no visual = 12 texel wide data texture");
        var legacyGlyphs = legacy.glyphs;
        T.Ok(legacyGlyphs.All(g => g.visual == null && g.pad == 0 && g.QuadW == g.meshW && g.QuadH == g.meshH), "visual compat: legacy glyphs carry no visual / padding");
        // the legacy colour path: rgb x brightness, alpha as is
        var g0 = legacy.glyphs[0];
        T.Ok(Near(g0.color.r, .2f * 1.5f) && Near(g0.color.g, .4f * 1.5f) && Near(g0.color.b, .6f * 1.5f) && Near(g0.color.a, .9f), "visual compat: legacy colour = style colour x brightness");
        // the song asset is only read
        var song = perf.tracks[0].song; string before = Program.Dump(song);
        Build(perf, Settings(Glow()));
        T.Ok(before == Program.Dump(song), "visual compat: LyricSong is not changed");
        T.Ok(Settings(Glow()).Validate().Count == 0 && Settings().Validate().Count == 0, "visual compat: empty and plain settings validate");
    }

    static void ColorTests()
    {
        var perf = Perf(NewSong("Hello"));
        var line = Glow(); line.hasColor = true; line.color = new Color(1, .5f, .25f, .8f);
        line.chars.Add(new LyricCharVisual { index = 1, hasColor = true, color = new Color(.1f, .2f, .3f, 1) });
        var r = Build(perf, Settings(line));
        var g = r.glyphs.OrderBy(x => x.character).ToList();
        T.Ok(Near(g[0].color.r, 1.5f) && Near(g[0].color.g, .75f) && Near(g[0].color.b, .375f) && Near(g[0].color.a, .8f), "visual colour: line colour replaces the style colour, brightness still applies");
        T.Ok(Near(g[1].color.r, .15f) && Near(g[1].color.g, .3f) && Near(g[1].color.b, .45f) && Near(g[1].color.a, 1), "visual colour: per-character colour overrides the line colour");
        T.Ok(Near(g[2].color.r, 1.5f) && Near(g[4].color.g, .75f), "visual colour: unspecified characters keep the line colour");
        // no colour override at all: the style colour stays
        var keep = Build(perf, Settings(Glow())).glyphs[0];
        T.Ok(Near(keep.color.r, .3f) && Near(keep.color.a, .9f), "visual colour: no override keeps the song / style colour");
        // opacity multiplies the alpha (glyph and halo), only for the chosen character
        var op = Glow(); op.opacity = .5f; op.chars.Add(new LyricCharVisual { index = 2, opacityMultiplier = .5f });
        var o = Build(perf, Settings(op)).glyphs.OrderBy(x => x.character).ToList();
        T.Ok(Near(o[0].color.a, .45f) && Near(o[2].color.a, .225f), "visual colour: opacity (line x character) multiplies the alpha");
        // outline colour defaults to the glyph colour, brightness applied
        var ol = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Outline };
        var oc = Build(perf, Settings(ol)).glyphs[0].visual.outlineColor; T.Ok(Near(oc.r, .3f) && Near(oc.b, .9f), "visual colour: outline colour defaults to the glyph colour");
        ol.hasOutlineColor = true; ol.outlineColor = new Color(0, 1, 0, 1);
        oc = Build(perf, Settings(ol)).glyphs[0].visual.outlineColor; T.Ok(Near(oc.g, 1.5f) && Near(oc.r, 0), "visual colour: explicit outline colour");
    }

    static void GlowDataTests()
    {
        var perf = Perf(NewSong("Hello", "World"));
        var l0 = Glow(0, 1.2f); l0.core = 2; l0.halo = .8f; l0.haloWidth = .3f; l0.coreWhite = .5f; l0.fillOpacity = .9f;
        l0.chars.Add(new LyricCharVisual { index = 0, glowMultiplier = 3, haloWidthMultiplier = 2 });
        var r = Build(perf, Settings(l0));
        var grp = r.groups[0];
        T.Ok(r.groups.Count == 1 && grp.TexelsPerGlyph == LyricGpuFormat.TexelsPerGlyphVisual && grp.texels.Length == r.glyphs.Count * 18 * 4, "visual data: one group, 18 texel wide data texture");
        var a = r.glyphs.First(x => x.line == 0 && x.character == 0); var b = r.glyphs.First(x => x.line == 0 && x.character == 1); var plain = r.glyphs.First(x => x.line == 1);
        int oa = a.idInGroup * 72 + 48, ob = b.idInGroup * 72 + 48, op = plain.idInGroup * 72 + 48;
        var t = grp.texels;
        T.Ok(Near(t[oa], 3.6f) && Near(t[oa + 1], 2) && Near(t[oa + 2], .8f) && Near(t[oa + 3], .6f), "visual data: texel 12 = glow x character multiplier, core, halo, halo width x multiplier");
        T.Ok(Near(t[ob], 1.2f) && Near(t[ob + 3], .3f) && Near(t[ob + 4], .5f) && Near(t[ob + 5], .9f) && Near(t[ob + 7], 1), "visual data: texel 12 / 13 for a plain character of the line, style id");
        T.Ok(Near(t[oa + 18], b.meshW) && Near(t[oa + 19], b.meshH) && Near(t[oa + 20], .1f) && Near(t[oa + 21], 0) && Near(t[oa + 22], 0) && Near(t[oa + 23], .2f), "visual data: ink size and uv axes of the glyph rectangle");
        T.Ok(t[op] == 0 && t[op + 1] == 1 && t[op + 2] == 1 && t[op + 3] == 0 && t[op + 4] == 0 && t[op + 5] == 1 && t[op + 6] == 0 && t[op + 7] == 0, "visual data: glyphs without a visual get the neutral defaults inside a wide texture");
        // the legacy 12 texels of a glyph are the same with or without the visual (only the colour texel differs through the colour override)
        var legacy = Build(perf, null);
        bool same = true;
        for (int i = 0; i < r.glyphs.Count; i++)
        {
            var gv = r.glyphs[i]; var gl = legacy.glyphs[i];
            for (int k = 0; k < 40; k++) if (grp.texels[gv.idInGroup * 72 + k] != legacy.groups[0].texels[gl.idInGroup * 48 + k]) same = false;
        }
        T.Ok(same, "visual data: motion / timing texels 0..9 identical to the legacy output");
        // style decides what is active
        var normal = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Normal, glow = 2, haloWidth = .3f, flash = 2, outlineWidth = .03f, hasColor = true, color = new Color(1, 0, 0, 1) };
        var vn = Build(perf, Settings(normal)).glyphs[0].visual;
        T.Ok(vn.glow == 0 && vn.flash == 0 && vn.haloWidth == 0 && vn.outlineWidth == 0 && !vn.NeedsHalo && !vn.NeedsOutline, "visual style: Normal ignores glow / flash / outline values (colour still applies)");
        var ou = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Outline, glow = 2, outlineWidth = .03f, fillOpacity = 0 };
        var vo = Build(perf, Settings(ou)).glyphs[0].visual;
        T.Ok(vo.NeedsOutline && !vo.NeedsHalo && vo.glow == 0 && vo.fillOpacity == 0 && vo.style == 2, "visual style: Outline has the band and no halo");
        ou.style = LyricGlyphStyle.OutlineGlow; ou.glow = 1;
        var vg = Build(perf, Settings(ou)).glyphs[0].visual;
        T.Ok(vg.NeedsOutline && vg.NeedsHalo && vg.style == 3, "visual style: Outline + Glow has both");
        var ch = Glow(); ch.chars.Add(new LyricCharVisual { index = 0, hasStyle = true, style = LyricGlyphStyle.Normal });
        var rs = Build(perf, Settings(ch)).glyphs.Where(x => x.line == 0).OrderBy(x => x.character).ToList();
        T.Ok(rs[0].visual.glow == 0 && rs[1].visual.glow == 1, "visual style: per-character style override");
    }

    static void PaddingTests()
    {
        var perf = Perf(NewSong("Hi"));
        var plain = Build(perf, null).groups[0];
        var line = Glow(0, 1); line.haloWidth = .3f;
        var r = Build(perf, Settings(line)); var grp = r.groups[0]; var g = r.glyphs[0];
        T.Ok(g.pad == .3f && Near(g.QuadW, g.meshW + .6f) && Near(g.QuadH, g.meshH + .6f), "visual quad: halo padding on every side");
        int n = g.div * g.div * 4;
        float minX = grp.vertices.Take(n).Min(v => v.x), maxX = grp.vertices.Take(n).Max(v => v.x), minY = grp.vertices.Take(n).Min(v => v.y), maxY = grp.vertices.Take(n).Max(v => v.y);
        T.Ok(Near(minX, -g.QuadW / 2) && Near(maxX, g.QuadW / 2) && Near(minY, -g.QuadH / 2) && Near(maxY, g.QuadH / 2), "visual quad: mesh spans the padded rectangle around the glyph centre");
        // inside the glyph rectangle the extrapolated uv is the atlas rectangle: local (0,0) -> bottom left, local (1,1) -> top right
        var m = g.metrics;
        float lx0 = (minX) / g.meshW + .5f; T.Ok(lx0 < 0, "visual quad: padding reaches outside the glyph rectangle (local < 0)");
        bool uvOk = true;
        for (int i = 0; i < n; i++)
        {
            float lx = grp.vertices[i].x / g.meshW + .5f, ly = grp.vertices[i].y / g.meshH + .5f;
            float eu = m.uvBottomLeft.x + (m.uvBottomRight.x - m.uvBottomLeft.x) * lx, ev = m.uvBottomLeft.y + (m.uvTopLeft.y - m.uvBottomLeft.y) * ly;
            if (!Near(grp.uv[i].x, eu, 1e-3f) || !Near(grp.uv[i].y, ev, 1e-3f)) uvOk = false;
        }
        T.Ok(uvOk, "visual quad: uv is the linear extension of the atlas rectangle (the shader clamps taps to the rectangle)");
        T.Ok(grp.indices.Length == plain.indices.Length && grp.vertices.Length == plain.vertices.Length * 1, "visual quad: same vertex / triangle count as without padding");
        // no halo = no padding = vertex-identical to the legacy mesh
        var no = Build(perf, Settings(new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Outline, outlineWidth = .02f })).groups[0];
        T.Ok(no.vertices.SequenceEqual(plain.vertices) && no.uv.SequenceEqual(plain.uv), "visual quad: outline only (drawn inside the edge) keeps the legacy mesh");
        // bounds still contain the padded quad
        float reach = Math.Max(g.QuadW, g.QuadH) / 2 * Math.Max(g.scale.x, g.scale.y) * 1.5f;
        T.Ok(grp.boundsMax.x - grp.boundsMin.x >= plain.boundsMax.x - plain.boundsMin.x && reach > 0, "visual quad: culling bounds do not shrink");
        // a glyph without halo inside the same group keeps its own quad
        var two = Glow(0, 1); two.chars.Add(new LyricCharVisual { index = 1, glowMultiplier = 0 });
        var r2 = Build(perf, Settings(two)); var gs = r2.glyphs.OrderBy(x => x.character).ToList();
        T.Ok(gs[0].pad > 0 && gs[1].pad == 0, "visual quad: padding only where a halo is drawn (glow x 0 = none)");
    }

    static LyricGpuGlyph One(LyricLineVisual v, float scatter = 1f)
    {
        var song = NewSong("A");
        song.lines[0].style.scatterTime = scatter; song.lines[0].SyncCharacters();
        var r = Build(Perf(song), Settings(v)); return r.glyphs[0];
    }

    static void EnvelopeTests()
    {
        var v = Glow(0, 1); v.glowIn = .5f;
        var g = One(v);
        float start = g.start, end = g.end;
        T.Ok(LyricGlowEval.Envelope(g, start - 1).glow == 0 && LyricGlowEval.Envelope(g, -1).glow == 0, "visual glow: nothing before the glyph starts");
        T.Ok(Near(LyricGlowEval.Envelope(g, start + .25f).glow, .5f * g.color.a, 1e-3f), "visual glow: fade-in");
        T.Ok(Near(LyricGlowEval.Envelope(g, start + 1f).glow, g.color.a) && Near(LyricGlowEval.Envelope(g, end - .1f).glow, g.color.a), "visual glow: static glow = glow x halo x colour alpha");
        float mid = end + g.scatterTime / 2;
        T.Ok(Near(LyricGlowEval.Envelope(g, mid).glow, .5f * g.color.a, 1e-3f), "visual glow: by default it fades out together with the glyph's exit");
        T.Ok(LyricGlowEval.Envelope(g, end + g.scatterTime).glow == 0 && LyricGlowEval.Envelope(g, end + g.scatterTime + 100).glow == 0, "visual glow: gone when the glyph is gone (no frozen halo)");
        // determinism: same SongTime, same value, regardless of what was evaluated before
        float a1 = LyricGlowEval.Envelope(g, start + .3f).glow; LyricGlowEval.Envelope(g, end + .2f); LyricGlowEval.Envelope(g, 0);
        T.Ok(a1 == LyricGlowEval.Envelope(g, start + .3f).glow, "visual glow: deterministic in the song time (scrubbing back gives the same value)");
        // delay, explicit fade-out
        var d = Glow(0, 1); d.glowDelay = 1; d.glowIn = 0; d.glowEnd = -1; d.glowOut = .5f;
        var gd = One(d);
        T.Ok(LyricGlowEval.Envelope(gd, gd.start + .9f).glow == 0 && LyricGlowEval.Envelope(gd, gd.start + 1.6f).glow > 0, "visual glow: start delay (fade-in follows the glyph's entrance when 0)");
        T.Ok(Near(gd.visual.glowIn, gd.enter) && Near(gd.visual.glowOut, .5f) && Near(gd.visual.glowEnd, -1), "visual glow: fade-in 0 resolves to the entrance time");
        T.Ok(LyricGlowEval.Envelope(gd, gd.end - 1 + .5f).glow == 0 && LyricGlowEval.Envelope(gd, gd.end - 1.2f).glow > 0, "visual glow: glow ends before the glyph when asked");
        // flash: peaks when the glyph has appeared, then settles to the static glow
        var f = Glow(0, .5f); f.flash = 3; f.flashSeconds = .8f; f.glowIn = .5f;
        var gf = One(f);
        float peak = LyricGlowEval.Envelope(gf, gf.start + gf.enter).flash;
        T.Ok(Near(peak, 3) && LyricGlowEval.Envelope(gf, gf.start + gf.enter + .4f).flash < peak && LyricGlowEval.Envelope(gf, gf.start + gf.enter + 1f).flash == 0, "visual glow: flash peaks as the glyph appears and settles");
        T.Ok(Near(LyricGlowEval.Envelope(gf, gf.start + gf.enter).coreGain, 1 + 3 * LyricVisualParams.FlashCore) && Near(LyricGlowEval.Envelope(gf, gf.start + gf.enter + 1f).coreGain, 1), "visual glow: flash also lifts the HDR core and settles to Core Intensity");
        T.Ok(Near(LyricGlowEval.Envelope(gf, gf.start + gf.enter + 1f).glow, .5f * gf.color.a, 1e-3f), "visual glow: after the flash the static glow remains");
        // glowing while disappearing: the halo outlives the body
        var x = Glow(0, 1.5f); x.glowEnd = .6f; x.glowOut = 1.2f;
        var gx = One(x, 1.8f);
        var pose = LyricGpuEval.Evaluate(gx, gx.end + 1.7f);
        T.Ok(!(LyricGpuEval.Alpha(gx, pose) > .0001f) || LyricGpuEval.Alpha(gx, pose) < .1f, "visual glow: (setup) body is almost gone late in the exit");
        var late = LyricGlowEval.Envelope(gx, gx.end + 1.7f).glow;
        T.Ok(late > 0 && LyricGlowEval.Envelope(gx, gx.end + 1.8f).glow == 0, "visual glow: Fade-away: glow lasts until the end of the exit, then is exactly 0");
        var ghost = LyricGpuEval.Evaluate(gx, gx.end + 1.79f);
        T.Ok(LyricGlowEval.Hidden(gx, ghost, gx.end + 1.79f) == false || LyricGpuEval.Alpha(gx, ghost) > .0001f, "visual glow: a glyph whose body is gone is still drawn while its glow is > 0");
        T.Ok(LyricGlowEval.Hidden(gx, LyricGpuEval.Evaluate(gx, gx.end + 1.8f), gx.end + 1.8f), "visual glow: hidden once body and glow are both gone");
        // fade-out longer than the exit is shortened so the glow cannot outlive the glyph
        var over = Glow(0, 1); over.glowEnd = 5; over.glowOut = 5;
        var go = One(over, 1f);
        T.Ok(go.visual.glowEnd + go.visual.glowOut <= 1f + 1e-5f && go.visual.glowEnd <= 1f, "visual glow: fade-out is clamped to the glyph's own exit");
        // coexistence with the existing scatter / rebuild: the envelope does not depend on them
        var gl = One(Glow(0, 1)); gl.rebuildStart = gl.start + 1; gl.rebuildSeconds = .8f;
        T.Ok(Near(LyricGlowEval.Envelope(gl, gl.start + 1.2f).glow, gl.color.a), "visual glow: independent of the rebuild burst");
        // timing of the glyph itself is untouched
        var withV = One(Glow(0, 1)); var without = Build(Perf(NewSong("A")), null).glyphs[0];
        T.Ok(withV.start == without.start && withV.end == without.end && withV.enter == without.enter && withV.scatterTime == without.scatterTime, "visual glow: appearance / disappearance times unchanged");
    }

    static void ComposeTests()
    {
        var v = new LyricGpuVisual { style = 1, glow = 1, haloWidth = .3f };
        var color = new Color(.5f, .6f, 1, 1);
        var state = new LyricGlowState { glow = 1, coreGain = 1 };
        var none = LyricGlowEval.Compose(v, color, state, 0, 0, 0, 0);
        T.Ok(none.r == 0 && none.g == 0 && none.b == 0 && none.a == 0, "visual compose: nothing where there is no glyph and no halo (no black quad)");
        var body = LyricGlowEval.Compose(v, color, state, 1, 1, 0, 0);
        T.Ok(Near(body.r, .5f) && Near(body.b, 1) && Near(body.a, 1), "visual compose: glyph body is premultiplied once (rgb x coverage x alpha)");
        var half = new Color(.5f, .6f, 1, .5f);
        var hb = LyricGlowEval.Compose(v, half, state, 1, 1, 0, 0);
        T.Ok(Near(hb.r, .25f) && Near(hb.a, .5f), "visual compose: colour alpha is applied exactly once");
        var ring = LyricGlowEval.Compose(v, color, state, 0, .3f, 0, 0);
        T.Ok(ring.r > 0 && ring.a > 0 && ring.a < ring.r + ring.g + ring.b && ring.a <= 1, "visual compose: halo outside the glyph adds light with little occlusion");
        var far = LyricGlowEval.Compose(v, color, state, 0, 0, 0, 0);
        T.Ok(far.a == 0 && LyricGlowEval.HaloShape(0) == 0 && LyricGlowEval.HaloShape(.5f) == 1 && LyricGlowEval.HaloShape(2) == 1 && LyricGlowEval.HaloShape(.25f) > 0 && LyricGlowEval.HaloShape(.25f) < 1, "visual compose: halo falls smoothly to 0 (S-curve, clamped)");
        float prev = -1; bool mono = true; for (int i = 0; i <= 20; i++) { float s = LyricGlowEval.HaloShape(i / 40f); if (s < prev) mono = false; prev = s; }
        T.Ok(mono, "visual compose: halo shape is monotonic");
        var inside = LyricGlowEval.Compose(v, color, state, 1, 1, 0, 0);
        var insideNoHalo = LyricGlowEval.Compose(new LyricGpuVisual(), color, new LyricGlowState { glow = 0, coreGain = 1 }, 1, 0, 0, 0);
        T.Ok(Near(inside.r, insideNoHalo.r) && Near(inside.a, insideNoHalo.a), "visual compose: halo is not added on top of the glyph body");
        // white core, HDR core, fill opacity
        var wc = LyricGlowEval.Compose(new LyricGpuVisual { coreWhite = 1 }, color, new LyricGlowState { coreGain = 2 }, 1, 0, 0, 0);
        float wl = LyricGlowEval.WhiteLevel(LyricGlowEval.HdrGain(2));
        T.Ok(Near(wc.r, wl) && Near(wc.g, wl) && Near(wc.b, wl) && wl > 1 && wl < 2 && wc.a == 1, "visual compose: white core mixes the body to white; it takes only part of the extra HDR energy (HDR > 1 allowed)");
        var fo = LyricGlowEval.Compose(new LyricGpuVisual { fillOpacity = .4f }, color, new LyricGlowState { coreGain = 1 }, 1, 0, 0, 0);
        T.Ok(Near(fo.a, .4f), "visual compose: fill opacity");
        // outline: band is opaque in the outline colour, body keeps Fill Opacity (0 = outline only)
        var ov = new LyricGpuVisual { style = 2, outlineWidth = .02f, fillOpacity = 0, outlineColor = new Color(0, 1, 0, 1) };
        var st = new LyricGlowState { coreGain = 1 };
        var band = LyricGlowEval.Compose(ov, color, st, 1, 0, 0, 1); var inner = LyricGlowEval.Compose(ov, color, st, 1, 0, 0, 0); var outside = LyricGlowEval.Compose(ov, color, st, 0, 0, 0, 0);
        T.Ok(Near(band.g, 1) && Near(band.r, 0) && Near(band.a, 1) && inner.a == 0 && outside.a == 0, "visual compose: outline-only draws just the band");
        // translucent (opacity) never exceeds 1 and stays finite for strong glow
        var strong = LyricGlowEval.Compose(v, color, new LyricGlowState { glow = 4, coreGain = 8 }, 0, 1, 0, 0);
        T.Ok(strong.a <= 1 && !float.IsNaN(strong.r) && strong.r <= 2 * color.r + 1e-4f, "visual compose: strong glow is capped (overlap does not blow out unboundedly)");
    }

    static void ValidationTests()
    {
        var bad = new Action<LyricLineVisual>[]
        {
            l => l.glow = -1, l => l.glow = float.NaN, l => l.glow = 99, l => l.core = 9, l => l.halo = float.PositiveInfinity, l => l.haloWidth = 2, l => l.coreWhite = 1.5f,
            l => l.opacity = 1.1f, l => l.fillOpacity = -.1f, l => l.outlineWidth = .5f, l => l.glowDelay = -1, l => l.glowIn = -1, l => l.glowOut = -1, l => l.flash = 100, l => l.flashSeconds = 0,
            l => l.color = new Color(2, 0, 0, 1), l => l.color = new Color(0, 0, 0, float.NaN), l => l.outlineColor = new Color(0, -1, 0, 1), l => l.style = (LyricGlyphStyle)9,
            l => l.chars.Add(new LyricCharVisual { index = -1 }), l => { l.chars.Add(new LyricCharVisual { index = 1 }); l.chars.Add(new LyricCharVisual { index = 1 }); },
            l => l.chars.Add(new LyricCharVisual { index = 0, opacityMultiplier = 2 }), l => l.chars.Add(new LyricCharVisual { index = 0, glowMultiplier = float.NaN }),
            l => l.chars.Add(new LyricCharVisual { index = 0, color = new Color(1, 1, 1, 2) }), l => l.trackIndex = -1, l => l.chars = null
        };
        int rejected = 0; foreach (var mutate in bad) { var l = Glow(); mutate(l); if (Rejects(l)) rejected++; }
        T.Ok(rejected == bad.Length, "visual validation: every out-of-range / NaN / duplicate value is rejected (" + rejected + "/" + bad.Length + ")");
        var dup = Settings(Glow(), Glow());
        T.Ok(dup.Validate().Count > 0, "visual validation: a line configured twice is rejected");
        T.Ok(Throws(() => Build(Perf(NewSong("Hi")), Settings(new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Glow, glow = 1, chars = new List<LyricCharVisual> { new LyricCharVisual { index = 5 } } }))), "visual validation: character index beyond the line is rejected");
        var edge = Glow(); edge.glow = LyricVisualParams.MaxGlow; edge.core = LyricVisualParams.MaxCore; edge.haloWidth = LyricVisualParams.MaxHaloWidth; edge.outlineWidth = LyricVisualParams.MaxOutlineWidth; edge.opacity = 0; edge.fillOpacity = 1;
        T.Ok(Settings(edge).Validate().Count == 0 && !Throws(() => Build(Perf(NewSong("Hi")), Settings(edge))), "visual validation: boundary values are accepted");
        T.Ok(Throws(() => Build(Perf(NewSong("Hi")), Settings(new LyricLineVisual { trackIndex = 0, lineIndex = 0, glow = float.NaN }))), "visual validation: layout refuses invalid settings");
    }

    static LyricTypographySettings Typo(params LyricLineLayout[] lines) { var s = ScriptableObject.CreateInstance<LyricTypographySettings>(); s.lines.AddRange(lines); return s; }

    static void TypographyCoexistenceTests()
    {
        var perf = Perf(NewSong("Hello", "WORLD", "echo"));
        var layout = Typo(new LyricLineLayout { trackIndex = 0, lineIndex = 0, preset = LyricLayoutPreset.Diagonal, emphasis = new List<LyricCharEmphasis> { new LyricCharEmphasis { index = 1, scale = 1.6f } } },
            new LyricLineLayout { trackIndex = 0, lineIndex = 1, preset = LyricLayoutPreset.BackgroundGiant }, new LyricLineLayout { trackIndex = 0, lineIndex = 2, preset = LyricLayoutPreset.VerticalLeft });
        var vis = Settings(Glow(0, 1.5f), new LyricLineVisual { trackIndex = 0, lineIndex = 1, style = LyricGlyphStyle.Outline, fillOpacity = 0, opacity = .5f }, Glow(2, 1));
        vis.lines[0].chars.Add(new LyricCharVisual { index = 1, hasColor = true, color = new Color(1, 0, 1, 1), glowMultiplier = 2 });
        var plain = Build(perf, null, layout); var both = Build(perf, vis, layout);
        bool placement = plain.glyphs.Count == both.glyphs.Count;
        for (int i = 0; i < plain.glyphs.Count && placement; i++)
        {
            var a = plain.glyphs[i]; var b = both.glyphs[i];
            placement = a.rest.x == b.rest.x && a.rest.y == b.rest.y && a.rest.z == b.rest.z && a.scale.x == b.scale.x && a.scale.y == b.scale.y && a.rotation.x == b.rotation.x && a.rotation.y == b.rotation.y
                && a.rotation.z == b.rotation.z && a.start == b.start && a.end == b.end && a.move.x == b.move.x && a.trackOffset.x == b.trackOffset.x;
        }
        T.Ok(placement, "visual + layout: colours / glow never move, scale or retime a glyph (D3A layout, emphasis and giant preset unchanged)");
        var emph = both.glyphs.First(g => g.line == 0 && g.character == 1);
        T.Ok(Near(emph.color.r, 1.5f) && Near(emph.color.g, 0) && emph.visual.glow > 1.5f * 1.9f, "visual + layout: the emphasised character keeps its size multiplier and gets its own colour / glow");
        // the halo is in em, so an enlarged glyph gets a proportionally larger halo in the world
        var small = both.glyphs.First(g => g.line == 0 && g.character == 0);
        T.Ok(emph.scale.x > small.scale.x && emph.pad > 0 && Near(emph.pad, small.pad), "visual + layout: halo padding is in em (scales with the glyph)");
        // swapping the layout does not change the visual values
        var layout2 = Typo(new LyricLineLayout { trackIndex = 0, lineIndex = 0, preset = LyricLayoutPreset.TopCenter });
        var moved = Build(perf, vis, layout2);
        bool sameVisual = true;
        foreach (var g in both.glyphs) { var o = moved.glyphs.First(x => x.line == g.line && x.character == g.character); if (Program.Dump(g.visual) != Program.Dump(o.visual) || g.color.r != o.color.r || g.pad != o.pad) sameVisual = false; }
        T.Ok(sameVisual, "visual + layout: changing the layout does not change colour / glow settings");
        var giant = both.glyphs.First(g => g.line == 1);
        T.Ok(giant.visual.NeedsOutline && !giant.visual.NeedsHalo && giant.pad == 0 && Near(giant.color.a, .45f), "visual + layout: giant background word as a thin translucent outline");
        // Renderer / Material / data texture count
        T.Ok(both.groups.Count == 1 && both.groups[0].TexelsPerGlyph == 18, "visual + layout: still 1 group = 1 Renderer / 1 Material / 1 data texture");
        var perLine = Build(perf, vis, layout, LyricGpuGrouping.PerLine);
        T.Ok(perLine.groups.Count == 3 && perLine.groups[1].TexelsPerGlyph == 18 && perLine.groups[2].TexelsPerGlyph == 18, "visual + layout: PerLine grouping unchanged (width follows each group's content)");
        var onlyOne = Build(perf, Settings(Glow(0, 1)), null, LyricGpuGrouping.PerLine);
        T.Ok(onlyOne.groups[0].TexelsPerGlyph == 18 && onlyOne.groups[1].TexelsPerGlyph == 12 && onlyOne.groups[2].TexelsPerGlyph == 12, "visual + layout: groups without any visual keep the 12 texel legacy texture");
        T.Ok(Dump(Build(perf, vis, layout)) == Dump(both) && Dump(plain) == Dump(Build(perf, null, layout)), "visual + layout: deterministic output");
        var metrics = LyricGpuMetrics.Gpu(both);
        T.Ok(metrics.renderers == 1 && metrics.materials == 1 && metrics.dataTextures == 1 && metrics.dataTextureBytes == both.glyphs.Count * 18L * 16, "visual + layout: metrics count the wider data texture");
    }

    static void DemoTests()
    {
        LyricPerformance perf; LyricSong song; LyricTypographySettings typo;
        var settings = LyricVisualDemoData.Create("Yu Gothic", out perf, out song, out typo);
        T.Ok(settings.Validate().Count == 0 && typo.Validate().Count == 0 && LyricVisualDemoData.Scenes.Length == 8, "visual demo: 8 scenes, settings valid");
        var r = LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(perf), new Fake(), new LyricGpuBuildOptions { visual = settings, typography = typo });
        T.Ok(r.groups.Count == 1 && r.groups[0].TexelsPerGlyph == 18, "visual demo: 1 Renderer / 1 Material, 18 texel data texture");
        var line = new Func<int, List<LyricGpuGlyph>>(i => r.glyphs.Where(g => g.line == i).ToList());
        T.Ok(line(0).All(g => g.visual != null && g.visual.glow == 0) && line(1).All(g => g.visual.NeedsHalo), "visual demo: scene 1 plain, scene 2 glow");
        var night = line(2).OrderBy(g => g.character).ToList();
        T.Ok(night.Count == 11 && night[0].color.b > night[0].color.r * 1.5f && night[10].color.r > night[10].color.b * 1.1f && night[5].color.b > night[5].color.r * 1.5f && night[6].color.r > night[6].color.b * 1.1f, "visual demo: scene 3 blue-violet with pink characters");
        var shine = line(3).OrderBy(g => g.character).ToList(); var star = shine.First(g => g.character == 9);
        T.Ok(star.visual.glow > shine.First(g => g.character == 0).visual.glow * 4, "visual demo: scene 4 one character shines strongly");
        T.Ok(line(4).All(g => g.visual.NeedsOutline && !g.visual.NeedsHalo && g.visual.fillOpacity == 0 && g.scale.y > line(0)[0].scale.y * 2), "visual demo: scene 5 giant outline word");
        T.Ok(line(5)[0].visual.glow > line(6)[0].visual.glow * 2 && line(5)[0].rest.z != line(6)[0].rest.z, "visual demo: scene 6 foreground glows more than the background");
        T.Ok(line(7).All(g => g.visual.flash >= 3) && line(8).All(g => g.visual.glowEnd >= 0 && g.visual.glowEnd + g.visual.glowOut <= g.scatterTime + 1e-5f), "visual demo: scenes 7 / 8 flash and glow-out");
        T.Ok(Dump(r) == Dump(LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(perf), new Fake(), new LyricGpuBuildOptions { visual = settings, typography = typo })), "visual demo: deterministic");
        T.Ok(r.glyphs.All(g => g.start >= 0 && g.end > g.start), "visual demo: timings valid");
    }

    static string Between(string s, string from, string to) { int a = s.IndexOf(from); int b = s.IndexOf(to, a + 1); return a < 0 || b < 0 ? "" : s.Substring(a, b - a); }

    // Static checks of the shader source (NOT a shader compile): the texel table, blend, constants and function names must match the CPU reference.
    static void ShaderTextTests()
    {
        string path = "../../packages/com.menoustore.lyricparticlelive/Shaders/GpuLyric.shader";
        T.Ok(File.Exists(path), "visual shader: file exists");
        if (!File.Exists(path)) return;
        string s = File.ReadAllText(path);
        bool slots = true; for (int k = 12; k < LyricGpuFormat.TexelsPerGlyphBoost; k++) if (!s.Contains("VisData(id, " + k + ")")) slots = false;
        T.Ok(slots && !s.Contains("VisData(id, " + LyricGpuFormat.TexelsPerGlyphBoost + ")") && !s.Contains("Texel(id, 12)"), "visual shader: glow / dust / boost texels 12..20 are read through VisData, nothing beyond");
        T.Ok(s.Contains("_GlyphData_TexelSize.z > 12.5") && LyricGpuFormat.TexelsPerGlyph == 12, "visual shader: width of the data texture switches the glow data on");
        T.Ok(s.Contains("Blend One OneMinusSrcAlpha") && !s.Contains("Blend SrcAlpha OneMinusSrcAlpha") && s.Contains("float4(i.color.rgb * a, a)"), "visual shader: premultiplied blend, the legacy path writes rgb x alpha once");
        T.Ok(s.Contains("HALO_ALPHA = " + LyricVisualParams.HaloAlpha.ToString(".##", System.Globalization.CultureInfo.InvariantCulture)), "visual shader: HALO_ALPHA equals LyricVisualParams.HaloAlpha");
        T.Ok(s.Contains("float HaloShape(float blur)") && s.Contains("saturate(blur / .5)") && s.Contains("t * t * (3 - 2 * t)"), "visual shader: HaloShape = LyricGlowEval.HaloShape");
        T.Ok(s.Contains("float4 GlowEnvelope(") && s.Contains("(1 - fa) * (1 - fa)") && s.Contains("_SongTime < gEnd + gScatterTime") && s.Contains("g0.z * live * alphaBase") && s.Contains("g0.y + flash * FLASH_CORE"), "visual shader: envelope terms of LyricGlowEval.Envelope");
        T.Ok(s.Contains("glow.x > .0001") && s.Contains("alpha > .0001 ||"), "visual shader: a glyph is hidden only when body and glow are both gone");
        T.Ok(s.Contains("min(haloWidth, NEAR_RADIUS)") && s.Contains("FarCloud(i, haloWidth) * farMass") && s.Contains("(1 - fillCover)") && s.Contains("min((1 - (1 - HaloShape(blur)) * (1 - cloud)) * i.glow0.x, 2)") && s.Contains("float lightA = fillA + haloA * HALO_ALPHA") && s.Contains("saturate(lightA)"), "visual shader: near field + far cloud reach exactly the padding, halo outside the body, capped, premultiplied");
        T.Ok(s.Contains("step(0, q.x) * step(q.x, 1) * step(0, q.y) * step(q.y, 1)") && s.Contains("saturate(q)"), "visual shader: taps are masked and clamped to the glyph rectangle (no neighbouring glyph of the atlas)");
        T.Ok(s.Contains("lerp(i.glow1.x, 1, band)") && s.Contains("lerp(i.color.rgb * gain, whiteLevel.xxx, i.glow0.w)"), "visual shader: fill opacity / outline band / white core as in LyricGlowEval.Compose");
        T.Ok(!s.Contains("GrabPass") && !s.Contains("#pragma geometry") && s.Count(c => c == '{') == s.Count(c => c == '}') && s.Count(c => c == '(') == s.Count(c => c == ')'), "visual shader: no grab pass / geometry, balanced braces");
        T.Ok(!System.Text.RegularExpressions.Regex.IsMatch(s, @"\b(float|float2|float3|float4|int|bool)\s+(line|distance|point|triangle|local|half|sample|texture)\b"), "visual shader: no reserved names as variables");
        T.Ok(s.Split(new[] { "Pass" }, StringSplitOptions.None).Length - 1 >= 1 && Between(s, "SubShader", "ENDCG").Count(c => c == '\n') > 0 && s.Split(new[] { "\n        Pass" }, StringSplitOptions.None).Length == 2, "visual shader: still one pass");
    }

    static void FormatTests()
    {
        // the documented texel table and the writer agree on the width
        T.Ok(LyricGpuFormat.TexelsPerGlyphVisual == 18 && LyricGpuFormat.TexelsPerGlyphVisual * 16 * LyricGpuFormat.MaxGlyphsPerGroup <= 8 * 1024 * 1024, "visual data: 18 texels x 16384 glyphs stays within 8 MB");
        var g = One(Glow()); var d = new float[24]; LyricGpuLayout.WriteVisualTexels(g, d, 0);
        T.Ok(d.Length == (LyricGpuFormat.TexelsPerGlyphVisual - LyricGpuFormat.TexelsPerGlyph) * 4 && d.All(f => !float.IsNaN(f) && !float.IsInfinity(f)), "visual data: 6 extra texels, all finite");
        var plain = new LyricGpuGlyph { metrics = new Fake_Metrics().M }; var e = new float[24]; LyricGpuLayout.WriteVisualTexels(plain, e, 0);
        T.Ok(e[0] == 0 && e[1] == 1 && e[2] == 1 && e[5] == 1, "visual data: neutral defaults without a visual");
    }
    sealed class Fake_Metrics { public LyricGpuGlyphMetrics M { get { LyricGpuGlyphMetrics m; new Fake().TryGet(0, 0, 'A', out m); return m; } } }


    // ---- D3B-1.1 halo quality: CPU twin of the sampling, compared with the D3B-1 three-ring method on a synthetic thin-stroke glyph ----
    const float InkW = .5f, InkH = .6f, Stroke = .08f;       // em; a thin "H" (two bars + crossbar), about 5 atlas px per stroke
    static float H(float x, float y)                           // coverage at an offset from the glyph centre (em); 0 outside the glyph rectangle
    {
        if (Math.Abs(x) > InkW / 2 || Math.Abs(y) > InkH / 2) return 0;
        return (Math.Abs(x) > InkW / 2 - Stroke || Math.Abs(y) < Stroke / 2) ? 1 : 0;
    }
    static float OldHalo(float px, float py, float R)           // D3B-1: centre + rings of 6 / 10 / 14 taps at .28 / .6 / 1.0 R
    {
        Func<float, int, float, float> ring = (r, n, rot) => { float sum = 0; for (int k = 0; k < n; k++) { float a = rot + k * (6.2831853f / n); sum += H(px + (float)Math.Cos(a) * r, py + (float)Math.Sin(a) * r); } return sum / n; };
        float b = .22f * H(px, py) + .30f * ring(R * .28f, 6, 0) + .28f * ring(R * .6f, 10, .31f) + .20f * ring(R, 14, .12f);
        return LyricGlowEval.HaloShape(b);
    }
    static float NewHalo(float px, float py, float R)
    {
        float near = LyricGlowEval.NearBlur((dx, dy) => H(px + dx, py + dy), Math.Min(R, LyricVisualParams.NearRadius));
        return LyricGlowEval.HaloMix(near, LyricGlowEval.FarCloud(px, py, InkW, InkH, R));
    }
    // roughness = RMS of the second difference of the samples along a path (0 = perfectly smooth), non-monotonic = number of upward steps along an outward ray
    static float Roughness(float[] v) { double s = 0; for (int i = 1; i + 1 < v.Length; i++) { double d = v[i - 1] - 2 * v[i] + v[i + 1]; s += d * d; } return (float)Math.Sqrt(s / (v.Length - 2)); }

    static void HaloQualityTests()
    {
        // taps: area-uniform, inside the radius, positive weights, no ring structure
        float rn = .07f; int n = LyricVisualParams.NearTaps; var radii = new List<float>(); bool inside = true, weights = true; int inner = 0;
        for (int k = 0; k < n; k++)
        {
            float dx, dy, w; LyricGlowEval.NearTap(k, rn, out dx, out dy, out w);
            float r = (float)Math.Sqrt(dx * dx + dy * dy); radii.Add(r);
            if (r > rn + 1e-6f) inside = false; if (!(w > 0 && w <= 1)) weights = false; if (r < rn * .5f) inner++;
        }
        T.Ok(inside && weights && n == 20, "halo taps: 20 taps, all within the radius, weights in (0, 1]");
        T.Ok(Math.Abs(inner - n / 4) <= 1, "halo taps: equal area per tap (a quarter of the taps lie within half the radius)");
        var sorted = radii.OrderBy(x => x).ToList(); float minGap = 1; for (int i = 1; i < sorted.Count; i++) minGap = Math.Min(minGap, sorted[i] - sorted[i - 1]);
        T.Ok(minGap > rn * .005f && radii.Distinct().Count() == n, "halo taps: every tap has its own radius (no ring of equal-radius taps)");
        // angular coverage: no empty half-plane (golden angle)
        bool spread = true; for (int d = 0; d < 360; d += 30) { int c = 0; for (int k = 0; k < n; k++) { float dx, dy, w; LyricGlowEval.NearTap(k, 1, out dx, out dy, out w); float ang = (float)(Math.Atan2(dy, dx) * 180 / Math.PI); float diff = Math.Abs(((ang - d + 540) % 360) - 180); if (diff <= 90) c++; } if (c < 5) spread = false; }
        T.Ok(spread, "halo taps: every direction is covered");
        T.Ok(LyricGlowEval.NearBlur((x, y) => 1, .07f) > .999999f && LyricGlowEval.NearBlur((x, y) => 0, .07f) == 0, "halo near: a constant coverage gives the same constant");
        // far cloud: 1 at the centre, 0 exactly haloWidth beyond the rectangle, monotonic, never outside the padded quad
        float R = .3f;
        T.Ok(Near(LyricGlowEval.FarCloud(0, 0, InkW, InkH, R), 1) && LyricGlowEval.FarCloud(InkW / 2 + R, 0, InkW, InkH, R) == 0 && LyricGlowEval.FarCloud(0, InkH / 2 + R, InkW, InkH, R) == 0, "halo far: peak at the centre, exactly 0 at haloWidth beyond the rectangle");
        bool monoFar = true, zeroOutside = true, symmetric = true;
        for (float x = 0; x < InkW / 2 + R; x += .005f) if (LyricGlowEval.FarCloud(x + .005f, 0, InkW, InkH, R) > LyricGlowEval.FarCloud(x, 0, InkW, InkH, R) + 1e-7f) monoFar = false;
        for (float x = -InkW / 2 - R; x <= InkW / 2 + R; x += .02f) for (float y = -InkH / 2 - R; y <= InkH / 2 + R; y += .02f)
        {
            float f = LyricGlowEval.FarCloud(x, y, InkW, InkH, R);
            if (f < 0 || f > 1) zeroOutside = false;
            if (Math.Abs(f - LyricGlowEval.FarCloud(-x, -y, InkW, InkH, R)) > 1e-6f) symmetric = false;
        }
        T.Ok(monoFar && zeroOutside && symmetric, "halo far: monotonic outwards, within 0..1 over the padded quad, symmetric");
        T.Ok(LyricGlowEval.FarCloud(InkW / 2 + R, InkH / 2 + R, InkW, InkH, R) == 0, "halo far: zero at the corner of the padded quad (no square cut)");
        // mix: 0 with nothing, monotonic in both, bounded
        bool mix = LyricGlowEval.HaloMix(0, 0) == 0;
        for (float a = 0; a <= 1; a += .1f) for (float b = 0; b <= 1; b += .1f) { float m = LyricGlowEval.HaloMix(a, b); if (m < 0 || m > 1 || m < LyricGlowEval.HaloMix(Math.Max(0, a - .1f), b) - 1e-6f || m < LyricGlowEval.HaloMix(a, Math.Max(0, b - .1f)) - 1e-6f) mix = false; }
        T.Ok(mix, "halo mix: 0 without glyph / cloud, monotonic, within 0..1");
        // the halo never needs more than the padding: nothing is sampled or drawn further than haloWidth from the rectangle
        bool bounded = true;
        foreach (float w in new[] { .02f, .07f, .3f, 1f })
            for (float x = -InkW / 2 - w; x <= InkW / 2 + w + 1e-4f; x += .03f) for (float y = -InkH / 2 - w; y <= InkH / 2 + w + 1e-4f; y += .03f)
            {
                float nb = LyricGlowEval.NearBlur((dx, dy) => H(x + dx, y + dy), Math.Min(w, LyricVisualParams.NearRadius));
                bool outside = Math.Abs(x) > InkW / 2 + w - 1e-4f || Math.Abs(y) > InkH / 2 + w - 1e-4f;
                if (outside && (nb > 1e-6f && (Math.Abs(x) > InkW / 2 + w || Math.Abs(y) > InkH / 2 + w))) bounded = false;
            }
        T.Ok(bounded, "halo bounds: near taps never reach glyph pixels from outside the padded quad (any halo width)");

        // old vs new on the synthetic glyph: concentric rings / dots show as roughness along an arc and as non-monotonic steps along a ray
        string dir = Environment.GetEnvironmentVariable("HALO_PGM_DIR");
        foreach (float wide in new[] { .15f, .3f, .6f })
        {
            // arc at a constant distance from the right bar, sweeping the whole bar height
            var oldArc = new float[240]; var newArc = new float[240];
            for (int i = 0; i < 240; i++) { float y = (i / 239f - .5f) * (InkH * .9f); float x = InkW / 2 + wide * .5f; oldArc[i] = OldHalo(x, y, wide); newArc[i] = NewHalo(x, y, wide); }
            // outward ray from the bar edge
            int upOld = 0, upNew = 0; float po = float.MaxValue, pn = float.MaxValue;
            for (int i = 0; i < 400; i++) { float x = InkW / 2 + wide * i / 399f; float o = OldHalo(x, .12f, wide), nw = NewHalo(x, .12f, wide); if (o > po + 1e-4f) upOld++; if (nw > pn + 1e-4f) upNew++; po = o; pn = nw; }
            float ro = Roughness(oldArc), rnw = Roughness(newArc);
            Console.WriteLine("halo width " + wide.ToString("0.##") + ": arc roughness old " + ro.ToString("0.0000") + " new " + rnw.ToString("0.0000") + ", non-monotonic steps old " + upOld + " new " + upNew);
            T.Ok(rnw <= ro, "halo quality (width " + wide.ToString("0.##") + "): arc is not rougher than the three-ring method");
            T.Ok(upNew == 0, "halo quality (width " + wide.ToString("0.##") + "): halo decays monotonically along an outward ray");
        }
        // the far part carries wide halos: at the widest setting the roughness stays as low as with a narrow one
        float[] a1 = new float[240], a2 = new float[240];
        for (int i = 0; i < 240; i++) { float y = (i / 239f - .5f) * InkH * .9f; a1[i] = NewHalo(InkW / 2 + .075f, y, .15f); a2[i] = NewHalo(InkW / 2 + .3f, y, .6f); }
        T.Ok(Roughness(a2) <= Roughness(a1) * 1.5f + 1e-4f, "halo quality: a wide halo is not rougher than a narrow one (the wide part is analytic)");
        if (!string.IsNullOrEmpty(dir))   // optional: CPU image of both methods (not a substitute for the Unity shader)
            foreach (float wide in new[] { .3f, .6f })
                foreach (var m in new[] { "old", "new" })
                {
                    int W = 256, Hh = 256; var bytes = new byte[W * Hh]; float span = Math.Max(InkW, InkH) + 2 * wide + .1f;
                    for (int y = 0; y < Hh; y++) for (int x = 0; x < W; x++)
                    {
                        float px = (x / (float)(W - 1) - .5f) * span, py = (.5f - y / (float)(Hh - 1)) * span;
                        float body = H(px, py), halo = m == "old" ? (Math.Abs(px) <= InkW / 2 + wide && Math.Abs(py) <= InkH / 2 + wide ? OldHalo(px, py, wide) : 0) : (Math.Abs(px) <= InkW / 2 + wide && Math.Abs(py) <= InkH / 2 + wide ? NewHalo(px, py, wide) : 0);
                        bytes[y * W + x] = (byte)(255 * Math.Min(1, body + halo * (1 - body)));
                    }
                    var ms = new MemoryStream(); var header = System.Text.Encoding.ASCII.GetBytes("P5\n" + W + " " + Hh + "\n255\n"); ms.Write(header, 0, header.Length); ms.Write(bytes, 0, bytes.Length);
                    File.WriteAllBytes(Path.Combine(dir, "halo_" + m + "_" + wide.ToString("0.##") + ".pgm"), ms.ToArray());
                }
    }

    // ---- D3B-2: sparkle / dissolve / mist ----
    static LyricLineVisual Dust(int line = 0) { return new LyricLineVisual { trackIndex = 0, lineIndex = line, style = LyricGlyphStyle.Glow, glow = 1, haloWidth = .3f, sparkle = .5f }; }

    static void DustDataTests()
    {
        var perf = Perf(NewSong("Hello", "World", "Plain"));
        var d = Dust(0); d.dissolve = .8f; d.dissolveEdge = .2f; d.dissolveDrift = .4f; d.mist = .6f; d.sparkleSize = .03f; d.sparkleSpeed = 2; d.sparkleReach = .5f;
        d.chars.Add(new LyricCharVisual { index = 0, sparkleMultiplier = 2 });
        var r = Build(perf, Settings(d, Glow(1, 1)));
        var grp = r.groups[0]; int stride = grp.TexelsPerGlyph * 4;
        T.Ok(grp.TexelsPerGlyph == LyricGpuFormat.TexelsPerGlyphDust && grp.texels.Length == r.glyphs.Count * 20 * 4 && grp.HasDust, "dust data: one group, 20 texel wide only because a glyph uses D3B-2");
        var a = r.glyphs.First(x => x.line == 0 && x.character == 0); var b = r.glyphs.First(x => x.line == 0 && x.character == 1); var other = r.glyphs.First(x => x.line == 1);
        int oa = a.idInGroup * stride + 72, ob = b.idInGroup * stride + 72, oo = other.idInGroup * stride + 72;
        var t = grp.texels;
        T.Ok(Near(t[oa], 1) && Near(t[oa + 1], .03f) && Near(t[oa + 2], 2) && Near(t[oa + 3], .5f) && Near(t[oa + 4], .8f) && Near(t[oa + 5], .2f) && Near(t[oa + 6], .4f) && Near(t[oa + 7], .6f), "dust data: texels 18 / 19 = sparkle x character multiplier (capped at 1), size, speed, reach, dissolve, edge, drift, mist");
        T.Ok(Near(t[ob], .5f), "dust data: plain character keeps the line's sparkle");
        T.Ok(t[oo] == 0 && t[oo + 4] == 0 && t[oo + 7] == 0, "dust data: glyphs without D3B-2 get zeros inside a dust texture");
        // texel 14.w carries the quad padding the shader's sparkle region ends at
        float up, uf; LyricGlowEval.UnpackPadFar(t[a.idInGroup * stride + 48 + 8 + 3], out up, out uf);
        T.Ok(Near(up, a.pad, 1e-4f) && Near(a.pad, .5f) && Near(uf, LyricVisualParams.FarMass), "dust data: texel 14.w = quad padding (largest of halo width and sparkle reach) + legacy far cloud code");
        // widths: only the groups that need them
        var onlyGlow = Build(perf, Settings(Glow(0, 1)));
        T.Ok(onlyGlow.groups[0].TexelsPerGlyph == 18 && !onlyGlow.groups[0].HasDust, "dust data: a D3B-1 style group stays 18 wide");
        var per = Build(perf, Settings(Dust(0)), null, LyricGpuGrouping.PerLine);
        T.Ok(per.groups[0].TexelsPerGlyph == 20 && per.groups[1].TexelsPerGlyph == 12 && per.groups[2].TexelsPerGlyph == 12, "dust data: PerLine grouping, only the sparkle line pays for 20 texels");
        // style independence
        var normal = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Normal, sparkle = .4f };
        var vn = Build(perf, Settings(normal)).glyphs[0].visual;
        T.Ok(vn.HasSparkle && vn.glow == 0 && vn.Pad == vn.sparkleReach, "dust data: sparkle works with the Normal style (no halo, padding = sparkle reach)");
        var mistOnly = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Glow, glow = 1, haloWidth = .2f, mist = .5f };
        var vm = Build(perf, Settings(mistOnly)).glyphs[0].visual;
        T.Ok(vm.UsesDust && !vm.HasSparkle && !vm.HasDissolve && Near(vm.Pad, .2f), "dust data: mist alone adds no padding beyond the halo");
        var big = Dust(0); big.haloWidth = .6f; big.sparkleReach = .2f;
        T.Ok(Near(Build(perf, Settings(big)).glyphs[0].pad, .6f), "dust data: padding = max(halo width, sparkle reach)");
        // legacy: default D3B-2 fields change nothing
        T.Ok(new LyricLineVisual().IsDefault && !new LyricLineVisual { sparkle = .1f }.IsDefault && !new LyricLineVisual { dissolve = 1 }.IsDefault && !new LyricLineVisual { mist = .1f }.IsDefault, "dust data: default line is default, any D3B-2 value is not");
        var def = Build(perf, Settings(new LyricLineVisual { trackIndex = 0, lineIndex = 0 }));
        T.Ok(Dump(def) == Dump(Build(perf, null)), "dust data: all-default entries stay byte-identical to the legacy output");
        // D3A coexistence
        var layout = Typo(new LyricLineLayout { trackIndex = 0, lineIndex = 0, preset = LyricLayoutPreset.Diagonal }, new LyricLineLayout { trackIndex = 0, lineIndex = 1, preset = LyricLayoutPreset.BackgroundGiant });
        var plain = Build(perf, null, layout); var both = Build(perf, Settings(Dust(0), Dust(1)), layout);
        bool same = plain.glyphs.Count == both.glyphs.Count;
        for (int i = 0; i < plain.glyphs.Count && same; i++) { var p = plain.glyphs[i]; var q = both.glyphs[i]; same = p.rest.x == q.rest.x && p.rest.y == q.rest.y && p.rest.z == q.rest.z && p.scale.x == q.scale.x && p.start == q.start && p.end == q.end; }
        T.Ok(same && both.groups.Count == 1 && Dump(both) == Dump(Build(perf, Settings(Dust(0), Dust(1)), layout)), "dust + layout: diagonal / giant lines keep their placement and timing, 1 Renderer, deterministic");
    }

    static void DissolveTests()
    {
        var d = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Glow, glow = 1, dissolve = 1 };
        var g = One(d, 1.6f); var legacy = One(Glow(0, 1), 1.6f);
        float mid = g.end + .8f;
        var pose = LyricGpuEval.Evaluate(g, mid); var lpose = LyricGpuEval.Evaluate(legacy, mid);
        T.Ok(pose.scatter == 0 && lpose.scatter > 0 && Near(LyricGlowEval.DissolveT(g, mid), .5f), "dissolve: no tile scatter during the exit (the legacy glyph scatters), progress 0.5 mid-exit");
        T.Ok(Near(pose.opacity, 1) && LyricGlowEval.BodyAlpha(g, pose, mid) > 0 && LyricGpuEval.Alpha(legacy, lpose) < g.color.a, "dissolve: the body does not fade; the fragment melts it");
        float endT = g.end + g.scatterTime;
        T.Ok(LyricGlowEval.BodyAlpha(g, LyricGpuEval.Evaluate(g, endT), endT) == 0 && LyricGlowEval.BodyAlpha(g, LyricGpuEval.Evaluate(g, endT + 50), endT + 50) == 0, "dissolve: gone exactly when the exit is over, and stays gone");
        T.Ok(LyricGlowEval.Hidden(g, LyricGpuEval.Evaluate(g, endT + 1), endT + 1) && !LyricGlowEval.Hidden(g, LyricGpuEval.Evaluate(g, g.end - .1f), g.end - .1f), "dissolve: hidden after the exit, visible before");
        T.Ok(LyricGlowEval.DissolveT(g, g.end - 1) == 0 && LyricGlowEval.DissolveT(legacy, mid) == 0, "dissolve: progress is 0 while alive and for glyphs without dissolve");
        var s = LyricGpuEval.Evaluate(g, g.start + g.enter); var ls = LyricGpuEval.Evaluate(legacy, g.start + g.enter);
        T.Ok(s.position.x == ls.position.x && s.scale == ls.scale && s.opacity == ls.opacity, "dissolve: appearance is unchanged");
        // mask
        bool ends = true, mono = true; float rimMax = 0;
        for (float n = 0; n <= 1.0001f; n += .05f)
        {
            if (LyricGlowEval.DissolveAlive(n, 0, .2f) < 1 - 1e-5f || LyricGlowEval.DissolveAlive(n, 1, .2f) > 1e-5f) ends = false;
            float prev = 2; for (float dT = 0; dT <= 1.0001f; dT += .05f) { float a = LyricGlowEval.DissolveAlive(n, dT, .2f); if (a > prev + 1e-6f || a < 0 || a > 1) mono = false; prev = a; rimMax = Math.Max(rimMax, LyricGlowEval.DissolveRim(a)); }
        }
        T.Ok(ends && mono, "dissolve mask: fully alive at 0, fully gone at 1, monotonic in progress, within 0..1 for every noise value");
        T.Ok(Near(rimMax, 1, 1e-2f) && LyricGlowEval.DissolveRim(0) == 0 && LyricGlowEval.DissolveRim(1) == 0 && Near(LyricGlowEval.DissolveRim(.5f), 1), "dissolve rim: glows only on the melting edge");
        // the halo / sparkles follow the glow window, which is over by the end of the exit
        T.Ok(LyricGlowEval.Envelope(g, endT).glow == 0 && LyricGlowEval.SparkleAmp(One(Dust(0)), endT + 1) == 0, "dissolve: glow and sparkle windows end with the exit");
    }

    static void SparkleTests()
    {
        // hash / noise
        bool range = true; float mn = 1, mx = 0;
        for (int i = -20; i < 20; i++) for (int j = -20; j < 20; j++) { float a, b; LyricGlowEval.Hash22(i + .5f, j + 3.7f, out a, out b); if (a < 0 || a >= 1 || b < 0 || b >= 1) range = false; mn = Math.Min(mn, a); mx = Math.Max(mx, a); }
        T.Ok(range && mn < .1f && mx > .9f, "sparkle hash: 0..1, spread over the whole range");
        float step = 0; for (float x = 0; x < 6; x += .01f) step = Math.Max(step, Math.Abs(LyricGlowEval.ValueNoise(x + .01f, 1.3f) - LyricGlowEval.ValueNoise(x, 1.3f)));
        T.Ok(step < .06f, "value noise: continuous (no jumps between neighbouring points)");
        // sparkles: sparse, deterministic, bounded, twinkling
        float size = .02f, speed = 1.2f; int total = 0, lit = 0; bool bounded = true;
        for (int i = 0; i < 160; i++) for (int j = 0; j < 160; j++)
        {
            float v = LyricGlowEval.Sparkle((i / 160f - .5f) * .8f, (j / 160f - .5f) * .8f, .37f, 5.1f, .35f, size, speed, 0);
            total++; if (v > .05f) lit++; if (v < 0 || v > 1) bounded = false;
        }
        T.Ok(bounded && lit > 0 && lit / (float)total < .06f, "sparkle: a handful of tiny stars, not a haze (" + (100f * lit / total).ToString("0.00") + "% of the pixels lit at amount 0.35)");
        T.Ok(LyricGlowEval.Sparkle(.1f, .2f, 3, 1, 0, size, speed, 0) == 0, "sparkle: amount 0 shows nothing");
        float c1 = 0, c2 = 0; for (int i = 0; i < 400; i++) for (int j = 0; j < 400; j++) { float x = (i / 400f - .5f) * 1.2f, y = (j / 400f - .5f) * 1.2f; if (LyricGlowEval.Sparkle(x, y, .5f, 2, .2f, size, 0, 0) > .01f) c1++; if (LyricGlowEval.Sparkle(x, y, .5f, 2, .8f, size, 0, 0) > .01f) c2++; }
        T.Ok(c2 > c1 * 2, "sparkle: more amount = more stars");
        // time: deterministic, periodic with the twinkle speed, varies in between
        float px = 0, py = 0; float best = 0; for (int i = 0; i < 400 && best == 0; i++) for (int j = 0; j < 400 && best == 0; j++) { float x = (i / 400f - .5f) * 1.2f, y = (j / 400f - .5f) * 1.2f; if (LyricGlowEval.Sparkle(x, y, 0, 2, 1, size, speed, 0) > .5f) { px = x; py = y; best = 1; } }
        float t0 = LyricGlowEval.Sparkle(px, py, 0, 2, 1, size, speed, 0), t1 = LyricGlowEval.Sparkle(px, py, 1 / speed, 2, 1, size, speed, 0), tHalf = LyricGlowEval.Sparkle(px, py, .5f / speed, 2, 1, size, speed, 0);
        T.Ok(best == 1 && Near(t0, t1, 1e-3f) && LyricGlowEval.Sparkle(px, py, 0, 2, 1, size, speed, 0) == t0, "sparkle: deterministic and periodic in the song time (scrubbing back gives the same picture)");
        bool varies = false; for (float tt = 0; tt < 1 / speed; tt += .05f) if (Math.Abs(LyricGlowEval.Sparkle(px, py, tt, 2, 1, size, speed, 0) - t0) > .05f) varies = true;
        T.Ok(varies, "sparkle: twinkles (brightness changes over time)");
        // rise: dust moves up as a rigid pattern
        float shifted = LyricGlowEval.Sparkle(px, py + .2f, 0, 2, 1, size, speed, .2f);
        T.Ok(Near(shifted, t0, 1e-3f), "sparkle: the rise shifts the whole field upwards");
        // region: full inside the glyph rectangle, 0 at the padded edge, monotonic
        T.Ok(LyricGlowEval.SparkleRegion(0, 0, .5f, .6f, .25f) == 1 && LyricGlowEval.SparkleRegion(.25f + .25f, 0, .5f, .6f, .25f) == 0 && LyricGlowEval.SparkleRegion(.25f + .25f, .3f + .25f, .5f, .6f, .25f) == 0, "sparkle region: covers the glyph, ends exactly at the padded quad (no square cut)");
        bool monoR = true; for (float x = 0; x < .5f; x += .01f) if (LyricGlowEval.SparkleRegion(x + .01f, 0, .5f, .6f, .25f) > LyricGlowEval.SparkleRegion(x, 0, .5f, .6f, .25f) + 1e-6f) monoR = false;
        T.Ok(monoR, "sparkle region: monotonic outwards");
        // mist
        bool ident = true, rangeM = true; double sum = 0; int n = 0;
        for (int i = 0; i < 80; i++) for (int j = 0; j < 80; j++)
        {
            float x = (i - 40) * .02f, y = (j - 40) * .02f;
            if (LyricGlowEval.MistFactor(x, y, 1.5f, 3, 0) != 1) ident = false;
            float m = LyricGlowEval.MistFactor(x, y, 1.5f, 3, 1); if (m < 0 || m > 2) rangeM = false; sum += m; n++;
        }
        T.Ok(ident && rangeM && Math.Abs(sum / n - 1) < .2, "mist: identity at 0, within 0..2 and about 1 on average at 1 (patchy, not darker overall)");
        T.Ok(LyricGlowEval.MistFactor(.1f, .2f, 4, 3, .7f) == LyricGlowEval.MistFactor(.1f, .2f, 4, 3, .7f) && LyricGlowEval.MistFactor(.1f, .2f, 4, 3, 1) != LyricGlowEval.MistFactor(.1f, .2f, 9, 3, 1), "mist: deterministic, drifts slowly with the song time");
        // amplitude follows the glow window; nothing outside it
        var g = One(Dust(0));
        T.Ok(LyricGlowEval.SparkleAmp(g, g.start - 1) == 0 && LyricGlowEval.SparkleAmp(g, g.start + 1.5f) > 0 && LyricGlowEval.SparkleAmp(g, g.end + g.scatterTime) == 0, "sparkle amplitude: follows the glow window (starts with the glyph, ends with its exit)");
        T.Ok(Near(LyricGlowEval.SparkleAmp(g, g.start + 1.5f), .5f * g.color.a, 1e-3f), "sparkle amplitude: amount x colour alpha");
    }

    static void DustValidationTests()
    {
        var bad = new Action<LyricLineVisual>[]
        {
            l => l.sparkle = -.1f, l => l.sparkle = 1.5f, l => l.sparkle = float.NaN, l => l.sparkleSize = 0, l => l.sparkleSize = .5f, l => l.sparkleSpeed = -1, l => l.sparkleSpeed = 99, l => l.sparkleReach = 2, l => l.sparkleReach = float.PositiveInfinity,
            l => l.dissolve = 2, l => l.dissolve = float.NaN, l => l.dissolveEdge = 0, l => l.dissolveEdge = 1, l => l.dissolveDrift = -1, l => l.dissolveDrift = 9, l => l.mist = -1, l => l.mist = 3,
            l => l.chars.Add(new LyricCharVisual { index = 0, sparkleMultiplier = -1 }), l => l.chars.Add(new LyricCharVisual { index = 0, sparkleMultiplier = 99 })
        };
        int rejected = 0; foreach (var mutate in bad) { var l = Dust(); mutate(l); if (Rejects(l)) rejected++; }
        T.Ok(rejected == bad.Length, "dust validation: every out-of-range / NaN value is rejected (" + rejected + "/" + bad.Length + ")");
        var edge = Dust(); edge.sparkle = 1; edge.sparkleSize = LyricVisualParams.MaxSparkleSize; edge.sparkleSpeed = LyricVisualParams.MaxSparkleSpeed; edge.sparkleReach = LyricVisualParams.MaxReach; edge.dissolve = 1; edge.dissolveEdge = .5f; edge.dissolveDrift = LyricVisualParams.MaxDrift; edge.mist = 1;
        T.Ok(Settings(edge).Validate().Count == 0 && !Throws(() => Build(Perf(NewSong("Hi")), Settings(edge))), "dust validation: boundary values are accepted");
    }

    static void DustDemoTests()
    {
        LyricPerformance perf; LyricSong song; LyricTypographySettings typo;
        var settings = LyricDustDemoData.Create("Yu Gothic", out perf, out song, out typo);
        T.Ok(settings.Validate().Count == 0 && typo.Validate().Count == 0 && LyricDustDemoData.Scenes.Length == 6, "dust demo: 6 scenes, settings valid");
        var r = LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(perf), new Fake(), new LyricGpuBuildOptions { visual = settings, typography = typo });
        T.Ok(r.groups.Count == 1 && r.groups[0].TexelsPerGlyph == 20, "dust demo: 1 Renderer / 1 Material, 20 texel data texture");
        var line = new Func<int, List<LyricGpuGlyph>>(i => r.glyphs.Where(g => g.line == i).ToList());
        T.Ok(line(0).All(g => !g.visual.UsesDust) && line(1).All(g => g.visual.HasSparkle && g.visual.sparkle < .5f), "dust demo: scene 1 glow only, scene 2 a little sparkle");
        var wish = line(2).OrderBy(g => g.character).ToList();
        T.Ok(wish.Where(g => g.character >= 12).All(g => g.visual.sparkle > wish[0].visual.sparkle * 3) && wish.Where(g => g.character >= 12).All(g => g.visual.glow > wish[0].visual.glow * 1.5f), "dust demo: scene 3 the emphasised word sparkles and glows more");
        T.Ok(line(3).All(g => g.visual.mist > 0 && g.visual.mist <= .3f && g.visual.NeedsHalo && g.visual.farCloud <= .15f), "dust demo: scene 4 misty halo");
        T.Ok(line(4).All(g => g.visual.HasDissolve && g.scatterTime >= 1.5f), "dust demo: scene 5 dissolve with a long exit");
        T.Ok(line(5).All(g => g.visual.HasSparkle && g.visual.HasDissolve) && line(6).All(g => g.visual.NeedsOutline && g.pad > 0 && g.pad <= LyricVisualParams.OutlineSparkleReach + 1e-6f && g.scale.y > line(0)[0].scale.y * 2), "dust demo: scene 6 diagonal line and giant background word");
        T.Ok(Dump(r) == Dump(LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(perf), new Fake(), new LyricGpuBuildOptions { visual = settings, typography = typo })), "dust demo: deterministic");
    }

    static void DustShaderTextTests()
    {
        string path = "../../packages/com.menoustore.lyricparticlelive/Shaders/GpuLyric.shader";
        if (!File.Exists(path)) { T.Ok(false, "dust shader: file exists"); return; }
        string s = File.ReadAllText(path); var inv = System.Globalization.CultureInfo.InvariantCulture;
        T.Ok(s.Contains("_GlyphData_TexelSize.z > 18.5") && LyricGpuFormat.TexelsPerGlyphVisual == 18 && LyricGpuFormat.TexelsPerGlyphDust == 20, "dust shader: width of the data texture switches the dust data on");
        T.Ok(s.Contains("SPARK_CELL = " + LyricVisualParams.SparkleCell.ToString(".##", inv)) && s.Contains("SPARK_DENSITY = " + LyricVisualParams.SparkleDensity.ToString(".##", inv)) && s.Contains("MIST_FREQ = " + LyricVisualParams.MistFreq.ToString("0.0", inv)) && s.Contains("DISS_FREQ = " + LyricVisualParams.DissolveFreq.ToString("0", inv)), "dust shader: constants equal LyricVisualParams");
        T.Ok(s.Contains("frac(float3(p.x, p.y, p.x) * float3(.1031, .1030, .0973))") && s.Contains("p3 += dot(p3, p3.yzx + 33.33)") && s.Contains("frac((p3.xx + p3.yz) * p3.zy)"), "dust shader: Hash22 arithmetic = LyricGlowEval.Hash22");
        T.Ok(s.Contains("tw = tw * tw * tw") && s.Contains("saturate(1 - m / (size * .15))") && s.Contains("saturate(1 - d / (size * 3))") && s.Contains("dp = (g - cellId - (.2 + .6 * h01)) * SPARK_CELL") && s.Contains("h23.x < amount * SPARK_DENSITY"), "dust shader: sparkle star = LyricGlowEval.Sparkle");
        T.Ok(s.Contains("saturate((noise - (dT * (1 + i.dust1.y) - i.dust1.y)) / i.dust1.y)") && s.Contains("alive * (1 - alive) * 4") && s.Contains("saturate((ValueNoise(pe * DISS_FREQ + seed) - .2) / .6)"), "dust shader: dissolve mask / rim = LyricGlowEval.DissolveAlive / DissolveRim");
        T.Ok(s.Contains("c / .35") && s.Contains("i.glow1.w - 1") && s.Contains("float4(light, saturate(lightA))"), "dust shader: sparkle region ends at the quad padding, premultiplied output");
        T.Ok(s.Contains("(!scatterWithExit && !dissolving)") && s.Contains("((exitId == 0 || scatterWithExit) && !dissolving)") && s.Contains("dissolving && _SongTime >= gEnd + gScatterTime"), "dust shader: dissolve replaces the exit fade / tile scatter, gone at the end of the exit");
        T.Ok(s.Contains("alpha > .0001 || glow.x > .0001 || sparkleAmp > .0001"), "dust shader: a glyph is hidden only when body, glow and sparkle are all gone");
        int interpolators = System.Text.RegularExpressions.Regex.Matches(s.Substring(s.IndexOf("struct v2f"), s.IndexOf("UNITY_VERTEX_OUTPUT_STEREO") - s.IndexOf("struct v2f")), "TEXCOORD\\d").Count;
        T.Ok(interpolators <= 10 && interpolators >= 9, "dust shader: " + interpolators + " texcoord interpolators (shader model 3.0 allows 10)");
        T.Ok(!System.Text.RegularExpressions.Regex.IsMatch(s, @"\b(float|float2|float3|float4|int|bool)\s+(near|far|line|distance|point|triangle|local|half|sample|texture)\b") && s.Count(c => c == '{') == s.Count(c => c == '}'), "dust shader: no reserved names, balanced braces");
    }

    // ---- D3B-2.1 Bloom-first polish ----
    static void BloomPolishTests()
    {
        // HDR shoulder: identity up to the knee, monotonic, continuous, below the cap, never a flat clamp
        bool ident = true, mono = true; float prev = -1;
        for (float g = 0; g <= 16; g += .05f) { float h = LyricGlowEval.HdrGain(g); if (g <= LyricVisualParams.HdrKnee && Math.Abs(h - g) > 1e-6f) ident = false; if (h < prev - 1e-6f || h > LyricVisualParams.HdrCap) mono = false; prev = h; }
        T.Ok(ident && mono, "hdr: gains up to the knee pass through, above it a monotonic shoulder below the cap");
        T.Ok(Math.Abs(LyricGlowEval.HdrGain(4.001f) - LyricGlowEval.HdrGain(3.999f)) < .01f && LyricGlowEval.HdrGain(12) > LyricGlowEval.HdrGain(8) && LyricGlowEval.HdrGain(8) > LyricGlowEval.HdrGain(5), "hdr: continuous at the knee, strong values stay distinguishable (no hard clamp)");
        T.Ok(Near(LyricGlowEval.WhiteLevel(1), 1) && LyricGlowEval.WhiteLevel(3) < 3 && LyricGlowEval.WhiteLevel(3) > 1, "hdr: white core level is 1 at unit gain and takes only part of extra energy");
        // a coloured glyph keeps its hue at high gain with coreWhite (the colour channels carry the full gain)
        var v = new LyricGpuVisual { coreWhite = .4f }; var c = new Color(.3f, .5f, 1, 1);
        var low = LyricGlowEval.Compose(v, c, new LyricGlowState { coreGain = 1 }, 1, 0, 0, 0);
        var hi = LyricGlowEval.Compose(v, c, new LyricGlowState { coreGain = 3 }, 1, 0, 0, 0);
        T.Ok(Near(low.r, .4f * 1 + .6f * .3f) && hi.b > hi.r * 1.2f && hi.b > 1, "hdr: unit gain unchanged by the polish; at gain 3 the glyph is HDR but still blue, not white");
        // far cloud: legacy by default, explicit values override, packed with the padding
        var legacyLine = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Glow, glow = 1, haloWidth = .3f };
        var perf = Perf(NewSong("Hi"));
        var gl = Build(perf, Settings(legacyLine)).glyphs[0];
        T.Ok(gl.visual.farLegacy && Near(gl.visual.farCloud, LyricVisualParams.FarMass) && legacyLine.farCloud == LyricVisualParams.FarCloudLegacy, "far cloud: an existing / default line keeps the legacy strength");
        var fresh = LyricVisualSettings.NewLine(0, 2);
        T.Ok(fresh.farCloud == LyricVisualParams.NewFarCloud && LyricVisualParams.NewFarCloud == 0 && fresh.IsDefault, "far cloud: a line created by the editor starts with the cloud off (and is still a no-op line)");
        var off = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Glow, glow = 1, haloWidth = .3f, farCloud = 0 };
        var go = Build(perf, Settings(off)).glyphs[0];
        T.Ok(!go.visual.farLegacy && go.visual.farCloud == 0, "far cloud: explicit 0 turns it off");
        var withCloud = LyricGlowEval.Compose(go.visual, c, new LyricGlowState { glow = 1, coreGain = 1 }, 0, 0, 1, 0);
        var legacyCloud = LyricGlowEval.Compose(gl.visual, c, new LyricGlowState { glow = 1, coreGain = 1 }, 0, 0, 1, 0);
        T.Ok(withCloud.a == 0 && legacyCloud.a > 0, "far cloud: off = no light away from the strokes; legacy keeps the cloud");
        // packing: round trip, legacy code, tolerance against a slightly low interpolated value, D3B-2 data (w = padding) reads as legacy
        bool round = true;
        foreach (float pad in new[] { 0f, .12f, .25f, .5f, .99f })
            foreach (var f in new[] { -1f, 0f, .12f, .35f, 1f })
            {
                var vv = new LyricGpuVisual { farLegacy = f < 0, farCloud = f < 0 ? LyricVisualParams.FarMass : f };
                float w = LyricGlowEval.PackPadFar(pad, vv), up, uf; LyricGlowEval.UnpackPadFar(w, out up, out uf);
                float w2 = w - 1e-4f; float up2, uf2; LyricGlowEval.UnpackPadFar(w2, out up2, out uf2);
                if (Math.Abs(up - pad) > 1e-4f || Math.Abs(uf - vv.farCloud) > 1e-4f || Math.Abs(uf2 - vv.farCloud) > 1e-4f) round = false;
            }
        T.Ok(round, "far cloud: padding + far code round-trip (also when the GPU interpolates the value a hair low)");
        float oldPad, oldFar; LyricGlowEval.UnpackPadFar(.5f * .99f, out oldPad, out oldFar);
        T.Ok(Near(oldPad, .5f, 1e-4f) && Near(oldFar, LyricVisualParams.FarMass), "far cloud: D3B-2 baked data (word = padding only) still reads as the legacy cloud");
        var bad = new LyricLineVisual { trackIndex = 0, lineIndex = 0, farCloud = 2 }; var bad2 = new LyricLineVisual { trackIndex = 0, lineIndex = 0, farCloud = -.5f }; var bad3 = new LyricLineVisual { trackIndex = 0, lineIndex = 0, farCloud = float.NaN };
        T.Ok(Rejects(bad) && Rejects(bad2) && Rejects(bad3) && Settings(new LyricLineVisual { trackIndex = 0, lineIndex = 0, farCloud = -1 }).Validate().Count == 0 && Settings(new LyricLineVisual { trackIndex = 0, lineIndex = 0, farCloud = 1 }).Validate().Count == 0, "far cloud: -1 (legacy) and 0..1 accepted, everything else rejected");
        // dissolve: halo and sparkles follow the melting body and are exactly 0 at the end
        var d = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Glow, glow = 1, haloWidth = .2f, sparkle = .5f, dissolve = 1 };
        var gd = One(d, 1.6f); var gn = One(new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Glow, glow = 1, haloWidth = .2f, sparkle = .5f }, 1.6f);
        float t0 = gd.end - .5f, tm = gd.end + .8f, te = gd.end + 1.6f;
        T.Ok(LyricGlowEval.DissolveFollow(gd, t0) == 1 && LyricGlowEval.DissolveFollow(gd, te) == 0 && LyricGlowEval.DissolveFollow(gn, tm) == 1, "dissolve sync: factor 1 while alive and without dissolve, 0 when gone");
        bool monoF = true; float pf = 2; for (float tt = gd.end; tt <= te; tt += .02f) { float f = LyricGlowEval.DissolveFollow(gd, tt); if (f > pf + 1e-6f) monoF = false; pf = f; }
        T.Ok(monoF, "dissolve sync: monotonic fall during the melt");
        var ev = LyricGlowEval.Envelope(gd, tm); var en = LyricGlowEval.Envelope(gn, gn.end + .8f);
        T.Ok(Near(ev.glow, en.glow * LyricGlowEval.DissolveFollow(gd, tm), 1e-3f) && ev.glow < en.glow * .5f + 1e-3f || ev.glow < en.glow, "dissolve sync: the halo is weaker than a plain exit once the body is half gone");
        T.Ok(LyricGlowEval.Envelope(gd, te - .001f).glow < LyricGlowEval.Envelope(gd, tm).glow * .05f && LyricGlowEval.Envelope(gd, te).glow == 0 && LyricGlowEval.SparkleAmp(gd, te) == 0 && LyricGlowEval.SparkleAmp(gd, te + 9) == 0, "dissolve sync: halo and sparkle are gone with the body (no bubble left)");
        T.Ok(LyricGlowEval.Envelope(gd, gd.start + 1.5f).glow == LyricGlowEval.Envelope(gn, gn.start + 1.5f).glow, "dissolve sync: no change while the glyph is alive; plain exits (no dissolve) are untouched");
        float a1 = LyricGlowEval.Envelope(gd, tm).glow; LyricGlowEval.Envelope(gd, te); T.Ok(a1 == LyricGlowEval.Envelope(gd, tm).glow, "dissolve sync: deterministic in the song time");
        // sparkle: gather near the strokes, outline-only lines keep them close
        T.Ok(Near(LyricGlowEval.SparkleWeight(.8f, 1), .8f) && Near(LyricGlowEval.SparkleWeight(.8f, 0), .8f * LyricVisualParams.SparkleFarWeight) && LyricGlowEval.SparkleWeight(0, 1) == 0, "sparkle weight: full next to the strokes, reduced far away, 0 outside the region");
        var giant = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Outline, outlineWidth = .012f, sparkle = .3f, sparkleReach = .8f };
        var gg = Build(perf, Settings(giant)).glyphs[0];
        T.Ok(gg.visual.sparkleReach <= LyricVisualParams.OutlineSparkleReach + 1e-6f && gg.pad <= LyricVisualParams.OutlineSparkleReach + 1e-6f, "sparkle: an Outline-only line keeps its sparkles within a short reach (giant background words)");
        giant.style = LyricGlyphStyle.OutlineGlow; giant.glow = 1; giant.haloWidth = .1f;
        T.Ok(Build(perf, Settings(giant)).glyphs[0].visual.sparkleReach == .8f, "sparkle: glow styles keep the requested reach");
        // compat: legacy 12 / 18 / 20 widths, default entries
        T.Ok(Dump(Build(perf, null)) == Dump(Build(perf, Settings(new LyricLineVisual { trackIndex = 0, lineIndex = 0 }))) && Build(perf, null).groups[0].TexelsPerGlyph == 12, "polish compat: default entries still byte-identical to the legacy output (12 wide)");
        T.Ok(Build(perf, Settings(legacyLine)).groups[0].TexelsPerGlyph == 18 && Build(perf, Settings(d)).groups[0].TexelsPerGlyph == 20, "polish compat: 18 wide for glow, 20 wide for sparkle / dissolve / mist");
        // shader text: constants and structure
        string path = "../../packages/com.menoustore.lyricparticlelive/Shaders/GpuLyric.shader";
        if (!File.Exists(path)) { T.Ok(false, "polish shader: file exists"); return; }
        string sh = File.ReadAllText(path); var inv = System.Globalization.CultureInfo.InvariantCulture;
        T.Ok(sh.Contains("HDR_KNEE = " + LyricVisualParams.HdrKnee.ToString("0", inv)) && sh.Contains("HDR_CAP = " + LyricVisualParams.HdrCap.ToString("0", inv)) && sh.Contains("WHITE_HDR = " + LyricVisualParams.WhiteHdr.ToString(".##", inv)) && sh.Contains("FLASH_CORE = " + LyricVisualParams.FlashCore.ToString(".##", inv))
            && sh.Contains("SPARKLE_GAIN = " + LyricVisualParams.SparkleGain.ToString("0.0", inv)) && sh.Contains("SPARK_TINT = " + LyricVisualParams.SparkleTint.ToString(".##", inv)) && sh.Contains("SPARK_FAR = " + LyricVisualParams.SparkleFarWeight.ToString(".##", inv)) && sh.Contains("PROX_RADIUS = " + LyricVisualParams.ProximityRadius.ToString(".##", inv)) && sh.Contains("FAR_MASS = " + LyricVisualParams.FarMass.ToString(".##", inv)), "polish shader: constants equal LyricVisualParams");
        T.Ok(sh.Contains("HDR_KNEE + room * (1 - exp(-(g - HDR_KNEE) / room))") && sh.Contains("1 + (gain - 1) * WHITE_HDR") && sh.Contains("g0.y + flash * FLASH_CORE"), "polish shader: HDR shoulder / white level / flash core = the CPU twins");
        T.Ok(sh.Contains("pow(1 - dissolveT, 1.5)") && sh.Contains("glow.x *= follow") && sh.Contains("d0.x * glow.z * follow"), "polish shader: halo and sparkle follow the melting body");
        T.Ok(sh.Contains("float pk = i.glow1.w - 1 + .005") && sh.Contains("farCode < 1 ? FAR_MASS : (farCode - 1) / 100") && sh.Contains("(pk - .005 - farCode) / .99"), "polish shader: far cloud code / padding decode = LyricGlowEval.UnpackPadFar");
        T.Ok(sh.Contains("region * (SPARK_FAR + (1 - SPARK_FAR) * prox)") && sh.Contains("SPARKLE_GAIN") && sh.Contains("SPARK_TINT"), "polish shader: sparkle weight / gain / tint");
        T.Ok(Math.Abs(LyricVisualParams.WhiteHdr) > 0 && sh.Count(ch => ch == '{') == sh.Count(ch => ch == '}'), "polish shader: balanced braces");
    }

    // ---- D3B-3 HDR state boosts / state dust ----
    static LyricLineVisual Boost(int line = 0) { return new LyricLineVisual { trackIndex = 0, lineIndex = line, style = LyricGlyphStyle.Glow, glow = 1, haloWidth = .2f, core = 1.5f, arriveBoost = 2, burstBoost = 3, exitBoost = 2.5f, stateDust = .5f, burstAt = .5f, burstSeconds = .9f }; }

    static void BoostTests()
    {
        var perf = Perf(NewSong("Hello", "World"));
        var l = Boost(0); l.chars.Add(new LyricCharVisual { index = 1, coreBoost = 2, boostMultiplier = 2 });
        var r = Build(perf, Settings(l, Glow(1, 1)));
        var grp = r.groups[0]; int stride = grp.TexelsPerGlyph * 4; var t = grp.texels;
        var a = r.glyphs.First(x => x.line == 0 && x.character == 0); var b = r.glyphs.First(x => x.line == 0 && x.character == 1); var other = r.glyphs.First(x => x.line == 1);
        T.Ok(grp.TexelsPerGlyph == LyricGpuFormat.TexelsPerGlyphBoost && LyricGpuFormat.TexelsPerGlyphBoost == 21 && grp.HasBoost && t.Length == r.glyphs.Count * 21 * 4, "boost data: 21 texel wide only because a glyph uses D3B-3 state boosts");
        int oa = a.idInGroup * stride + 80, ob = b.idInGroup * stride + 80, oo = other.idInGroup * stride + 80;
        T.Ok(Near(t[oa], 2) && Near(t[oa + 1], 3) && Near(t[oa + 2], 2.5f) && Near(t[oa + 3], .5f), "boost data: texel 20 = arrive, burst, exit boost, state dust");
        T.Ok(Near(t[ob], 4) && Near(t[ob + 1], 6) && Near(t[ob + 2], 5) && Near(t[ob + 3], .5f), "boost data: per-character multiplier scales the three boosts (not the dust)");
        T.Ok(t[oo] == 0 && t[oo + 1] == 0 && t[oo + 2] == 0 && t[oo + 3] == 0, "boost data: glyphs without boosts get zeros");
        T.Ok(Near(a.visual.core, 1.5f) && Near(b.visual.core, 3.5f), "boost data: per-character Core boost adds to the line's Core Intensity");
        T.Ok(Near(a.pad, a.visual.sparkleReach) && a.pad > 0, "boost data: state dust gets room in the quad (sparkle reach)");
        // widths of the other states are unchanged
        var perLine = Build(perf, Settings(Boost(0), Dust(1)), null, LyricGpuGrouping.PerLine);
        T.Ok(perLine.groups[0].TexelsPerGlyph == 21 && perLine.groups[1].TexelsPerGlyph == 20, "boost data: only the boosted group pays for 21 texels (sparkle group stays 20)");
        var coreOnly = Glow(0, 1); coreOnly.chars.Add(new LyricCharVisual { index = 0, coreBoost = 3 });
        var co = Build(perf, Settings(coreOnly));
        T.Ok(co.groups[0].TexelsPerGlyph == 18 && Near(co.glyphs[0].visual.core, 4), "boost data: a static Core boost needs no extra data (18 wide)");
        T.Ok(Dump(Build(perf, null)) == Dump(Build(perf, Settings(new LyricLineVisual { trackIndex = 0, lineIndex = 0 }))) && new LyricLineVisual().IsDefault && !new LyricLineVisual { arriveBoost = 1 }.IsDefault && !new LyricLineVisual { stateDust = .1f }.IsDefault && !new LyricLineVisual { burstAt = .5f }.IsDefault, "boost compat: default entries are no-ops, any D3B-3 value is not");
        // per-line burst window: only that line, inside its life
        var burstG = r.glyphs.Where(x => x.line == 0).ToList(); var noBurst = r.glyphs.Where(x => x.line == 1).ToList();
        T.Ok(burstG.All(g => g.rebuildSeconds > 0 && g.rebuildStart >= g.start + Math.Min(g.enter, g.end - g.start) - 1e-5f && g.rebuildStart + g.rebuildSeconds <= g.end + 1e-4f) && noBurst.All(g => g.rebuildSeconds == 0), "boost burst: a line's own burst window lies inside its life; other lines keep none");
        // energy
        var g0 = One(Boost(0), 1.6f);
        float t0 = g0.start, tA = g0.start + g0.enter, bs = g0.rebuildStart, bd = g0.rebuildSeconds;
        Func<float, float> E = time => LyricGlowEval.Envelope(g0, time).emit / g0.color.a;   // emitted state energy, per unit of colour alpha
        float arrivePeak = 0; for (float tt = t0; tt <= tA; tt += .01f) arrivePeak = Math.Max(arrivePeak, E(tt));
        T.Ok(E(t0) == 0 && arrivePeak > g0.visual.arriveBoost * .6f && arrivePeak <= g0.visual.arriveBoost + 1e-4f && E(tA + .01f) < .02f && E(t0 + g0.enter * .3f) > g0.visual.arriveBoost * .4f, "boost energy: arrive energy rises at once as the glyph appears, stays strong while it gathers (>40% a third of the way in) and is gone once assembled");
        float mid = (tA + bs - LyricVisualParams.BurstCharge) / 2;
        T.Ok(Math.Abs(E(mid)) < 1e-4f && E(bs - LyricVisualParams.BurstCharge / 2) > 0 && E(bs - .01f) > E(bs - LyricVisualParams.BurstCharge / 2), "boost energy: charging before the burst (zero before the charge window, rising into it)");
        T.Ok(Near(E(bs), g0.visual.burstBoost, 1e-3f) && E(bs + bd / 2) < E(bs) && E(bs + bd / 2) > E(bs) * .3f && Math.Abs(E(bs + bd)) < 1e-4f, "boost energy: peak at the burst, decaying to 0 by its end");
        float ex0 = g0.end, exN = g0.end + g0.scatterTime;
        bool exitOk = Math.Abs(E(ex0)) < 1e-4f && Math.Abs(E(exN)) < 1e-3f; float peak = 0; for (float tt = ex0; tt <= exN; tt += .01f) peak = Math.Max(peak, E(tt));
        T.Ok(exitOk && peak > g0.visual.exitBoost * .5f && peak <= g0.visual.exitBoost + 1e-4f && LyricGlowEval.ExitEnergy(1) == 0, "boost energy: exit boost ramps up as the scatter starts and decays to exactly 0 at its end (no left-over light)");
        bool allNonNeg = true; for (float tt = 0; tt < exN + 1; tt += .02f) if (E(tt) < -1e-5f) allNonNeg = false;
        T.Ok(allNonNeg && LyricGlowEval.Envelope(g0, 5).coreGain == LyricGlowEval.Envelope(g0, 5).coreGain && E(bs + .2f) == E(bs + .2f), "boost energy: never negative, deterministic in the song time");
        // no boost -> exactly the D3B-2.1 gain
        var plain = One(Glow(0, 1)); T.Ok(LyricGlowEval.StateEnergy(plain, plain.start + 1, 1) == 0 && Near(LyricGlowEval.Envelope(plain, plain.start + .2f).coreGain, plain.visual.core + LyricGlowEval.Envelope(plain, plain.start + .2f).flash * LyricVisualParams.FlashCore), "boost energy: without boosts the gain is the D3B-2.1 gain");
        // coexistence with the flash and the dissolve
        var d = Boost(0); d.dissolve = 1; var gd = One(d, 1.6f);
        T.Ok(LyricGlowEval.Envelope(gd, gd.end + .3f).emit > gd.visual.exitBoost * .5f && LyricGlowEval.Envelope(gd, gd.end + 1.6f).glow == 0 && LyricGlowEval.Envelope(gd, gd.end + 1.6f).emit == 0, "boost energy: the melt keeps its HDR boost while the halo follows the body to 0");
        // motion dust helpers
        T.Ok(LyricGlowEval.StateDustAmp(0) == 0 && LyricGlowEval.StateDustAmp(1) == 0 && Near(LyricGlowEval.StateDustAmp(.5f), 1) && Near(LyricGlowEval.InflowScale(0), 1) && Near(LyricGlowEval.InflowScale(1), .45f) && Near(LyricGlowEval.OutflowScale(1), .5f), "boost dust: amplitude peaks mid-way and vanishes at both ends; the field flows in / out");
        // the dust field moves: a star seen at some radius while arriving is further out earlier
        float px = 0, py = 0; bool found = false;
        for (int i = 0; i < 300 && !found; i++) for (int j = 0; j < 300 && !found; j++) { float x = (i / 300f - .5f) * 1.2f, y = (j / 300f - .5f) * 1.2f; if (LyricGlowEval.Sparkle(x, y, 0, 2, 1, .02f, 0, 0) > .8f) { px = x; py = y; found = true; } }
        float sx = px / LyricGlowEval.InflowScale(1f), sy = py / LyricGlowEval.InflowScale(1f);
        T.Ok(found && Math.Abs(LyricGlowEval.Sparkle(sx * LyricGlowEval.InflowScale(1f), sy * LyricGlowEval.InflowScale(1f), 0, 2, 1, .02f, 0, 0)) > .8f && Math.Sqrt(sx * sx + sy * sy) >= Math.Sqrt(px * px + py * py) - 1e-6f, "boost dust: at the start of the arrival the same stars lie further from the glyph (they flow inwards)");
        // validation
        var bad = new Action<LyricLineVisual>[] { x => x.arriveBoost = -1, x => x.arriveBoost = 9, x => x.burstBoost = float.NaN, x => x.exitBoost = 99, x => x.stateDust = 2, x => x.stateDust = -.1f, x => x.burstAt = 2, x => x.burstAt = -.5f, x => x.burstSeconds = 0, x => x.chars.Add(new LyricCharVisual { index = 0, coreBoost = -1 }), x => x.chars.Add(new LyricCharVisual { index = 0, coreBoost = 9 }), x => x.chars.Add(new LyricCharVisual { index = 0, boostMultiplier = 9 }), x => x.chars.Add(new LyricCharVisual { index = 0, boostMultiplier = float.NaN }) };
        int rej = 0; foreach (var m in bad) { var x = Boost(); m(x); if (Rejects(x)) rej++; }
        var edge = Boost(); edge.arriveBoost = 8; edge.burstBoost = 8; edge.exitBoost = 8; edge.stateDust = 1; edge.burstAt = 0; edge.chars.Add(new LyricCharVisual { index = 0, coreBoost = 8, boostMultiplier = 8 });
        T.Ok(rej == bad.Length && Settings(edge).Validate().Count == 0 && !Throws(() => Build(Perf(NewSong("Hi")), Settings(edge))), "boost validation: out-of-range / NaN rejected (" + rej + "/" + bad.Length + "), boundary values accepted");
        // sparkle tuning for Bloom
        T.Ok(LyricVisualParams.SparkleGain > 1.5f && LyricVisualParams.SparkleFarWeight <= .25f, "boost sparkle: stars are HDR (> 1) and gather close to the strokes");
        // D3A coexistence
        var layout = Typo(new LyricLineLayout { trackIndex = 0, lineIndex = 0, preset = LyricLayoutPreset.Diagonal, emphasis = new List<LyricCharEmphasis> { new LyricCharEmphasis { index = 1, scale = 1.6f } } });
        var pl = Build(perf, null, layout); var bo = Build(perf, Settings(Boost(0)), layout);
        bool same = pl.glyphs.Count == bo.glyphs.Count; for (int i = 0; i < pl.glyphs.Count && same; i++) { var p0 = pl.glyphs[i]; var q0 = bo.glyphs[i]; same = p0.rest.x == q0.rest.x && p0.rest.y == q0.rest.y && p0.scale.x == q0.scale.x && p0.start == q0.start && p0.end == q0.end; }
        T.Ok(same && bo.groups.Count == 1, "boost + layout: placement, size and timing unchanged, 1 Renderer / 1 Material");
    }

    static void HdrDemoTests()
    {
        LyricPerformance perf; LyricSong song; LyricTypographySettings typo;
        var settings = LyricHdrDemoData.Create("Yu Gothic", out perf, out song, out typo);
        T.Ok(settings.Validate().Count == 0 && typo.Validate().Count == 0 && LyricHdrDemoData.Scenes.Length == 6, "hdr demo: 6 scenes, settings valid");
        var r = LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(perf), new Fake(), new LyricGpuBuildOptions { visual = settings, typography = typo });
        var line = new Func<int, List<LyricGpuGlyph>>(i => r.glyphs.Where(g => g.line == i).OrderBy(g => g.character).ToList());
        T.Ok(r.groups.Count == 1 && r.groups[0].TexelsPerGlyph == 21, "hdr demo: 1 Renderer / 1 Material, 21 texel data texture");
        var s1 = line(0); float soft = s1.First(g => g.character == 0).visual.core, bright = s1.First(g => g.character == 6).visual.core, shine = s1.First(g => g.character == 13).visual.core;
        T.Ok(soft < bright && bright < shine && shine - soft > 2, "hdr demo: scene 1 three HDR levels (" + soft.ToString("0.0") + " < " + bright.ToString("0.0") + " < " + shine.ToString("0.0") + ")");
        T.Ok(line(1).All(g => g.visual.arriveBoost > 0 && g.visual.flash > 0 && g.assembleOnEnter) && line(2).All(g => g.visual.burstBoost > 0 && g.rebuildSeconds > 0) && line(1).All(g => g.rebuildSeconds == 0), "hdr demo: scene 2 gathers and flashes, scene 3 bursts (only that line)");
        T.Ok(line(3).All(g => g.visual.exitBoost > 0 && !g.visual.HasDissolve) && line(4).All(g => g.visual.HasDissolve && g.visual.exitBoost > 0), "hdr demo: scene 4 scatters with a boost, scene 5 melts with a boost");
        var s6 = line(5); var emph = s6.First(g => g.character == 7); var norm = s6.First(g => g.character == 0);
        T.Ok(emph.visual.core > norm.visual.core && emph.visual.exitBoost > norm.visual.exitBoost * 1.5f && emph.scale.x > norm.scale.x, "hdr demo: scene 6 the emphasised word is larger, brighter and gets a bigger boost");
        T.Ok(r.glyphs.All(g => g.visual.farCloud == 0 && !g.visual.farLegacy && g.visual.mist == 0), "hdr demo: Bloom-first lines (no far cloud, no mist)");
        T.Ok(Dump(r) == Dump(LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(perf), new Fake(), new LyricGpuBuildOptions { visual = settings, typography = typo })), "hdr demo: deterministic");
    }

    static void BoostShaderTextTests()
    {
        string path = "../../packages/com.menoustore.lyricparticlelive/Shaders/GpuLyric.shader";
        if (!File.Exists(path)) { T.Ok(false, "boost shader: file exists"); return; }
        string sh = File.ReadAllText(path); var inv = System.Globalization.CultureInfo.InvariantCulture;
        T.Ok(sh.Contains("_GlyphData_TexelSize.z > 20.5") && sh.Contains("BURST_CHARGE = " + LyricVisualParams.BurstCharge.ToString(".##", inv)) && LyricGpuFormat.TexelsPerGlyphBoost == 21, "boost shader: width of the data texture switches the boost data on; BURST_CHARGE = LyricVisualParams");
        T.Ok(sh.Contains("burstE = time < t11.x ? c * c : pow(d, 1.5)") && sh.Contains("(time - (t11.x - BURST_CHARGE)) / BURST_CHARGE") && sh.Contains("1 - saturate((time - t11.x) / t11.y)") && sh.Contains("pow(max(1 - intro, 0), .6) * smoothstep(0, .15, intro)") && sh.Contains("b0.x * arrive + b0.y * burstE + b0.z * pow(max(exitD, 0), 1.2) * saturate(scatterExit * 6)"), "boost shader: arrive / burst / exit energy = LyricGlowEval.StateEnergy");
        T.Ok(sh.Contains("energy * live * alphaBase") && sh.Contains("lerp(i.color.rgb, float3(1, 1, 1), EMIT_WHITE) * (HdrGain(i.dust2.w) * fillCover)") && sh.Contains("EMIT_FADE = " + LyricVisualParams.EmitFadeStart.ToString(".##", inv)) && sh.Contains("EMIT_WHITE = " + LyricVisualParams.EmitWhite.ToString(".##", inv)) && sh.Contains("STATE_SIZE = " + LyricVisualParams.StateDustMinSize.ToString(".###", inv)), "boost shader: the state energy is emitted additively from the glyph coverage (not dimmed by the exit alpha), constants = LyricVisualParams");
        T.Ok(sh.Contains("pe * (1 - ar * .55)") && sh.Contains("pe * (1 - bu * .5)") && sh.Contains("pe * (1 - ex * .5)") && sh.Contains("4 * ar * (1 - ar)") && sh.Contains("4 * ex * (1 - ex)") && sh.Contains("i.dust1.x <= 0"), "boost shader: state dust flows in on arrival, out on burst / exit (not doubled on a dissolving glyph)");
        int interpolators = System.Text.RegularExpressions.Regex.Matches(sh.Substring(sh.IndexOf("struct v2f"), sh.IndexOf("UNITY_VERTEX_OUTPUT_STEREO") - sh.IndexOf("struct v2f")), "TEXCOORD\\d").Count;
        T.Ok(interpolators == 10 && sh.Contains("o.dust2 = float4(1 - intro, burst, b0.w, glow.w)"), "boost shader: " + interpolators + " texcoord interpolators (shader model 3.0 allows 10)");
    }

    // ---- D3B-3.1 strong HDR: emitted state energy ----
    static void StrongHdrTests()
    {
        var v = new LyricGpuVisual { style = 1 }; var c = new Color(.4f, .6f, 1, 1);
        // the emission is independent of the body alpha: a glyph that is almost faded out still flashes
        var faint = new Color(.4f, .6f, 1, .02f);
        var lit = LyricGlowEval.Compose(v, faint, new LyricGlowState { coreGain = 1, emit = 4 }, 1, 0, 0, 0);
        var dark = LyricGlowEval.Compose(v, faint, new LyricGlowState { coreGain = 1, emit = 0 }, 1, 0, 0, 0);
        T.Ok(lit.r > 1.5f && lit.r > dark.r * 50 && lit.a <= 1 && dark.r < .05f, "strong hdr: emitted energy lights a nearly transparent glyph (a body gain would be dimmed to nothing)");
        T.Ok(LyricGlowEval.Compose(v, c, new LyricGlowState { coreGain = 1, emit = 4 }, 0, 0, 0, 0).a == 0, "strong hdr: nothing is emitted where there is no glyph (no black quad, no glow plate)");
        var tint = LyricGlowEval.Compose(v, c, new LyricGlowState { coreGain = 1, emit = 3 }, 1, 0, 0, 0);
        T.Ok(tint.b > tint.r && tint.r > c.r * 3 * .99f - 1 && tint.b > 2.5f, "strong hdr: emission keeps the glyph's hue (tinted only partly towards white) and exceeds the Bloom threshold many times over");
        // outline-only: emitted from the visible fill only
        var ov = new LyricGpuVisual { style = 2, outlineWidth = .02f, fillOpacity = 0, outlineColor = new Color(0, 1, 0, 1) };
        var ob = LyricGlowEval.Compose(ov, c, new LyricGlowState { coreGain = 1, emit = 3 }, 1, 0, 0, 1); var oi = LyricGlowEval.Compose(ov, c, new LyricGlowState { coreGain = 1, emit = 3 }, 1, 0, 0, 0);
        T.Ok(ob.r > 1 && oi.r == 0 && oi.a == 0, "strong hdr: an outline-only line emits from the outline band, not from the empty fill");
        // the emission is not dimmed by the exit: with the exit alpha at 10% the emitted light is still near its peak
        var g = One(Boost(0), 1.6f); float tt = g.end + g.scatterTime * .3f;
        var pose = LyricGpuEval.Evaluate(g, tt); float alpha = LyricGpuEval.Alpha(g, pose);
        T.Ok(alpha < g.color.a * .8f && LyricGlowEval.Envelope(g, tt).emit > g.visual.exitBoost * g.color.a * .5f, "strong hdr: during the exit the body fades but the emitted light stays strong");
        T.Ok(Near(LyricGlowEval.EmitFade(0), 1) && Near(LyricGlowEval.EmitFade(LyricVisualParams.EmitFadeStart), 1) && LyricGlowEval.EmitFade(1) == 0 && LyricGlowEval.EmitFade(.8f) > 0 && LyricGlowEval.EmitFade(.8f) < 1, "strong hdr: the emission holds until late in the exit, then fades to exactly 0");
        // no pop at the start of the arrival, no leftover after the exit
        T.Ok(LyricGlowEval.ArriveEnergy(0) == 0 && LyricGlowEval.ArriveEnergy(.08f) > 0 && LyricGlowEval.ArriveEnergy(1) == 0 && LyricGlowEval.ArriveEnergy(.3f) > LyricGlowEval.ArriveEnergy(.7f), "strong hdr: arrival energy eases in, then falls as the glyph assembles");
        T.Ok(LyricGlowEval.Envelope(g, g.end + g.scatterTime).emit == 0 && LyricGlowEval.Envelope(g, g.end + g.scatterTime + 5).emit == 0, "strong hdr: nothing is emitted once the glyph is gone");
        // hidden rule includes the emission
        bool hiddenWhileLit = false; for (float t2 = g.start; t2 < g.end + g.scatterTime; t2 += .02f) if (LyricGlowEval.Envelope(g, t2).emit > .001f && LyricGlowEval.Hidden(g, LyricGpuEval.Evaluate(g, t2), t2)) hiddenWhileLit = true;
        T.Ok(!hiddenWhileLit, "strong hdr: a glyph is never culled while it emits");
        // levels: HDR range and sparkle strength are large enough for the reference Bloom (Threshold 1, Soft Knee 0.5)
        T.Ok(LyricVisualParams.HdrKnee >= 6 && LyricVisualParams.HdrCap >= 10 && LyricVisualParams.SparkleGain >= 2.5f && LyricVisualParams.StateDustMinSize >= .03f && LyricVisualParams.FlashCore >= .9f, "strong hdr: shoulder starts at 6 (cap 10), sparkles and state dust are well above the Bloom threshold");
        bool distinct = LyricGlowEval.HdrGain(4) < LyricGlowEval.HdrGain(6) && LyricGlowEval.HdrGain(6) < LyricGlowEval.HdrGain(8) && LyricGlowEval.HdrGain(8) < LyricGlowEval.HdrGain(12);
        T.Ok(distinct && LyricGlowEval.HdrGain(8) - LyricGlowEval.HdrGain(6) > 1, "strong hdr: levels 4 / 6 / 8 / 12 stay clearly different after the shoulder");
        // demo values
        LyricPerformance perf; LyricSong song; LyricTypographySettings typo;
        var settings = LyricHdrDemoData.Create("Yu Gothic", out perf, out song, out typo);
        var r = LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(perf), new Fake(), new LyricGpuBuildOptions { visual = settings, typography = typo });
        T.Ok(r.glyphs.Where(x => x.line >= 1 && x.line <= 4).All(x => x.visual.core >= 2 && Math.Max(x.visual.arriveBoost, Math.Max(x.visual.burstBoost, x.visual.exitBoost)) >= 4), "strong hdr: the HDR demo lines start at core >= 2 with boosts of 4 or more");
    }

    // ---- D3B-3.2 HDR Aura / Rim (the shader block was verified in the local Unity; these are the CPU twin and source checks) ----
    static void RimTests()
    {
        var v = new LyricGpuVisual { style = 1, glow = 1, haloWidth = .2f, core = 1 };
        // energy
        T.Ok(LyricGlowEval.RimIn(v, new LyricGlowState { glow = 1, coreGain = 1 }, 0) == 0, "rim: a plain glyph (core 1, no state energy) has no rim");
        T.Ok(Near(LyricGlowEval.RimIn(v, new LyricGlowState { glow = 1, coreGain = 1, emit = 2 }, 0), 2 * LyricVisualParams.RimState), "rim: emitted state energy x RimState");
        float g3 = LyricGlowEval.HdrGain(3);
        T.Ok(Near(LyricGlowEval.RimIn(v, new LyricGlowState { glow = 1, coreGain = 3 }, 0), (g3 - 1) * LyricVisualParams.RimStatic) && Near(LyricGlowEval.RimIn(v, new LyricGlowState { glow = .5f, coreGain = 3 }, 0), (g3 - 1) * LyricVisualParams.RimStatic * .5f), "rim: the static part is (HDR core gain - 1) x RimStatic x glow strength (per-character core differences)");
        T.Ok(LyricGlowEval.RimIn(v, new LyricGlowState { glow = 0, coreGain = 5 }, 0) == 0 && LyricGlowEval.RimIn(new LyricGpuVisual { glow = 1, haloWidth = 0, core = 5 }, new LyricGlowState { glow = 1, coreGain = 5 }, 0) == 0, "rim: no static rim without a halo (glow off / halo width 0)");
        // dissolve fade: exactly 0 early, monotonic
        var dv = new LyricGpuVisual { style = 1, glow = 1, haloWidth = .2f, dissolve = 1 };
        var st = new LyricGlowState { glow = 1, coreGain = 1, emit = 2 };
        float full = LyricGlowEval.RimIn(dv, st, 0); bool monoD = true; float prev = 9;
        for (float d = 0; d <= 1.0001f; d += .02f) { float r = LyricGlowEval.RimIn(dv, st, d); if (r > prev + 1e-6f || r < 0) monoD = false; prev = r; }
        T.Ok(Near(full, 2 * LyricVisualParams.RimState) && monoD && LyricGlowEval.RimIn(dv, st, 1f / LyricVisualParams.DissolveRimFade + .001f) == 0 && LyricGlowEval.RimIn(dv, st, 1) == 0 && LyricGlowEval.RimIn(v, st, .8f) == 2 * LyricVisualParams.RimState, "rim: a melting glyph loses the rim early ((1 - 2.2 dT)^2, zero from dT 0.455); without dissolve the progress is ignored");
        // light
        var c = new Color(.4f, .6f, 1, 1);
        T.Ok(LyricGlowEval.RimLight(c, .005f, 1, 0).a == 0 && LyricGlowEval.RimLight(c, .005f, 1, 0).r == 0, "rim: below 0.01 nothing is drawn");
        var soft = LyricGlowEval.RimLight(c, .5f, 1, 0);   // e = 0.5: aura only
        T.Ok(soft.b > 0 && Near(soft.b, .5f * (1 + (1 - 1) * 0)) && soft.a > 0 && soft.a <= LyricVisualParams.HaloAlpha, "rim: weak energy gives the soft aura only (<= RimAura, visible without Bloom)");
        var hot = LyricGlowEval.RimLight(c, 4, 1, 0);
        T.Ok(hot.b > 1.5f && hot.r > c.r && hot.b > hot.r, "rim: strong energy adds a hot HDR edge above the aura, hue kept (RimWhite only tints)");
        T.Ok(LyricGlowEval.RimLight(c, 4, 0, 0).a == 0 && LyricGlowEval.RimLight(c, 4, 0, 0).r == 0 && LyricGlowEval.RimLight(c, 4, 1, 1).r == 0 && LyricGlowEval.RimLight(c, 4, 1, 1).a == 0, "rim: nothing away from the strokes (no plate) and nothing over the strokes");
        bool monoB = true, monoE = true; float pb = -1;
        for (float b = 0; b <= 1.0001f; b += .05f) { float x = LyricGlowEval.RimLight(c, 3, b, 0).b; if (x < pb - 1e-6f) monoB = false; pb = x; }
        float pe = -1; for (float e = 0; e <= 8; e += .25f) { float x = LyricGlowEval.RimLight(c, e, 1, 0).b; if (x < pe - 1e-6f) monoE = false; pe = x; }
        T.Ok(monoB && monoE, "rim: brighter with more blur (closer to the strokes) and with more energy");
        // composition: the old overload is unchanged, the rim adds on top, never into the holes of a melting glyph
        var vis = new LyricGpuVisual { style = 1, glow = 1, haloWidth = .2f, dissolve = 1 };
        var state = new LyricGlowState { glow = 1, coreGain = 1, emit = 3 };
        var oldC = LyricGlowEval.Compose(vis, c, state, 0, 0, 0, 0); var newNo = LyricGlowEval.Compose(vis, c, state, 0, 0, 0, 0, 0, 0, 0);
        T.Ok(oldC.r == newNo.r && oldC.a == newNo.a && oldC.b == newNo.b, "rim compose: without rim blur the result equals the D3B-3.1 composition");
        var withRim = LyricGlowEval.Compose(vis, c, state, 0, 0, 0, 0, 0, .8f, 0);
        T.Ok(withRim.b > oldC.b + .5f && withRim.a > oldC.a, "rim compose: the rim adds light next to the strokes");
        var hole = LyricGlowEval.Compose(vis, c, state, 0, 0, 0, 0, 1, .8f, 0);   // dissolved out (cover 0) but the raw coverage is 1: a hole inside the glyph
        T.Ok(hole.b <= oldC.b + 1e-6f && hole.a <= oldC.a + 1e-6f, "rim compose: the rim never fills the holes of a melting glyph (raw coverage excludes it)");
        var late = LyricGlowEval.Compose(vis, c, state, 0, 0, 0, 0, 0, .8f, .6f);
        T.Ok(late.b <= oldC.b + 1e-6f, "rim compose: late in the melt the rim is gone (no ghost outline)");
        // per-character differences: Soft / Bright / Shine (HDR demo cores 2 / 3.5 / 6) differ clearly in the rim
        var lv = new LyricGpuVisual { style = 1, glow = 1, haloWidth = .15f };
        var vals = new[] { 2f, 3.5f, 6f }.Select(core => LyricGlowEval.RimLight(c, LyricGlowEval.RimIn(lv, new LyricGlowState { glow = 1, coreGain = core }, 0), 1, 0).b).ToArray();
        T.Ok(vals[0] > 0 && vals[1] > vals[0] * 1.25f && vals[2] > vals[1] * 1.25f && vals[2] > vals[0] * 2, "rim: Soft / Bright / Shine give clearly different rim brightness (" + string.Join(" / ", vals.Select(x => x.ToString("0.00")).ToArray()) + ")");
        // gathering / burst / scatter energy gives the rim a strong, short-lived value on the tiles as well (the rim is evaluated per pixel of every tile)
        var g = One(Boost(0), 1.6f);
        float peakArrive = 0, peakExit = 0;
        for (float tt = g.start; tt <= g.start + g.enter; tt += .01f) peakArrive = Math.Max(peakArrive, LyricGlowEval.RimIn(g.visual, LyricGlowEval.Envelope(g, tt), 0));
        for (float tt = g.end; tt <= g.end + g.scatterTime; tt += .01f) peakExit = Math.Max(peakExit, LyricGlowEval.RimIn(g.visual, LyricGlowEval.Envelope(g, tt), 0));
        T.Ok(peakArrive > 3 && peakExit > 3 && LyricGlowEval.RimIn(g.visual, LyricGlowEval.Envelope(g, g.end + g.scatterTime), 0) < .01f, "rim: gathering and scattering give a strong rim that is gone (below the threshold) when the glyph is gone");
        // padding: the rim has room in the quad
        var perf = Perf(NewSong("Hi"));
        var arriveOnly = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Glow, glow = 1, haloWidth = .05f, arriveBoost = 3 };
        var ga = Build(perf, Settings(arriveOnly)).glyphs[0];
        var noHalo = new LyricLineVisual { trackIndex = 0, lineIndex = 0, style = LyricGlyphStyle.Normal, exitBoost = 3 };
        var gh = Build(perf, Settings(noHalo)).glyphs[0];
        var plainGlow = Build(perf, Settings(Glow(0, 1))).glyphs[0];
        var litCore = Glow(0, 1); litCore.core = 2; litCore.haloWidth = .05f; var gc = Build(perf, Settings(litCore)).glyphs[0];
        T.Ok(Near(ga.pad, LyricVisualParams.RimWidth) && Near(gh.pad, LyricVisualParams.RimWidth) && Near(gc.pad, LyricVisualParams.RimWidth) && plainGlow.visual.RimPossible == false, "rim padding: a glyph that can show the rim gets at least RimWidth of quad (a narrow halo or no halo no longer cuts it square)");
        var wide = Glow(0, 1); wide.haloWidth = .4f; wide.core = 3; var gw = Build(perf, Settings(wide)).glyphs[0];
        T.Ok(Near(gw.pad, .4f) && Build(perf, null).glyphs[0].pad == 0, "rim padding: wider halos keep their own padding; legacy glyphs get none");
        // compatibility impact of the static rim on the existing demos (documented, intentional)
        LyricPerformance p1; LyricSong s1; LyricTypographySettings t1;
        var glowDemo = LyricVisualDemoData.Create("Yu Gothic", out p1, out s1, out t1);
        var rg = LyricGpuLayout.Build(LyricPerformanceExportPlan.Create(p1), new Fake(), new LyricGpuBuildOptions { visual = glowDemo, typography = t1 });
        int rimLines = rg.glyphs.Where(x => x.visual.RimPossible).Select(x => x.line).Distinct().Count();
        T.Ok(rg.glyphs.Where(x => x.line == 0).All(x => !x.visual.RimPossible) && rg.glyphs.Where(x => x.line == 1).All(x => x.visual.RimPossible) && rimLines >= 2, "rim compat: in the D3B-1 Glow demo the lit lines with core > 1 or a flash now show a static rim; plain / outline lines do not (" + rimLines + " of 8 scenes)");
        // shader source: constants and arithmetic of the verified block
        string path = "../../packages/com.menoustore.lyricparticlelive/Shaders/GpuLyric.shader";
        if (!File.Exists(path)) { T.Ok(false, "rim shader: file exists"); return; }
        string sh = File.ReadAllText(path); var inv = System.Globalization.CultureInfo.InvariantCulture;
        T.Ok(sh.Contains("RIM_W = " + LyricVisualParams.RimWidth.ToString(".##", inv)) && sh.Contains("RIM_STATE = " + LyricVisualParams.RimState.ToString("0.0", inv)) && sh.Contains("RIM_STATIC = " + LyricVisualParams.RimStatic.ToString("0.0", inv)) && sh.Contains("RIM_AURA = " + LyricVisualParams.RimAura.ToString("0.0", inv)) && sh.Contains("RIM_WHITE = " + LyricVisualParams.RimWhite.ToString(".##", inv)), "rim shader: constants equal LyricVisualParams");
        T.Ok(sh.Contains("i.dust2.w * RIM_STATE + (halo ? max(0, gain - 1) * RIM_STATIC * saturate(i.glow0.x) : 0)") && sh.Contains("rimIn *= pow(saturate(1 - dT * " + LyricVisualParams.DissolveRimFade.ToString("0.0", inv) + "), 2)") && sh.Contains("if (rimIn > .01)"), "rim shader: energy, dissolve fade and threshold = LyricGlowEval.RimIn");
        T.Ok(sh.Contains("NearBlur(i, RIM_W)") && sh.Contains("smoothstep(0, .65, rb)") && sh.Contains("min(e, RIM_AURA) * sh") && sh.Contains("max(0, e - RIM_AURA) * pow(sh, 3)") && sh.Contains("rimLight = sh * (1 - coverRaw)") && sh.Contains("lerp(i.color.rgb, float3(1, 1, 1), RIM_WHITE) * ((aura + hot) * (1 - coverRaw))") && sh.Contains("lightA += rimLight * saturate(rimIn) * HALO_ALPHA"), "rim shader: aura / hot edge / occlusion = LyricGlowEval.RimLight");
        T.Ok(sh.Contains("float coverRaw = cover;") && sh.IndexOf("float coverRaw = cover;") < sh.IndexOf("cover *= alive") && sh.Contains("max(fillCover * saturate(i.dust2.w), rimLight * saturate(rimIn))"), "rim shader: the raw coverage is taken before the dissolve threshold; the clip keeps the rim");
        int interpolators = System.Text.RegularExpressions.Regex.Matches(sh.Substring(sh.IndexOf("struct v2f"), sh.IndexOf("UNITY_VERTEX_OUTPUT_STEREO") - sh.IndexOf("struct v2f")), "TEXCOORD\\d").Count;
        T.Ok(interpolators == 10 && !sh.Contains("FarCloud(i, RIM") && sh.Count(ch => ch == '{') == sh.Count(ch => ch == '}'), "rim shader: still 10 interpolators, no far cloud, balanced braces");
    }

    public static void Run()
    {
        CompatibilityTests();
        ColorTests();
        GlowDataTests();
        PaddingTests();
        EnvelopeTests();
        ComposeTests();
        ValidationTests();
        TypographyCoexistenceTests();
        DemoTests();
        ShaderTextTests();
        FormatTests();
        HaloQualityTests();
        DustDataTests();
        DissolveTests();
        SparkleTests();
        DustValidationTests();
        DustDemoTests();
        DustShaderTextTests();
        BloomPolishTests();
        BoostTests();
        HdrDemoTests();
        BoostShaderTextTests();
        StrongHdrTests();
        RimTests();
    }
}
