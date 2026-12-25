using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // AI Director "素材" page: 曲・音源 / トラック管理 / 歌詞・タイミング (lyric editor integration V1).
    // Everything edits the same LyricSong data the retired lyric editor edited: LyricSong.lines[].text / start / end,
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
        [NonSerialized] bool dragDirection, dragChanged;
        [SerializeField] bool foldFinishTimeline = true;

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

        // Singing timing is edited as start + duration (stored as start / end as before).
        // Start: the whole line moves, duration kept. Duration: start kept, end follows.
        void SetLineStart(LyricSong song, int li, float value)
        {
            var l = song.lines[li];
            if (Mathf.Abs(Ms(Mathf.Max(0f, value)) - l.start) < 1e-6f) return;
            EditSong(song, "Move lyric line", () => LyricSong.MoveLine(l, value));
        }

        void SetLineLength(LyricSong song, int li, float duration)
        {
            var l = song.lines[li];
            if (Mathf.Abs(Ms(l.start + Mathf.Max(LyricSong.MinLineDuration, duration)) - l.end) < 1e-6f) return;
            EditSong(song, "Change lyric line duration", () => LyricSong.SetLineDuration(l, duration));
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

            BeginCard("波形タイムライン", "行ブロック: 左端 = 開始（終了は維持）　右端 = 終了（開始は維持）　中央 = 移動（長さは維持）　ホイール: ズーム　Shift+ホイール: 横スクロール");
            DrawSharedTransport();
            GUILayout.Space(4);
            DrawTimeline(tracks, false);
            EndCard();

            BeginCard("歌詞行 — " + TrackTitle(track), "ここで編集するのは歌唱の開始・時間です。演出の開始・表示時間は「手動仕上げ」で調整します。");
            DrawLyricTrackChips(tracks);
            DrawLyricTable(ti, track);
            DrawBulkLyrics(track.song);
            DrawLyricExport(tracks, ti, track);
            DrawTapRecorder(track);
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

        // One timeline for both pages. direction = false (素材 → 歌詞・タイミング): blocks are the lyric start / end and
        // dragging edits them. direction = true (手動仕上げ): a faint bar shows the lyric start / end, the track-colour bar
        // shows the evaluated direction (appear → exit start, then the scatter tail until fully gone), and dragging edits
        // the manual nudge (ShiftLineTiming), never the lyric start / end.
        void BlockRange(LyricTrack t, LyricLine l, bool direction, out float a, out float b)
        {
            if (direction) { a = t.song.LineAppearTime(l); b = t.song.LineExitTime(l); }
            else { a = l.start; b = l.end; }
            a += t.timeOffset; b += t.timeOffset;
        }

        // Direction drag is off while the AI proposal is shown in the preview (same rule as the numeric timing tab).
        bool DirectionEditable { get { return !visualProposed; } }

        void DrawTimeline(List<int> tracks, bool direction)
        {
            float duration = Mathf.Max(1f, visualClock.Duration);
            float waveH = direction ? 56f : WaveHeight;
            timelineLength = Mathf.Clamp(timelineLength, 1f, Mathf.Max(1f, duration));
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("表示幅", GUILayout.Width(42));
            timelineLength = EditorGUILayout.Slider(timelineLength, 1f, Mathf.Max(2f, duration));
            if (GUILayout.Button("全体", GUILayout.Width(44))) { timelineLength = duration; timelineStart = 0f; }
            if (GUILayout.Button("選択行へ", GUILayout.Width(66)))
            {
                var t = performance.tracks[tuneTrack];
                if (t.song && tuneLine < t.song.lines.Count)
                {
                    float a, b; BlockRange(t, t.song.lines[tuneLine], direction, out a, out b);
                    timelineStart = a - timelineLength * .25f;
                }
            }
            timelineFollow = GUILayout.Toggle(timelineFollow, new GUIContent("再生に追従", "再生ヘッドが表示範囲の外に出たら自動でスクロールします"), Ui.Pill, GUILayout.Width(84), GUILayout.Height(18));
            EditorGUILayout.EndHorizontal();

            float now = visualClock.Time, len = timelineLength;
            if (timelineFollow && visualClock.IsPlaying && drag == TimelineDrag.None && (now < timelineStart || now > timelineStart + len * .92f))
                timelineStart = now - len * .08f;
            timelineStart = Mathf.Clamp(timelineStart, 0f, Mathf.Max(0f, duration - len));
            timelineStart = GUILayout.HorizontalScrollbar(timelineStart, len, 0f, Mathf.Max(duration, len));

            var lanes = tracks.Where(i => !performance.tracks[i].listHidden || i == tuneTrack).ToList();
            float height = RulerHeight + waveH + lanes.Count * LaneHeight + 4f;
            Rect area = GUILayoutUtility.GetRect(100f, height, GUILayout.ExpandWidth(true), GUILayout.Height(height));
            float start = timelineStart, w = Mathf.Max(1f, area.width);
            Func<float, float> X = t => area.x + (t - start) / len * w;
            Func<float, float> TimeAt = x => start + (x - area.x) / w * len;
            Rect waveRect = new Rect(area.x, area.y + RulerHeight, area.width, waveH);
            float lanesTop = area.y + RulerHeight + waveH + 2f;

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
                        float h = Mathf.Max(1f, Mathf.Min(1f, amplitude * waveGain) * (waveH - 8f));
                        EditorGUI.DrawRect(new Rect(area.x + px, waveRect.center.y - h / 2f, 1, h), new Color(.25f, .72f, .85f, .9f));
                    }
                }
                else
                    GUI.Label(new Rect(waveRect.x + 8, waveRect.y + 8, waveRect.width - 16, 20),
                        !clip ? "音源（AudioClip）が未設定です。「素材 → 曲・音源」で設定すると波形を表示します。" : (waveError ?? "波形を読み込み中…"), Ui.Note);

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
                        float s0, e0; BlockRange(t, l, direction, out s0, out e0);
                        float end = direction ? t.song.LineVanishTime(l) + t.timeOffset : e0;
                        float ls = l.start + t.timeOffset, le = l.end + t.timeOffset;
                        if (Mathf.Max(end, le) < start || Mathf.Min(s0, ls) > start + len) continue;
                        bool selected = ti == tuneTrack && li == tuneLine;
                        bool playing = now >= s0 && now < end;
                        if (direction)
                        {
                            // Lyric (singing) start / end: faint background bar.
                            float lx0 = Mathf.Max(area.x, X(ls)), lx1 = Mathf.Min(area.xMax, X(le));
                            if (lx1 > lx0) EditorGUI.DrawRect(new Rect(lx0, lane.y + 1, lx1 - lx0, lane.height - 2), new Color(1, 1, 1, .07f));
                            // Scatter tail: exit start → fully gone.
                            float tx0 = Mathf.Max(area.x, X(e0)), tx1 = Mathf.Min(area.xMax, X(end));
                            if (tx1 > tx0) EditorGUI.DrawRect(new Rect(tx0, lane.y + 7, tx1 - tx0, lane.height - 14), new Color(tc.r, tc.g, tc.b, .22f));
                        }
                        float x0 = Mathf.Max(area.x, X(s0)), x1 = Mathf.Min(area.xMax, X(e0));
                        if (x1 < area.x || x0 > area.xMax) continue;
                        Rect block = direction ? new Rect(x0, lane.y + 4, Mathf.Max(2f, x1 - x0), lane.height - 8) : new Rect(x0, lane.y + 2, Mathf.Max(2f, x1 - x0), lane.height - 4);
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
                if (now >= start && now <= start + len)
                {
                    float px = X(now);
                    EditorGUI.DrawRect(new Rect(px - 1, area.y, 2, area.height), new Color(1f, .65f, .3f));
                    EditorGUI.DrawRect(new Rect(px - 4, area.y, 8, 6), new Color(1f, .65f, .3f));
                }
                if (drag == TimelineDrag.Start || drag == TimelineDrag.End || drag == TimelineDrag.Body)
                {
                    var t = performance.tracks[dragTrack];
                    if (dragLine < t.song.lines.Count)
                    {
                        var l = t.song.lines[dragLine];
                        float a, b; BlockRange(t, l, dragDirection, out a, out b);
                        a -= t.timeOffset; b -= t.timeOffset;
                        string label = (dragDirection ? "演出開始 " : "開始 ") + Clock(a) + " / " + (dragDirection ? "表示時間 " : "時間 ") + Sec2(b - a) + "秒 / " + (dragDirection ? "退場開始 " : "終了 ") + Clock(b);
                        GUI.Label(new Rect(Mathf.Min(e.mousePosition.x + 12, area.xMax - 300), area.y + RulerHeight + 2, 300, 18), label, Ui.Changed);
                    }
                }
            }
            HandleTimelineInput(area, lanes, lanesTop, X, TimeAt, len, w, direction);
        }

        static string Sec2(float v) { return v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture); }

        void HandleTimelineInput(Rect area, List<int> lanes, float lanesTop, Func<float, float> X, Func<float, float> TimeAt, float len, float w, bool direction)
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
                    const float Grip = 6f;
                    for (int li = 0; li < t.song.lines.Count; li++)
                    {
                        float a, b; BlockRange(t, t.song.lines[li], direction, out a, out b);
                        float x0 = X(a), x1 = X(b);
                        if (e.mousePosition.x < x0 - Grip || e.mousePosition.x > x1 + Grip) continue;
                        // Short blocks keep a body grip in the middle third.
                        float grip = Mathf.Min(Grip, Mathf.Max(2f, (x1 - x0) / 3f));
                        TimelineDrag m = e.mousePosition.x <= x0 + grip ? TimelineDrag.Start : e.mousePosition.x >= x1 - grip ? TimelineDrag.End : TimelineDrag.Body;
                        // Prefer the selected line, then an edge, when blocks touch.
                        if (hit < 0 || (ti == tuneTrack && li == tuneLine) || (mode == TimelineDrag.Body && m != TimelineDrag.Body)) { hit = li; mode = m; }
                    }
                    if (hit < 0 && direction)
                    {
                        // Clicking the faint lyric bar only selects the line.
                        for (int li = 0; li < t.song.lines.Count && hit < 0; li++)
                        {
                            var l = t.song.lines[li];
                            if (e.mousePosition.x >= X(l.start + t.timeOffset) && e.mousePosition.x <= X(l.end + t.timeOffset)) { hit = li; mode = TimelineDrag.None; }
                        }
                    }
                    if (hit < 0) return;
                    if (direction) SelectLine(ti, hit, true);   // also scrolls the line list on the left
                    else { tuneTrack = ti; tuneLine = hit; }
                    if (direction && (!DirectionEditable || IsLineLocked(ti, hit))) mode = TimelineDrag.None;   // a locked line can be selected, not dragged
                    if (mode == TimelineDrag.None) { e.Use(); RepaintBoth(); return; }
                    float s0, e0; BlockRange(t, t.song.lines[hit], direction, out s0, out e0);
                    drag = mode; dragDirection = direction; dragChanged = false;
                    dragTrack = ti; dragLine = hit; dragMouseX = e.mousePosition.x;
                    dragStart0 = s0 - t.timeOffset; dragEnd0 = e0 - t.timeOffset;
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
                        float dt = (e.mousePosition.x - dragMouseX) / w * len;
                        if (dragDirection) DragDirection(song, dt);
                        else
                        {
                            var l = song.lines[dragLine];
                            EditSong(song, "Drag lyric timing", () =>
                            {
                                if (drag == TimelineDrag.Start) l.start = Ms(Mathf.Clamp(dragStart0 + dt, 0f, l.end - LyricSong.MinLineDuration));
                                else if (drag == TimelineDrag.End) LyricSong.SetLineDuration(l, dragEnd0 + dt - l.start);
                                else LyricSong.MoveLine(l, dragStart0 + Mathf.Max(-dragStart0, dt));
                            });
                        }
                    }
                }
                e.Use();
            }
            else if (e.type == EventType.MouseUp && GUIUtility.hotControl == control)
            {
                if (drag != TimelineDrag.Scrub && drag != TimelineDrag.None)
                {
                    Undo.CollapseUndoOperations(dragGroup);
                    if (dragDirection && dragChanged) FinishDirectionDrag();
                }
                drag = TimelineDrag.None;
                GUIUtility.hotControl = 0;
                e.Use();
                RepaintBoth();
            }
        }

        // 手動仕上げ drag → the existing manual nudge (ShiftLineTiming), so "AI適用時の値へ戻す" and Undo keep working.
        // Left edge: direction start (exit start kept). Right edge: display duration (start kept). Body: whole direction (duration kept).
        // A position that LineTimingValid rejects (appear < 0, exit before appear) is simply not applied.
        void DragDirection(LyricSong song, float dt)
        {
            var l = song.lines[dragLine];
            float appear = dragStart0, exit = dragEnd0;
            if (drag == TimelineDrag.Start) appear = Mathf.Min(dragStart0 + dt, dragEnd0 - LyricSong.MinLineDuration);
            else if (drag == TimelineDrag.End) exit = Mathf.Max(dragEnd0 + dt, dragStart0 + LyricSong.MinLineDuration);
            else { appear += dt; exit += dt; }
            float da = Ms(appear) - song.LineAppearTime(l), de = Ms(exit) - song.LineExitTime(l);
            if (Mathf.Abs(da) < 1e-5f) da = 0f;
            if (Mathf.Abs(de) < 1e-5f) de = 0f;
            if ((da == 0f && de == 0f) || !song.LineTimingValid(l, da, de)) return;
            Undo.RecordObject(song, "Drag direction timing");
            song.ShiftLineTiming(dragLine, da, de);
            EditorUtility.SetDirty(song);   // the preview is rebuilt in place from the dirty count (keeps playback)
            dragChanged = true;
            RepaintBoth();
        }

        void FinishDirectionDrag()
        {
            var song = performance.tracks[dragTrack].song;
            AssetDatabase.SaveAssetIfDirty(song);   // same as the numeric timing tab
            CheckStale();
            Say("行 " + (dragLine + 1) + " の演出タイミングを調整しました（保存済み・Undo可）。", MessageType.Info);
        }

        // 手動仕上げ: collapsible waveform timeline above the line list / panel. Same timeline, clock and audio as 素材.
        void DrawFinishTimeline()
        {
            var tracks = TunableTracks();
            if (tracks.Count == 0) return;
            EditorGUILayout.BeginVertical(Ui.Card);
            EditorGUILayout.BeginHorizontal();
            foldFinishTimeline = EditorGUILayout.Foldout(foldFinishTimeline, "波形タイムライン", true);
            GUILayout.FlexibleSpace();
            if (foldFinishTimeline)
                GUILayout.Label(DirectionEditable
                    ? new GUIContent("ドラッグ編集: 演出の開始・表示時間", "色のバー = 演出（登場 → 退場開始）、薄い帯 = 消えるまで、背景の薄いバー = 歌詞の開始・終了\n左端: 演出開始　右端: 表示時間　中央: 全体移動")
                    : new GUIContent("読み取り専用（AI案を仮表示中）", "AI案を適用してから、独立プレビューで「現在の演出を表示」にすると編集できます"), Ui.Muted);
            EditorGUILayout.EndHorizontal();
            if (foldFinishTimeline)
            {
                HandleLyricKeys();
                DrawSharedTransport();
                GUILayout.Space(2);
                DrawTimeline(tracks, true);
            }
            EditorGUILayout.EndVertical();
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
                if (GUILayout.Button(new GUIContent("開始 ← 再生位置", "選択行を再生位置へ移動（歌唱時間は維持）"), GUILayout.Height(22))) SetLineStart(song, tuneLine, songNow);
                if (GUILayout.Button(new GUIContent("終了 ← 再生位置", "開始は維持し、歌唱時間を再生位置までに変更"), GUILayout.Height(22))) SetLineLength(song, tuneLine, songNow - song.lines[tuneLine].start);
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
            GUILayout.Label(new GUIContent("歌唱開始（秒）", "変更すると行全体が移動します（歌唱時間は維持）"), Ui.Muted, GUILayout.Width(128));
            GUILayout.Label(new GUIContent("歌唱時間（秒）", "開始は維持し、終了が変わります"), Ui.Muted, GUILayout.Width(128));
            GUILayout.Label("歌唱終了", Ui.Muted, GUILayout.Width(62));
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
                float length = LyricSong.LineDuration(l);
                if (GUILayout.Button("−", GUILayout.Width(20))) SetLineLength(song, li, length - step);
                float typedLength = EditorGUILayout.DelayedFloatField(Ms(length), GUILayout.Width(66));
                if (Mathf.Abs(typedLength - Ms(length)) > 1e-6f) SetLineLength(song, li, typedLength);
                if (GUILayout.Button("+", GUILayout.Width(20))) SetLineLength(song, li, length + step);
                GUILayout.Label(ShortClock(l.end), Ui.RowTime, GUILayout.Width(62));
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

        // LRC / TXT export (LyricSong.ToLrc / ToText): singing starts only. Default = the times saved in the song; the toggle adds the
        // track's Performance time offset (the show's clock). File names carry the track number so equal song names never collide.
        [NonSerialized] bool lyricExportWithOffset;
        [NonSerialized] string lyricExportDir;

        void DrawLyricExport(List<int> tracks, int ti, LyricTrack track)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("書き出し", GUILayout.Width(52));
            if (GUILayout.Button(new GUIContent("LRC…", "選択中のトラックを [mm:ss.xx]歌詞 で書き出します（歌唱開始時刻のみ・UTF-8）"), GUILayout.Width(70))) ExportLyrics(new List<int> { ti }, true);
            if (GUILayout.Button(new GUIContent("TXT…", "選択中のトラックを時刻なしで書き出します（UTF-8）"), GUILayout.Width(70))) ExportLyrics(new List<int> { ti }, false);
            if (GUILayout.Button(new GUIContent("全トラックLRC…", "歌詞トラックごとに個別のLRCをフォルダへ書き出します"), GUILayout.Width(120))) ExportLyrics(tracks, true);
            lyricExportWithOffset = GUILayout.Toggle(lyricExportWithOffset, new GUIContent("トラックの時間オフセットを加える", "オフ（既定）: 曲に保存された歌唱開始時刻。オン: Performanceのトラック時間オフセットを足した、ショー全体の時刻（LRCのみ）"));
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            if (lyricExportWithOffset && Math.Abs(track.timeOffset) > 1e-4f) GUILayout.Label("このトラックの時間オフセット " + track.timeOffset.ToString("0.###") + " 秒を足して書き出します。", Ui.Muted);
        }

        static string LyricFileName(int ti, LyricTrack t, bool lrc)
        {
            return "T" + ti.ToString("00") + "_" + LyricExportNaming.Sanitize(t.song ? t.song.name : null, "Lyrics") + (lrc ? ".lrc" : ".txt");
        }

        void ExportLyrics(List<int> which, bool lrc)
        {
            Guard(delegate
            {
                var files = new List<KeyValuePair<string, string>>();   // path, content
                var warnings = new List<string>();
                string dir;
                if (which.Count == 1)
                {
                    var t = performance.tracks[which[0]];
                    string path = EditorUtility.SaveFilePanel(lrc ? "LRCを書き出し" : "TXTを書き出し", lyricExportDir ?? "", LyricFileName(which[0], t, lrc), lrc ? "lrc" : "txt");
                    if (string.IsNullOrEmpty(path)) return;
                    dir = Path.GetDirectoryName(path);
                    var w = new List<string>();
                    files.Add(new KeyValuePair<string, string>(path, lrc ? LyricSong.ToLrc(t.song.lines, lyricExportWithOffset ? t.timeOffset : 0, w) : LyricSong.ToText(t.song.lines, w)));
                    foreach (string s in w) warnings.Add(s);
                }
                else
                {
                    dir = EditorUtility.OpenFolderPanel("LRCの書き出し先フォルダ", lyricExportDir ?? "", "");
                    if (string.IsNullOrEmpty(dir)) return;
                    foreach (int i in which)
                    {
                        var t = performance.tracks[i];
                        if (t == null || !t.song) continue;
                        var w = new List<string>();
                        files.Add(new KeyValuePair<string, string>(Path.Combine(dir, LyricFileName(i, t, true)), LyricSong.ToLrc(t.song.lines, lyricExportWithOffset ? t.timeOffset : 0, w)));
                        foreach (string s in w) warnings.Add("トラック" + i + "「" + t.song.name + "」 " + s);
                    }
                    var existing = files.Where(f => File.Exists(f.Key)).Select(f => Path.GetFileName(f.Key)).ToList();
                    if (existing.Count > 0 && !EditorUtility.DisplayDialog("上書きの確認", "次のファイルは既にあります。上書きしますか？\n\n" + string.Join("\n", existing.ToArray()), "上書きする", "キャンセル")) return;
                }
                if (warnings.Count > 0 && !EditorUtility.DisplayDialog("書き出しの警告", string.Join("\n", warnings.Take(20).ToArray()) + (warnings.Count > 20 ? "\n…ほか " + (warnings.Count - 20) + " 件" : "") + "\n\nこのまま書き出しますか？", "書き出す", "キャンセル")) return;
                var utf8 = new System.Text.UTF8Encoding(false);
                foreach (var f in files) File.WriteAllText(f.Key, f.Value, utf8);
                lyricExportDir = dir;
                Say(files.Count + " 個のファイルを書き出しました（" + dir + "）。" + (warnings.Count > 0 ? "警告 " + warnings.Count + " 件。" : "") + (lrc && lyricExportWithOffset ? "トラックの時間オフセット込みの時刻です。" : ""), warnings.Count > 0 ? MessageType.Warning : MessageType.Info);
            });
        }

        // Bulk input = the lyric editor's "入力から行を作成" (LyricSong.Parse, LRC time stamps supported).
        // Paste several lines of lyrics: one LyricLine per non-blank line, appended to the selected track by default (existing lines,
        // their timing and direction are untouched, so their line numbers and the AI answer stay valid). Replacing all lines is a
        // separate, confirmed action. Lines without an LRC stamp get a provisional slot after the existing lines (仮配置, not a
        // confirmed singing time) and are then placed on the waveform timeline above.
        void DrawBulkLyrics(LyricSong song)
        {
            GUILayout.Space(6);
            if (song.lines.Count == 0) foldBulkLyrics = true;
            foldBulkLyrics = EditorGUILayout.Foldout(foldBulkLyrics, "歌詞をまとめて貼り付け（改行ごとに1行を追加）", true);
            if (!foldBulkLyrics) return;
            EditorGUILayout.BeginVertical(Ui.Inset);
            GUILayout.Label("歌詞を貼り付けると、改行ごとに歌詞1行を作ります（空行は除外・日本語/英語など言語は問いません）。「末尾に追加」は既存の行を変更しません（Undo可）。", Ui.Note);
            lyricDraftText = EditorGUILayout.TextArea(lyricDraftText ?? "", GUILayout.MinHeight(110));
            float startAt = song.lines.Count == 0 ? 0f : song.lines.Max(l => l.end);
            var parsed = LyricSong.ParsePasted(lyricDraftText, startAt);
            GUILayout.Label(parsed.Count == 0 ? "追加する行はありません。"
                : parsed.Count + " 行を「" + song.name + "」に追加します。" + (lyricDraftText.Contains("[") ? "LRCの時刻 [mm:ss.xx] がある行はその時刻を使います。" : "")
                  + "時刻のない行は既存の行の後ろに " + LyricSong.ProvisionalLineSeconds.ToString("0") + " 秒ずつ仮配置します（未確定。波形タイムラインで開始・終了を合わせてください）。", Ui.Muted);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("TXT / LRC 読み込み", GUILayout.Width(150)))
            {
                string path = EditorUtility.OpenFilePanel("歌詞を選択", "", "txt,lrc");
                if (!string.IsNullOrEmpty(path)) Guard(delegate { lyricDraftText = File.ReadAllText(path); });
            }
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(parsed.Count == 0 || song.lines.Count == 0))
                if (GUILayout.Button(new GUIContent("すべて置き換える…", "このトラックの既存の行を、貼り付けた歌詞で置き換えます（確認あり・Undo可）"), GUILayout.Width(130))
                    && EditorUtility.DisplayDialog("歌詞をすべて置き換える", "「" + song.name + "」の " + song.lines.Count + " 行を削除し、貼り付けた " + parsed.Count + " 行に置き換えます。\n既存の行の演出設定・手動調整・文字別設定も消えます。Undoで戻せます。\n\n既存の行を残す場合は「末尾に追加」を使ってください。", "置き換える", "キャンセル"))
                {
                    var lines = LyricSong.ParsePasted(lyricDraftText, 0f);
                    Undo.IncrementCurrentGroup();
                    EditSong(song, "Replace lyric lines", () => song.lines = lines);
                    tuneLine = 0;
                    lyricDraftText = "";
                    Say(lines.Count + " 行に置き換えました（Undo可）。時刻のない行は仮配置です。波形タイムラインで調整してください。AI回答は再検証が必要です。", MessageType.Info);
                }
            using (new EditorGUI.DisabledScope(parsed.Count == 0))
                if (GUILayout.Button("末尾に追加（" + parsed.Count + " 行）", GUILayout.Width(150), GUILayout.Height(24)))
                {
                    int first = song.lines.Count;
                    Undo.IncrementCurrentGroup();
                    EditSong(song, "Add pasted lyric lines", () => song.lines.AddRange(parsed));
                    tuneLine = first;
                    lyricDraftText = "";
                    GUI.FocusControl(null);
                    Say(parsed.Count + " 行を追加しました（" + (first + 1) + "～" + song.lines.Count + "行目・Undo可）。時刻のない行は仮配置です。波形タイムラインで開始・終了を合わせてください。", MessageType.Info);
                }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }
    }
}
