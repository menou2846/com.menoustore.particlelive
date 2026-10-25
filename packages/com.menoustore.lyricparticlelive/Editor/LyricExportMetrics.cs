using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace LyricParticleLive
{
    // Measurement only: phase timers, counters and a file-size scan of the output folder. It never writes into the output
    // and never influences what is exported. Unity-independent so it can run under Mono tests.
    public sealed class LyricExportMetrics
    {
        public const string PhaseRig = "Rig構築", PhaseClip = "Clip生成", PhaseAssets = "Asset生成・保存";

        public sealed class FileGroup { public int count; public long bytes; }

        readonly Stopwatch total = new Stopwatch();
        readonly List<string> phaseOrder = new List<string>();
        readonly Dictionary<string, long> phaseTicks = new Dictionary<string, long>();
        public readonly SortedDictionary<string, FileGroup> files = new SortedDictionary<string, FileGroup>();

        public string mode = "perGlyphRenderer";   // lets later GPU/SDF exporters report the same record for comparison
        public string label = "";
        public bool optimized;
        public int renderers, vertices, tracks;
        public int bindings, keys;
        public int bindingsBeforeOptimization, keysBeforeEstimate;
        public int metaFiles; public long metaBytes;

        public void Start() { total.Reset(); total.Start(); }
        public void Stop() { total.Stop(); }
        public double TotalSeconds { get { return total.Elapsed.TotalSeconds; } }
        public double PhaseSeconds(string phase) { long t; return phaseTicks.TryGetValue(phase, out t) ? (double)t / Stopwatch.Frequency : 0; }

        public IDisposable Measure(string phase) { return new Scope(this, phase); }

        sealed class Scope : IDisposable
        {
            readonly LyricExportMetrics owner; readonly string phase; readonly long begin;
            public Scope(LyricExportMetrics owner, string phase) { this.owner = owner; this.phase = phase; begin = Stopwatch.GetTimestamp(); }
            public void Dispose() { owner.Add(phase, Stopwatch.GetTimestamp() - begin); }
        }

        void Add(string phase, long ticks)
        {
            long t;
            if (!phaseTicks.TryGetValue(phase, out t)) phaseOrder.Add(phase);
            phaseTicks[phase] = t + ticks;
        }

        static string Category(string extension)
        {
            switch (extension.ToLowerInvariant())
            {
                case ".asset": return "Mesh(.asset)";
                case ".mat": return "Material";
                case ".anim": return "Clip";
                case ".png": return "Texture";
                case ".prefab": return "Prefab";
                case ".controller": return "Controller";
                default: return "Other";
            }
        }

        // Counts files below 'folder' by kind (.meta files are reported separately). Missing folder = nothing counted.
        public void ScanFolder(string folder)
        {
            files.Clear(); metaFiles = 0; metaBytes = 0;
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            foreach (string path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                long size;
                try { size = new FileInfo(path).Length; } catch (IOException) { continue; }
                string ext = Path.GetExtension(path);
                if (string.Equals(ext, ".meta", StringComparison.OrdinalIgnoreCase)) { metaFiles++; metaBytes += size; continue; }
                string key = Category(ext);
                FileGroup g;
                if (!files.TryGetValue(key, out g)) { g = new FileGroup(); files.Add(key, g); }
                g.count++; g.bytes += size;
            }
        }

        public int TotalFiles { get { int n = metaFiles; foreach (var g in files.Values) n += g.count; return n; } }
        public long TotalBytes { get { long n = metaBytes; foreach (var g in files.Values) n += g.bytes; return n; } }

        static string Sec(double s) { return s.ToString("0.00", CultureInfo.InvariantCulture) + "s"; }
        public static string Size(long bytes)
        {
            if (bytes >= 1024L * 1024) return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + "MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + "KB";
            return bytes + "B";
        }

        public string Summary()
        {
            var sb = new StringBuilder();
            sb.Append("[LyricPerf] ").Append(label).Append(" mode=").Append(mode).Append(optimized ? " (軽量化ON)" : " (軽量化OFF)").Append('\n');
            sb.Append("  時間: 合計 ").Append(Sec(TotalSeconds));
            foreach (string p in phaseOrder) sb.Append(" / ").Append(p).Append(' ').Append(Sec(PhaseSeconds(p)));
            sb.Append('\n');
            sb.Append("  Tracks ").Append(tracks).Append(" / Renderer ").Append(renderers).Append(" / Mesh頂点 ").Append(vertices).Append('\n');
            sb.Append("  Binding ").Append(bindings);
            if (bindingsBeforeOptimization > bindings) sb.Append(" (削減前 ").Append(bindingsBeforeOptimization).Append(')');
            sb.Append(" / キー ").Append(keys);
            if (keysBeforeEstimate > keys) sb.Append(" (削減前の推定 ").Append(keysBeforeEstimate).Append(')');
            sb.Append('\n');
            sb.Append("  ファイル:");
            foreach (var kv in files) sb.Append(' ').Append(kv.Key).Append(' ').Append(kv.Value.count).Append("個/").Append(Size(kv.Value.bytes)).Append(',');
            sb.Append(" .meta ").Append(metaFiles).Append("個").Append(" / 合計 ").Append(TotalFiles).Append("ファイル ").Append(Size(TotalBytes));
            return sb.ToString();
        }

        // One machine-readable line (stable key order) so runs of different exporters can be pasted into a table.
        public string OneLine()
        {
            var sb = new StringBuilder("[LyricPerf.json] {");
            sb.Append("\"schema\":\"lyricparticlelive.perf/1\",\"mode\":\"").Append(mode).Append("\",\"optimized\":").Append(optimized ? "true" : "false");
            sb.Append(",\"totalSec\":").Append(TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(",\"rigSec\":").Append(PhaseSeconds(PhaseRig).ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(",\"clipSec\":").Append(PhaseSeconds(PhaseClip).ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(",\"assetSec\":").Append(PhaseSeconds(PhaseAssets).ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(",\"tracks\":").Append(tracks).Append(",\"renderers\":").Append(renderers).Append(",\"vertices\":").Append(vertices);
            sb.Append(",\"bindings\":").Append(bindings).Append(",\"bindingsBefore\":").Append(Math.Max(bindings, bindingsBeforeOptimization));
            sb.Append(",\"keys\":").Append(keys).Append(",\"keysBeforeEstimate\":").Append(Math.Max(keys, keysBeforeEstimate));
            foreach (var kv in files) sb.Append(",\"").Append(kv.Key).Append("\":{\"count\":").Append(kv.Value.count).Append(",\"bytes\":").Append(kv.Value.bytes).Append('}');
            sb.Append(",\"meta\":{\"count\":").Append(metaFiles).Append(",\"bytes\":").Append(metaBytes).Append("}}");
            return sb.ToString();
        }
    }
}
