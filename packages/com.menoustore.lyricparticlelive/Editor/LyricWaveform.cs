using UnityEngine;
using UnityEditor;
using System.Reflection;

namespace LyricParticleLive
{
    public sealed class LyricWaveform
    {
        public readonly float[] peaks;
        public readonly string source;
        // Same resolution rule as the lyric editor's waveform panel (200 bins per second, 2048..262144).
        public static LyricWaveform For(AudioClip clip){return new LyricWaveform(clip,Mathf.Clamp(Mathf.CeilToInt(clip.length*200),2048,262144));}
        // Display gain that makes the loudest peak full height (as in the lyric editor).
        public float NormalGain(){float peak=0;foreach(float p in peaks)peak=Mathf.Max(peak,p);return peak>0?Mathf.Min(100,1/peak):1;}
        public LyricWaveform(AudioClip clip,int bins=2048)
        {
            peaks=new float[bins];
            var importer=AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) as AudioImporter;
            if(importer)
            {
                var method=typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil")?.GetMethod("GetMinMaxData",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic,null,new[]{typeof(AudioImporter)},null);
                var cachedPeaks=method?.Invoke(null,new object[]{importer}) as float[];
                if(cachedPeaks!=null && cachedPeaks.Length>=clip.channels*2)
                {
                    int count=cachedPeaks.Length/(clip.channels*2);
                    for(int i=0;i<count;i++)
                    {
                        float peak=0;for(int c=0;c<clip.channels*2;c++)peak=Mathf.Max(peak,Mathf.Abs(cachedPeaks[i*clip.channels*2+c]));
                        int first=(int)((long)i*bins/count),last=Mathf.Min(bins,Mathf.Max(first+1,(int)((long)(i+1)*bins/count)));
                        for(int b=first;b<last;b++)peaks[b]=Mathf.Max(peaks[b],peak);
                    }
                    source="Unityの音源波形キャッシュ";return;
                }
                if(importer.defaultSampleSettings.loadType!=AudioClipLoadType.DecompressOnLoad)
                    throw new System.InvalidOperationException("Unityが波形を準備中です。自動で再試行します。続く場合は音源を再インポートしてください。");
            }
            source="音声サンプル";
            if(clip.loadState!=AudioDataLoadState.Loaded)throw new System.InvalidOperationException("音源を読み込み中です。読み込み後に「波形更新」を押してください。");
            const int chunkFrames=4096;
            var data=new float[Mathf.Min(chunkFrames,clip.samples)*clip.channels];
            for(int offset=0;offset<clip.samples;offset+=chunkFrames)
            {
                if(!clip.GetData(data,offset))throw new System.InvalidOperationException("波形を読み込めません。音源のImport SettingsでLoad TypeをDecompress On Loadにしてください。");
                int frames=Mathf.Min(chunkFrames,clip.samples-offset);
                for(int i=0;i<frames;i++)
                {
                    int bin=Mathf.Min(bins-1,(int)((long)(offset+i)*bins/clip.samples));
                    for(int channel=0;channel<clip.channels;channel++)peaks[bin]=Mathf.Max(peaks[bin],Mathf.Abs(data[i*clip.channels+channel]));
                }
            }
        }
    }
}

