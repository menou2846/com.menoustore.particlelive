using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // Owns the temporary preview rigs of one performance. Every rig is disposed before a rebuild, on Stop and on Dispose,
    // so repeated play/stop never accumulates preview objects.
    public sealed class LyricPerformanceSession : IDisposable
    {
        sealed class Entry { public LyricTrack track; public LyricRig rig; }
        readonly List<Entry> entries = new List<Entry>();
        public readonly List<string> Errors = new List<string>();
        public int LiveRigCount { get { return entries.Count; } }
        public bool HasRigs { get { return entries.Count > 0; } }

        public void Rebuild(LyricPerformance performance)
        {
            Dispose();
            if (!performance) return;
            foreach (var t in performance.tracks)
            {
                if (t == null || !t.enabled || !t.song) continue;
                try { entries.Add(new Entry { track = t, rig = LyricTimelineBuilder.Build(t.song) }); }
                catch (Exception ex) { Errors.Add("「" + t.name + "」：" + ex.GetBaseException().Message); }
            }
        }

        public void Dispose()
        {
            foreach (var e in entries) if (e.rig != null) e.rig.Dispose();
            entries.Clear(); Errors.Clear();
        }

        public bool TryGetBounds(out Bounds bounds)
        {
            bounds = new Bounds(Vector3.zero, Vector3.one * .1f); bool any = false;
            foreach (var e in entries)
            {
                if (!e.track.Visible) continue;
                var b = new Bounds(e.track.Place(e.rig.bounds.center), e.rig.bounds.size * e.track.scale);
                if (any) bounds.Encapsulate(b); else { bounds = b; any = true; }
            }
            return any;
        }

        // Draws every visible track at the shared performance time; each song evaluates its own animation.
        public void Draw(PreviewRenderUtility renderer, float performanceTime)
        {
            foreach (var e in entries)
            {
                if (!e.track.Visible) continue;
                float time = e.track.SongTime(performanceTime);
                foreach (var g in e.rig.glyphs)
                {
                    var pose = LyricTimelineBuilder.Evaluate(g, time);
                    LyricTimelineBuilder.ApplyMaterial(g, pose);
                    g.material.SetFloat("_Solid", 0);
                    renderer.DrawMesh(g.mesh, Matrix4x4.TRS(e.track.Place(pose.position), Quaternion.Euler(pose.euler), pose.scale * e.track.scale), g.material, 0);
                }
            }
        }
    }
}
