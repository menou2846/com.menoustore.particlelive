using System;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // GPU Live Preview (2.1): the AI Director preview drawn with the SAME in-memory build the integrated Prefab is exported from
    // (LyricGpuBuilder + GpuLyric.shader + LyricShowExportPlan.GpuOptions), so Typography, depth, Echo, entrance / exit motion and the
    // shader particles / HDR match the Prefab. Nothing is written: no asset, no scene object. Built once per preview rebuild; each
    // frame only sets _SongTime on the materials (the same single time source the Prefab's AnimationClip drives) and draws the meshes.
    // Not reproduced: Particle Fusion (Particle Systems), Spatial FX and the world's own post-processing.
    public sealed class LyricGpuLivePreview : IDisposable
    {
        LyricGpuBuild build;
        Matrix4x4 root;
        public Vector3 Center { get; private set; }        // lyric centre in live space (the Prefab's anchor)
        public Quaternion Facing { get; private set; }     // the stage rotation: the audience looks along Facing * forward
        public float HalfSize { get; private set; }        // half the size of the lyric area (camera framing)
        public int Glyphs { get; private set; }
        public int EchoGlyphs { get; private set; }

        // performance must keep the real track order (Typography / Echo address tracks by their index in the performance).
        public static LyricGpuLivePreview Create(LyricPerformance performance, LyricTypographySettings typography, LyricVisualSettings visual)
        {
            var options = LyricShowExportPlan.GpuOptions(new ShowExportInput { Performance = performance, Typography = typography, Visual = visual });
            var b = LyricGpuBuilder.Build(performance, options);
            var p = new LyricGpuLivePreview { build = b };
            try
            {
                foreach (var m in b.meshes) m.hideFlags = HideFlags.HideAndDontSave;
                foreach (var t in b.dataTextures) t.hideFlags = HideFlags.HideAndDontSave;
                foreach (var m in b.materials) m.hideFlags = HideFlags.HideAndDontSave;
                if (b.atlas) b.atlas.hideFlags = HideFlags.HideAndDontSave;
                // Same placement as the export: the root sits at the first track's stage (position / rotation, e.g. Y180).
                var stage = b.plan.tracks[0].track.song;
                p.Facing = Quaternion.Euler(stage.rotation);
                p.root = Matrix4x4.TRS(stage.position, p.Facing, Vector3.one);
                bool any = false; Vector3 lo = Vector3.zero, hi = Vector3.zero;
                foreach (var g in b.layout.glyphs)
                {
                    if (g.echo) { p.EchoGlyphs++; continue; }
                    p.Glyphs++;
                    var c = g.trackOffset + g.rest * g.trackScale;
                    if (!any) { lo = hi = c; any = true; } else { lo = Vector3.Min(lo, c); hi = Vector3.Max(hi, c); }
                }
                p.Center = p.root.MultiplyPoint3x4(LyricShowExportPlan.LyricCenter(b.layout.glyphs));
                p.HalfSize = Mathf.Max(1f, (hi - lo).magnitude * .75f + .5f);   // the window's default zoom (0.4) then shows about one lyric pair
                return p;
            }
            catch { p.Dispose(); throw; }
        }

        // The audience camera: on the audience side of the stage, looking at the lyric centre (perspective, like the live view).
        public void SetupCamera(Camera cam, float halfHeight, Vector2 pan, float fov = 30f)
        {
            cam.orthographic = false;
            cam.fieldOfView = fov;
            float distance = halfHeight / Mathf.Tan(fov * .5f * Mathf.Deg2Rad);
            cam.transform.rotation = Facing;
            var target = Center + cam.transform.right * pan.x + cam.transform.up * pan.y;
            cam.transform.position = target - cam.transform.forward * distance;
            cam.nearClipPlane = Mathf.Max(.01f, distance * .01f);
            cam.farClipPlane = distance + 200f;
        }

        public void Draw(PreviewRenderUtility renderer, float performanceTime)
        {
            if (build == null) return;
            for (int i = 0; i < build.meshes.Count; i++)
            {
                build.materials[i].SetFloat("_SongTime", performanceTime);
                renderer.DrawMesh(build.meshes[i], root, build.materials[i], 0);
            }
        }

        public void Dispose()
        {
            if (build != null) build.Dispose();
            build = null;
        }
    }
}
