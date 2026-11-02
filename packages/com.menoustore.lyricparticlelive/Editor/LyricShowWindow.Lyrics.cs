using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // AI Director "素材" page: 曲・音源 / トラック管理 / 歌詞・タイミング (lyric editor integration V1).
    // Everything edits the same data the lyric editor (LyricLiveWindow) edits: LyricSong.lines[].text / start / end,
    // LyricSong.Parse for bulk input, and LyricWaveform for the waveform. Playback uses the AI Director's existing preview
    // clock + AudioPreview (shared with LyricShowPreviewWindow); no second audio system.
    // Lyric start / end (here) and the direction delay / endOffset ("手動仕上げ") are different values and are labelled so.
    public sealed partial class LyricShowWindow
    {
        static readonly string[] MaterialTabs = { "曲・音源", "トラック管理", "歌詞・タイミング" };
        static readonly float[] LyricSteps = { .01f, .05f, .1f };
        static readonly string[] LyricStepNames = { "±0.01秒", "±0.05秒", "±0.1秒" };
        static readonly string[] RoleNames = { "オリジナル（主）", "翻訳（字幕）", "その他（パート・コーラスなど）" };
        const float RulerHeight = 18f, WaveHeight = 80f, LaneHeight = 26f, LeadIn = 1f;

        [SerializeField] int materialTab;
        [SerializeField] bool timelineFollow = true, foldBulkLyrics;
        [SerializeField] float timelineLength = 20f;
        [SerializeField] int lyricStepIndex = 1;
        [SerializeField] string lyricDraftText = "";
        [NonSerialized] float timelineStart;
        [NonSerialized] LyricWaveform wave;
        [NonSerialized] AudioClip waveClip;
        [NonSerialized] double waveRetry;
        [NonSerialized] float waveGain = 1f;
        [NonSerialized] string waveError;
        Vector2 lyricTableScroll;
        [NonSerialized] int lastPlayingTableRow = -1;

        enum TimelineDrag { None, Scrub, Start, End, Body }
        [NonSerialized] TimelineDrag drag;
        [NonSerialized] int dragTrack, dragLine, dragGroup;
        [NonSerialized] float dragMouseX, dragStart0, dragEnd0;

        // "トラックを追加" form
        [NonSerialized] LyricSong newTrackSong;
        [NonSerialized] int newTrackRole = 2;
        [NonSerialized] string newTrackLanguage = "", newTrackDisplay = "", newTrackSinger = "";

        // ---------- shared transport (same clock / sound as the preview window) ----------
        void DrawSharedTransportCard()
        {
            if (!performance) return;
            BeginCard("再生", "独立プレビューと同じ時計・音源を使います（映像は独立プレビューに表示）。Space: 再生／停止　← →: 0.1秒（Shiftで0.5秒）");
            DrawSharedTransport();
            EndCard();
        }

        void DrawSharedTransport()
        {
            PrepareClock();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(visualClock.IsPlaying ? "❚❚ 一時停止" : "▶ 再生", GUILayout.Width(90), GUILayout.Height(22))) TogglePlayShared();
            if (GUILayout.Button("■ 停止", GUILayout.Width(60), GUILayout.Height(22))) { visualClock.Stop(); StopVisualAudio(); RepaintBoth(); }
            float duration = Mathf.Max(.1f, visualClock.Duration);
            float seek = EditorGUILayout.Slider(visualClock.Time, 0f, duration);
            if (Mathf.Abs(seek - visualClock.Time) > 1e-4f) SeekShared(seek);
            GUILayout.Label(Clock(visualClock.Time), Ui.Muted, GUILayout.Width(70));
            EditorGUILayout.EndHorizontal();
            DrawVisualAudio();
        }

        void TogglePlayShared()
        {
            PrepareClock();
            if (visualClock.IsPlaying) { visualClock.Pause(); StopVisualAudio(); }
            else { visualClock.Play(EditorApplication.timeSinceStartup); StartVisualAudio(); }
            RepaintBoth();
        }

        void SeekShared(float performanceTime)
        {
            PrepareClock();
            visualClock.Seek(performanceTime, EditorApplication.timeSinceStartup);
            if (visualClock.IsPlaying) StartVisualAudio();
            RepaintBoth();
        }

        void PlaySharedFrom(float performanceTime)
        {
            SeekShared(Mathf.Max(0f, performanceTime));
            if (!visualClock.IsPlaying) TogglePlayShared();
        }

        void HandleLyricKeys()
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown || EditorGUIUtility.editingTextField) return;
            if (e.keyCode == KeyCode.Space) { TogglePlayShared(); e.Use(); }
            else if (e.keyCode == KeyCode.LeftArrow || e.keyCode == KeyCode.RightArrow)
            {
                SeekShared(visualClock.Time + (e.keyCode == KeyCode.LeftArrow ? -1f : 1f) * .1f * (e.shift ? 5f : 1f));
                e.Use();
            }
        }

        // ---------- tracks ----------
        List<int> SongTracks()
        {
            var list = new List<int>();
            if (!performance) return list;
            for (int i = 0; i < performance.tracks.Count; i++)
                if (performance.tracks[i] != null && performance.tracks[i].song) list.Add(i);
            return list;
        }

        // The lyric tab edits the selected track (shared with 手動仕上げ through tuneTrack / tuneLine).
        int LyricTrackIndex(List<int> tracks)
        {
            if (!tracks.Contains(tuneTrack)) { tuneTrack = tracks[0]; tuneLine = 0; }
            var song = performance.tracks[tuneTrack].song;
            tuneLine = Mathf.Clamp(tuneLine, 0, Mathf.Max(0, song.lines.Count - 1));
            return tuneTrack;
        }

        void DrawTrackManagement()
        {
            if (!performance)
            {
                BeginCard("トラック管理");
                GUILayout.Label("「曲・音源」でLyricPerformanceを選択または新規作成してください。", Ui.Note);
                EndCard();
                return;
            }
            BeginCard("歌詞トラック（" + performance.tracks.Count + "）",
                "歌い手・パート・言語ごとにトラックを分けます（数の上限なし）。同じ言語のトラックは表示名・歌い手・色で区別できます。"
                + "トラック番号はAI回答と出力で使うため、削除・並べ替えはLyricPerformanceウィンドウで行ってください。");
            for (int i = 0; i < performance.tracks.Count; i++)
            {
                var t = performance.tracks[i];
                if (t == null) continue;
                EditorGUILayout.BeginHorizontal();
                Rect sw = GUILayoutUtility.GetRect(6f, 22f, GUILayout.Width(6), GUILayout.Height(22));
                if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(sw, TrackColor(i));
                GUILayout.Label("#" + i, Ui.Muted, GUILayout.Width(26), GUILayout.Height(22));
                bool selected = tuneTrack == i;
                if (GUILayout.Button(new GUIContent((selected ? "✎ " : "") + TrackTitle(t), t.song ? t.song.name : "歌詞未設定"), selected ? Ui.TrackRowSelected : Ui.TrackRow, GUILayout.Height(22)))
                { tuneTrack = i; tuneLine = 0; GUI.FocusControl(null); }
                GUILayout.Label(t.song ? t.song.lines.Count + "行" + (t.enabled ? "" : "・無効") : "歌詞未設定", Ui.Muted, GUILayout.Width(70), GUILayout.Height(22));
                bool editing = editTrackSettings == i;
                if (GUILayout.Button(editing ? "閉じる" : "設定", GUILayout.Width(52), GUILayout.Height(22))) { editTrackSettings = editing ? -1 : i; GUI.FocusControl(null); }
                EditorGUILayout.EndHorizontal();
                if (editing) DrawTrackEditor(i, t, true);
            }
            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("LyricPerformanceウィンドウを開く（削除・並べ替え・位置）", GUILayout.Width(300))) LyricPerformanceWindow.Open();
            EditorGUILayout.EndHorizontal();
            EndCard();

            BeginCard("トラックを追加", "新しいトラックは末尾に追加されるので、既存のトラック番号は変わりません。");
            EditorGUILayout.BeginHorizontal();
            newTrackSong = (LyricSong)EditorGUILayout.ObjectField("歌詞（LyricSong）", newTrackSong, typeof(LyricSong), false);
            if (GUILayout.Button("新しい歌詞を作成…", GUILayout.Width(130))) Guard(delegate { var created = CreateSongAsset(); if (created) newTrackSong = created; });
            EditorGUILayout.EndHorizontal();
            if (newTrackSong && performance.tracks.Any(x => x != null && x.song == newTrackSong))
                EditorGUILayout.HelpBox("この歌詞は既に別のトラックで使われています。同じ歌詞を共有するため、片方の編集がもう片方にも反映されます。", MessageType.Warning);
            newTrackRole = EditorGUILayout.Popup("役割", Mathf.Clamp(newTrackRole, 0, RoleNames.Length - 1), RoleNames);
            newTrackDisplay = EditorGUILayout.TextField("表示名", newTrackDisplay ?? "");
            newTrackSinger = EditorGUILayout.TextField("歌い手・パート", newTrackSinger ?? "");
            newTrackLanguage = EditorGUILayout.TextField("言語（例: ja / en / ko）", newTrackLanguage ?? "");
            using (new EditorGUI.DisabledScope(!newTrackSong))
                if (GUILayout.Button("トラックを追加", GUILayout.Height(26))) Guard(AddTrack);
            EndCard();
        }

        void AddTrack()
        {
            Undo.RecordObject(performance, "Add lyric track");
            var t = performance.Add(newTrackSong, (LyricTrackRole)Mathf.Clamp(newTrackRole, 0, 2));
            if (!string.IsNullOrWhiteSpace(newTrackLanguage)) t.language = newTrackLanguage.Trim();
            t.displayName = (newTrackDisplay ?? "").Trim();
            t.singer = (newTrackSinger ?? "").Trim();
            EditorUtility.SetDirty(performance);
            tuneTrack = performance.tracks.Count - 1; tuneLine = 0;
            newTrackSong = null; newTrackDisplay = newTrackSinger = newTrackLanguage = "";
            InvalidateKeepingCurrentPreview();
            Say("トラックを追加しました。「歌詞・タイミング」で歌詞を入力できます。", MessageType.Info);
        }

        // Same initial state as the lyric editor's "新規"; the music / BPM of this performance are copied for convenience.
        LyricSong CreateSongAsset()
        {
            string path = EditorUtility.SaveFilePanelInProject("新しい歌詞（LyricSong）", (performance ? performance.name : "My") + "_Lyrics", "asset", "保存先を選んでください");
            if (string.IsNullOrEmpty(path)) return null;
            var song = CreateInstance<LyricSong>();
            song.useWindowsFont = true;
            var source = performance ? performance.tracks.FirstOrDefault(x => x != null && x.song && x.song.music) : null;
            if (source != null) { song.music = source.song.music; song.bpm = source.song.bpm; song.beatOffset = source.song.beatOffset; }
            AssetDatabase.CreateAsset(song, path);
            AssetDatabase.SaveAssets();
            return song;
        }

        // ---------- lyric lines & timing ----------
        void EditSong(LyricSong song, string undoName, Action change)
        {
            Undo.RecordObject(song, undoName);
            change();
            EditorUtility.SetDirty(song);   // the preview refreshes from the dirty count; saved with 保存 / Ctrl+S
            RepaintBoth();
        }

        static float Ms(float v) { return Mathf.Round(v * 1000f) / 1000f; }

        void SetLineStart(LyricSong song, int li, float value)
        {
            var l = song.lines[li];
            value = Ms(Mathf.Max(0f, value));
            if (Mathf.Abs(value - l.start) < 1e-6f) return;
            EditSong(song, "Edit lyric line start", () =>
            {
                if (value >= l.end) l.end = Ms(value + Mathf.Max(.01f, l.end - l.start));
                l.start = value;
            });
        }

        void SetLineEnd(LyricSong song, int li, float value)
        {
            var l = song.lines[li];
            value = Ms(Mathf.Max(l.start + .01f, value));
            if (Mathf.Abs(value - l.end) < 1e-6f) return;
            EditSong(song, "Edit lyric line end", () => l.end = value);
        }

        void InsertLine(LyricSong song, int index, float start, float end)
        {
            EditSong(song, "Add lyric line", () =>
            {
                var line = new LyricLine { text = "新しい行", start = Ms(Mathf.Max(0f, start)), end = Ms(Mathf.Max(start + .01f, end)) };
                line.SyncCharacters();
                song.lines.Insert(Mathf.Clamp(index, 0, song.lines.Count), line);
            });
            tuneLine = Mathf.Clamp(index, 0, song.lines.Count - 1);
            Say("行を追加しました。行番号が変わるため、AI回答は再検証が必要です。", MessageType.Info);
        }

        void DeleteLine(LyricSong song, int index)
        {
            if (index < 0 || index >= song.lines.Count) return;
            EditSong(song, "Delete lyric line", () => song.lines.RemoveAt(index));
            tuneLine = Mathf.Clamp(index, 0, Mathf.Max(0, song.lines.Count - 1));
            Say("行を削除しました（Undo可）。行番号が変わるため、AI回答は再検証が必要です。", MessageType.Info);
        }

        void DrawLyricTiming()
        {
            if (!performance)
            {
                BeginCard("歌詞・タイミング");
                GUILayout.Label("「曲・音源」でLyricPerformanceを選択または新規作成してください。", Ui.Note);
                EndCard();
                return;
            }
            var tracks = SongTracks();
            if (tracks.Count == 0)
            {
                BeginCard("歌詞・タイミング");
                GUILayout.Label("歌詞トラックがありません。「トラック管理」で追加してください。", Ui.Note);
                EndCard();
                return;
            }
            HandleLyricKeys();
            int ti = LyricTrackIndex(tracks);
            var track = performance.tracks[ti];

            BeginCard("波形タイムライン", "波形・ルーラー: クリック／ドラッグでシーク　行ブロック: 両端ドラッグで開始・終了、中央ドラッグで移動　ホイール: ズーム　Shift+ホイール: 横スクロール");
            DrawSharedTransport();
            GUILayout.Space(4);
            DrawTimeline(tracks);
            EndCard();

            BeginCard("歌詞行 — " + TrackTitle(track), "ここで編集するのは歌詞の開始・終了時刻です。演出のずれ（delay / endOffset）は「手動仕上げ」で調整します。");
            DrawLyricTrackChips(tracks);
            DrawLyricTable(ti, track);
            DrawBulkLyrics(track.song);
            EndCard();
        }

        void DrawLyricTrackChips(List<int> tracks)
        {
            EditorGUILayout.BeginHorizontal();
            foreach (int i in tracks)
            {
                var t = performance.tracks[i];
                bool on = GUILayout.Toggle(tuneTrack == i, new GUIContent(t.DisplayLabel, TrackTitle(t)), Ui.Pill, GUILayout.Height(22), GUILayout.MinWidth(60));
                if (Event.current.type == EventType.Repaint)
                {
                    Rect r = GUILayoutUtility.GetLastRect();
                    EditorGUI.DrawRect(new Rect(r.x + 3, r.yMax - 4, r.width - 6, 3), TrackColor(i));
                }
                if (on && tuneTrack != i) { tuneTrack = i; tuneLine = 0; lyricTableScroll = Vector2.zero; GUI.FocusControl(null); }
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        // ---------- waveform timeline ----------
        void EnsureWave(AudioClip clip)
        {
            if (clip != waveClip) { waveClip = clip; wave = null; waveRetry = 0; waveError = null; }
            if (!clip || wave != null || EditorApplication.timeSinceStartup < waveRetry) return;
            waveRetry = EditorApplication.timeSinceStartup + 2;
            try { wave = LyricWaveform.For(clip); waveGain = wave.NormalGain(); waveError = null; }
            catch (Exception ex) { waveError = ex.Message; }
        }

        static float TickStep(float length)
        {
            foreach (float step in new[] { .1f, .25f, .5f, 1f, 2f, 5f, 10f, 15f, 30f, 60f, 120f })
                if (length / step <= 12f) return step;
            return 300f;
        }

        void DrawTimeline(List<int> tracks)
        {
            float duration = Mathf.Max(1f, visualClock.Duration);
            timelineLength = Mathf.Clamp(timelineLength, 1f, Mathf.Max(1f, duration));
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("表示幅", GUILayout.Width(42));
            timelineLength = EditorGUILayout.Slider(timelineLength, 1f, Mathf.Max(2f, duration));
            if (GUILayout.Button("全体", GUILayout.Width(44))) { timelineLength = duration; timelineStart = 0f; }
            if (GUILayout.Button("選択行へ", GUILayout.Width(66)))
            {
                var t = performance.tracks[tuneTrack];
                if (t.song.lines.Count > 0) timelineStart = t.song.lines[tuneLine].start + t.timeOffset - timelineLength * .25f;
            }
            timelineFollow = GUILayout.Toggle(timelineFollow, new GUIContent("再生に追従", "再生ヘッドが表示範囲の外に出たら自動でスクロールします"), Ui.Pill, GUILayout.Width(84), GUILayout.Height(18));
            EditorGUILayout.EndHorizontal();

            float now = visualClock.Time, len = timelineLength;
            if (timelineFollow && visualClock.IsPlaying && drag == TimelineDrag.None && (now < timelineStart || now > timelineStart + len * .92f))
                timelineStart = now - len * .08f;
            timelineStart = Mathf.Clamp(timelineStart, 0f, Mathf.Max(0f, duration - len));
            timelineStart = GUILayout.HorizontalScrollbar(timelineStart, len, 0f, Mathf.Max(duration, len));

            var lanes = tracks.Where(i => !performance.tracks[i].listHidden || i == tuneTrack).ToList();
            float height = RulerHeight + WaveHeight + lanes.Count * LaneHeight + 4f;
            Rect area = GUILayoutUtility.GetRect(100f, height, GUILayout.ExpandWidth(true), GUILayout.Height(height));
            float start = timelineStart, w = Mathf.Max(1f, area.width);
            Func<float, float> X = t => area.x + (t - start) / len * w;
            Func<float, float> TimeAt = x => start + (x - area.x) / w * len;
            Rect waveRect = new Rect(area.x, area.y + RulerHeight, area.width, WaveHeight);
            float lanesTop = area.y + RulerHeight + WaveHeight + 2f;

            var music = VisualMusicTrack();
            AudioClip clip = music != null ? MusicOf(music.song) : null;
            float musicOffset = music != null ? music.timeOffset : 0f;
            EnsureWave(clip);

            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(area, new Color(.035f, .045f, .075f));
                EditorGUI.DrawRect(new Rect(area.x, area.y, area.width, RulerHeight), new Color(.06f, .07f, .11f));
                float step = TickStep(len);
                for (float t = Mathf.Ceil(start / step) * step; t <= start + len; t += step)
                {
                    float x = X(t);
                    EditorGUI.DrawRect(new Rect(x, area.y + RulerHeight - 6, 1, 6), new Color(1, 1, 1, .5f));
                    EditorGUI.DrawRect(new Rect(x, area.y + RulerHeight, 1, area.height - RulerHeight), new Color(1, 1, 1, .05f));
                    GUI.Label(new Rect(x + 2, area.y, 60, RulerHeight), ShortClock(t), Ui.RowTime);
                }
                if (wave != null && clip)
                {
                    int width = (int)w;
                    for (int px = 0; px < width; px++)
                    {
                        float a = start + (float)px / width * len - musicOffset, b = start + (float)(px + 1) / width * len - musicOffset;
                        if (b < 0f || a > clip.length) continue;
                        int first = Mathf.Clamp((int)(a / clip.length * wave.peaks.Length), 0, wave.peaks.Length - 1);
                        int last = Mathf.Clamp(Mathf.CeilToInt(b / clip.length * wave.peaks.Length), first + 1, wave.peaks.Length);
                        float amplitude = 0f;
                        for (int k = first; k < last; k++) amplitude = Mathf.Max(amplitude, wave.peaks[k]);
                        float h = Mathf.Max(1f, Mathf.Min(1f, amplitude * waveGain) * (WaveHeight - 8f));
                        EditorGUI.DrawRect(new Rect(area.x + px, waveRect.center.y - h / 2f, 1, h), new Color(.25f, .72f, .85f, .9f));
                    }
                }
                else
                    GUI.Label(new Rect(waveRect.x + 8, waveRect.y + 8, waveRect.width - 16, 20),
                        !clip ? "音源（AudioClip）が未設定です。「曲・音源」で設定すると波形を表示します。" : (waveError ?? "波形を読み込み中…"), Ui.Note);

                for (int k = 0; k < lanes.Count; k++)
                {
                    int ti = lanes[k];
                    var t = performance.tracks[ti];
                    Color tc = TrackColor(ti);
                    Rect lane = new Rect(area.x, lanesTop + k * LaneHeight, area.width, LaneHeight - 2f);
                    EditorGUI.DrawRect(lane, ti == tuneTrack ? new Color(1, 1, 1, .06f) : new Color(1, 1, 1, .025f));
                    for (int li = 0; li < t.song.lines.Count; li++)
                    {
                        var l = t.song.lines[li];
                        float s0 = l.start + t.timeOffset, e0 = l.end + t.timeOffset;
                        if (e0 < start || s0 > start + len) continue;
                        float x0 = Mathf.Max(area.x, X(s0)), x1 = Mathf.Min(area.xMax, X(e0));
                        Rect block = new Rect(x0, lane.y + 2, Mathf.Max(2f, x1 - x0), lane.height - 4);
                        bool selected = ti == tuneTrack && li == tuneLine;
                        bool playing = now >= s0 && now < e0;
                        EditorGUI.DrawRect(block, new Color(tc.r, tc.g, tc.b, playing ? .75f : selected ? .6f : .35f));
                        if (selected)
                        {
                            EditorGUI.DrawRect(new Rect(block.x, block.y, block.width, 2), Ui.Accent);
                            EditorGUI.DrawRect(new Rect(block.x, block.yMax - 2, block.width, 2), Ui.Accent);
                            EditorGUI.DrawRect(new Rect(block.x, block.y, 3, block.height), Color.white);
                            EditorGUI.DrawRect(new Rect(block.xMax - 3, block.y, 3, block.height), Color.white);
                        }
                        if (block.width > 24) GUI.Label(new Rect(block.x + 4, block.y, block.width - 6, block.height), l.text ?? "", Ui.RowText);
                    }
                    Ui.RowTag.normal.textColor = tc;
                    GUI.Label(new Rect(lane.x + 2, lane.y - 1, 120, 12), t.DisplayLabel, Ui.RowTag);
                }
                if (now >= start && now <= start + len) EditorGUI.DrawRect(new Rect(X(now) - 1, area.y, 2, area.height), new Color(1f, .65f, .3f));
                if (drag == TimelineDrag.Start || drag == TimelineDrag.End || drag == TimelineDrag.Body)
                {
                    var t = performance.tracks[dragTrack];
                    var l = t.song.lines[dragLine];
                    GUI.Label(new Rect(e.mousePosition.x + 12, area.y + RulerHeight + 2, 220, 18), "開始 " + Clock(l.start) + " / 終了 " + Clock(l.end), Ui.Changed);
                }
            }
            HandleTimelineInput(area, lanes, lanesTop, X, TimeAt, len, w);
            GUILayout.Label("表示 " + Clock(start) + " – " + Clock(start + len) + "　（白い両端 = 選択行の開始・終了、橙の線 = 再生位置）", Ui.Note);
        }

        void HandleTimelineInput(Rect area, List<int> lanes, float lanesTop, Func<float, float> X, Func<float, float> TimeAt, float len, float w)
        {
            var e = Event.current;
            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.ScrollWheel && area.Contains(e.mousePosition))
            {
                if (e.shift) timelineStart += e.delta.y * len * .05f;
                else
                {
                    float pivot = TimeAt(e.mousePosition.x);
                    float next = Mathf.Clamp(len * Mathf.Exp(e.delta.y * .08f), 1f, Mathf.Max(1f, visualClock.Duration));
                    timelineLength = next;
                    timelineStart = pivot - (e.mousePosition.x - area.x) / w * next;
                }
                e.Use();
                Repaint();
                return;
            }
            if (e.type == EventType.MouseDown && e.button == 0 && area.Contains(e.mousePosition))
            {
                GUI.FocusControl(null);
                if (e.mousePosition.y < lanesTop)
                {
                    drag = TimelineDrag.Scrub;
                    SeekShared(Mathf.Max(0f, TimeAt(e.mousePosition.x)));
                }
                else
                {
                    int k = (int)((e.mousePosition.y - lanesTop) / LaneHeight);
                    if (k < 0 || k >= lanes.Count) return;
                    int ti = lanes[k];
                    var t = performance.tracks[ti];
                    int hit = -1; TimelineDrag mode = TimelineDrag.None;
                    for (int li = 0; li < t.song.lines.Count; li++)
                    {
                        var l = t.song.lines[li];
                        float x0 = X(l.start + t.timeOffset), x1 = X(l.end + t.timeOffset);
                        if (e.mousePosition.x < x0 - 5 || e.mousePosition.x > x1 + 5) continue;
                        TimelineDrag m = Mathf.Abs(e.mousePosition.x - x0) <= 5 ? TimelineDrag.Start
                            : Mathf.Abs(e.mousePosition.x - x1) <= 5 ? TimelineDrag.End : TimelineDrag.Body;
                        // Prefer the selected line, then an edge, when blocks touch.
                        if (hit < 0 || (ti == tuneTrack && li == tuneLine) || (mode == TimelineDrag.Body && m != TimelineDrag.Body)) { hit = li; mode = m; }
                    }
                    if (hit < 0) return;
                    tuneTrack = ti; tuneLine = hit;
                    var line = t.song.lines[hit];
                    drag = mode; dragTrack = ti; dragLine = hit; dragMouseX = e.mousePosition.x; dragStart0 = line.start; dragEnd0 = line.end;
                    Undo.IncrementCurrentGroup();
                    dragGroup = Undo.GetCurrentGroup();
                }
                GUIUtility.hotControl = control;
                e.Use();
                RepaintBoth();
            }
            else if (e.type == EventType.MouseDrag && GUIUtility.hotControl == control)
            {
                if (drag == TimelineDrag.Scrub) SeekShared(Mathf.Max(0f, TimeAt(e.mousePosition.x)));
                else if (drag != TimelineDrag.None)
                {
                    var song = performance.tracks[dragTrack].song;
                    if (dragLine < song.lines.Count)
                    {
                        var l = song.lines[dragLine];
                        float dt = (e.mousePosition.x - dragMouseX) / w * len;
                        EditSong(song, "Drag lyric timing", () =>
                        {
                            if (drag == TimelineDrag.Start) l.start = Ms(Mathf.Clamp(dragStart0 + dt, 0f, l.end - .01f));
                            else if (drag == TimelineDrag.End) l.end = Ms(Mathf.Max(l.start + .01f, dragEnd0 + dt));
                            else { float d = Mathf.Max(-dragStart0, dt); l.start = Ms(dragStart0 + d); l.end = Ms(dragEnd0 + d); }
                        });
                    }
                }
                e.Use();
            }
            else if (e.type == EventType.MouseUp && GUIUtility.hotControl == control)
            {
                if (drag != TimelineDrag.Scrub && drag != TimelineDrag.None) Undo.CollapseUndoOperations(dragGroup);
                drag = TimelineDrag.None;
                GUIUtility.hotControl = 0;
                e.Use();
                RepaintBoth();
            }
        }

        // ---------- line table ----------
        void DrawLyricTable(int ti, LyricTrack track)
        {
            var song = track.song;
            float step = LyricSteps[Mathf.Clamp(lyricStepIndex, 0, LyricSteps.Length - 1)];
            float songNow = visualClock.Time - track.timeOffset;
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("＋ 選択行の後に追加", GUILayout.Height(22)))
            {
                if (song.lines.Count == 0) InsertLine(song, 0, Mathf.Max(0f, songNow), Mathf.Max(0f, songNow) + 2f);
                else { var sel = song.lines[tuneLine]; InsertLine(song, tuneLine + 1, sel.end, sel.end + 2f); }
            }
            if (GUILayout.Button("＋ 再生位置に追加", GUILayout.Height(22)))
            {
                float at = Mathf.Max(0f, songNow);
                int index = song.lines.FindIndex(l => l.start > at);
                if (index < 0) index = song.lines.Count;
                float end = index < song.lines.Count && song.lines[index].start > at + .2f ? song.lines[index].start : at + 2f;
                InsertLine(song, index, at, end);
            }
            using (new EditorGUI.DisabledScope(song.lines.Count == 0))
            {
                if (GUILayout.Button("開始 ← 再生位置", GUILayout.Height(22))) SetLineStart(song, tuneLine, songNow);
                if (GUILayout.Button("終了 ← 再生位置", GUILayout.Height(22))) SetLineEnd(song, tuneLine, songNow);
            }
            GUILayout.FlexibleSpace();
            GUILayout.Label("増減", GUILayout.Width(28));
            lyricStepIndex = EditorGUILayout.Popup(Mathf.Clamp(lyricStepIndex, 0, LyricSteps.Length - 1), LyricStepNames, GUILayout.Width(80));
            if (GUILayout.Button(new GUIContent("保存", "歌詞とトラックをアセットへ保存します（Ctrl+Sと同じ）"), GUILayout.Width(48), GUILayout.Height(22))) SaveLyricAssets();
            EditorGUILayout.EndHorizontal();

            if (song.lines.Count == 0)
            {
                GUILayout.Label("行がありません。「＋」で追加するか、下の「歌詞をまとめて入力」を使ってください。", Ui.Note);
                return;
            }
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("#", Ui.Muted, GUILayout.Width(34));
            GUILayout.Label("歌詞", Ui.Muted, GUILayout.MinWidth(80));
            GUILayout.Label("開始（秒）", Ui.Muted, GUILayout.Width(128));
            GUILayout.Label("終了（秒）", Ui.Muted, GUILayout.Width(128));
            GUILayout.Label("", GUILayout.Width(50));
            EditorGUILayout.EndHorizontal();

            // Follow playback in the table too (never changes the edit selection).
            int playingRow = song.lines.FindIndex(l => songNow >= l.start && songNow < l.end);
            if (timelineFollow && visualClock.IsPlaying && playingRow >= 0 && playingRow != lastPlayingTableRow)
                lyricTableScroll.y = Mathf.Max(0f, playingRow * 24f - 72f);
            lastPlayingTableRow = playingRow;

            Color tc = TrackColor(ti);
            lyricTableScroll = EditorGUILayout.BeginScrollView(lyricTableScroll, GUILayout.Height(Mathf.Clamp(song.lines.Count * 24f + 8f, 60f, 340f)));
            for (int li = 0; li < song.lines.Count; li++)
            {
                var l = song.lines[li];
                bool selected = li == tuneLine;
                bool playing = songNow >= l.start && songNow < l.end;
                Rect row = EditorGUILayout.BeginHorizontal(GUILayout.Height(22));
                if (Event.current.type == EventType.Repaint)
                {
                    if (playing) EditorGUI.DrawRect(row, new Color(tc.r, tc.g, tc.b, .2f));
                    if (selected) EditorGUI.DrawRect(new Rect(row.x, row.y, 4, row.height), Ui.Accent);
                }
                if (GUILayout.Button(playing ? "♪" : (li + 1).ToString(), selected ? Ui.TrackRowSelected : Ui.TrackRow, GUILayout.Width(34), GUILayout.Height(20)))
                { tuneLine = li; GUI.FocusControl(null); RepaintBoth(); }
                string text = EditorGUILayout.DelayedTextField(l.text ?? "", GUILayout.MinWidth(80));
                if (text != (l.text ?? "") && !string.IsNullOrWhiteSpace(text))
                {
                    int index = li;
                    EditSong(song, "Edit lyric text", () => { song.lines[index].text = text.Replace("\n", " ").Replace("\r", "").Replace("\t", " "); song.lines[index].SyncCharacters(); });
                }
                if (GUILayout.Button("−", GUILayout.Width(20))) SetLineStart(song, li, l.start - step);
                float start = EditorGUILayout.DelayedFloatField(l.start, GUILayout.Width(66));
                if (Mathf.Abs(start - l.start) > 1e-6f) SetLineStart(song, li, start);
                if (GUILayout.Button("+", GUILayout.Width(20))) SetLineStart(song, li, l.start + step);
                if (GUILayout.Button("−", GUILayout.Width(20))) SetLineEnd(song, li, l.end - step);
                float end = EditorGUILayout.DelayedFloatField(l.end, GUILayout.Width(66));
                if (Mathf.Abs(end - l.end) > 1e-6f) SetLineEnd(song, li, end);
                if (GUILayout.Button("+", GUILayout.Width(20))) SetLineEnd(song, li, l.end + step);
                if (GUILayout.Button(new GUIContent("▶", LeadIn + "秒前から再生"), GUILayout.Width(24))) { tuneLine = li; PlaySharedFrom(l.start + track.timeOffset - LeadIn); }
                if (GUILayout.Button(new GUIContent("×", "この行を削除（Undo可）"), GUILayout.Width(22))) { DeleteLine(song, li); EditorGUILayout.EndHorizontal(); break; }
                EditorGUILayout.EndHorizontal();
                if (li > 0 && l.start < song.lines[li - 1].start)
                    GUILayout.Label("　⚠ 前の行より開始が早くなっています（行の順番は自動で並べ替えません）", Ui.Changed);
            }
            EditorGUILayout.EndScrollView();
        }

        void SaveLyricAssets()
        {
            if (!performance) return;
            foreach (var t in performance.tracks) if (t != null && t.song) AssetDatabase.SaveAssetIfDirty(t.song);
            AssetDatabase.SaveAssetIfDirty(performance);
            Say("歌詞とトラックを保存しました。", MessageType.Info);
        }

        // Bulk input = the lyric editor's "入力から行を作成" (LyricSong.Parse, LRC time stamps supported).
        void DrawBulkLyrics(LyricSong song)
        {
            GUILayout.Space(6);
            foldBulkLyrics = EditorGUILayout.Foldout(foldBulkLyrics, "歌詞をまとめて入力（このトラックの行を置き換え）", true);
            if (!foldBulkLyrics) return;
            EditorGUILayout.BeginVertical(Ui.Inset);
            GUILayout.Label("1行 = 歌詞1行。LRCの [mm:ss.xx] があればその時刻を使い、なければBPMと拍数で仮配置します。行ごとの演出設定と手動調整は置き換わります（Undo可）。", Ui.Note);
            lyricDraftText = EditorGUILayout.TextArea(lyricDraftText ?? "", GUILayout.MinHeight(110));
            float bpm = Mathf.Max(1f, EditorGUILayout.FloatField("BPM", song.bpm));
            float offset = Mathf.Max(0f, EditorGUILayout.FloatField("最初の拍（秒）", song.beatOffset));
            float beats = Mathf.Max(.25f, EditorGUILayout.FloatField("仮配置：1行の拍数", song.beatsPerLine));
            if (bpm != song.bpm || offset != song.beatOffset || beats != song.beatsPerLine)
                EditSong(song, "Edit lyric beat settings", () => { song.bpm = bpm; song.beatOffset = offset; song.beatsPerLine = beats; });
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("TXT / LRC 読み込み", GUILayout.Width(150)))
            {
                string path = EditorUtility.OpenFilePanel("歌詞を選択", "", "txt,lrc");
                if (!string.IsNullOrEmpty(path)) Guard(delegate { lyricDraftText = File.ReadAllText(path); });
            }
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(lyricDraftText)))
                if (GUILayout.Button("この歌詞で行を作り直す", GUILayout.Width(180))
                    && EditorUtility.DisplayDialog("行を作り直す", "「" + song.name + "」の " + song.lines.Count + " 行を、入力した歌詞で置き換えます。行ごとの演出設定と手動調整も置き換わります（Undo可）。", "置き換える", "キャンセル"))
                {
                    var parsedLines = LyricSong.Parse(lyricDraftText, song.bpm, song.beatOffset, song.beatsPerLine);
                    if (parsedLines.Count == 0) Say("歌詞の行が見つかりません。", MessageType.Warning);
                    else
                    {
                        EditSong(song, "Replace lyric lines", () => { song.lines = parsedLines; foreach (var l in song.lines) l.SyncCharacters(); });
                        tuneLine = 0;
                        Say(parsedLines.Count + " 行を作成しました。波形タイムラインで開始・終了を調整してください。AI回答は再検証が必要です。", MessageType.Info);
                    }
                }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }
    }
}
