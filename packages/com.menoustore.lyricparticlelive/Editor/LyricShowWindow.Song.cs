using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // Features that used to live only in the retired lyric editor (LyricLiveWindow), now inside AI Director:
    //   素材 → 歌詞・タイミング: tap recording (今の時刻を記録) and 歌詞の差し替え（別版）
    //   手動仕上げ → 詳細: this line's font and per-character styles (重要文字の個別強調)
    //   出力: the single-LyricSong export (Prefab + .anim / FBX, アニメーションだけ更新, 修復)
    //   詳細: song-wide fonts and common values (共通設定)
    // Same LyricSong fields and the same builder / exporters as before; every edit is Undo-able and refreshes the preview
    // through StyleChanged (dirty count → in-place rebuild of the detached preview).
    public sealed partial class LyricShowWindow
    {
        [SerializeField] bool foldTapRecord, foldSongCommon, foldLegacyExport, foldCharacterStyle = true;
        [SerializeField] bool tapSnap = true, tapShiftFollowing = true, legacyExportFbx;
        [SerializeField] int tapIndex, charEditIndex, charPreset;
        [NonSerialized] bool charSpatialOpen, charEffectsOpen;
        [NonSerialized] UnityEditor.PackageManager.Requests.AddRequest fbxPackageRequest;

        // ---------- 素材 → 歌詞・タイミング ----------

        void DrawTapRecorder(LyricTrack track)
        {
            var song = track.song;
            GUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            foldTapRecord = EditorGUILayout.Foldout(foldTapRecord, "再生しながら行の開始を記録（タップ）", true);
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(song.lines.Count == 0))
                if (GUILayout.Button(new GUIContent("歌詞を差し替えた別版を作る…", "タイミング・演出を残して歌詞だけを差し替えた新しいLyricSongを保存します（元のアセットは変更しません）"), GUILayout.Width(190)))
                    LyricReplaceWindow.Open(song);
            EditorGUILayout.EndHorizontal();
            if (!foldTapRecord || song.lines.Count == 0) return;
            EditorGUILayout.BeginVertical(Ui.Inset);
            tapIndex = Mathf.Clamp(EditorGUILayout.IntField("次に記録する行", tapIndex + 1) - 1, 0, song.lines.Count);
            tapSnap = EditorGUILayout.Toggle("記録を1/4拍に揃える", tapSnap);
            tapShiftFollowing = EditorGUILayout.Toggle("記録時に後続の行も移動", tapShiftFollowing);
            string label = tapIndex < song.lines.Count ? "今の時刻を記録（T） → " + (tapIndex + 1) + "行目「" + song.lines[tapIndex].text + "」" : "記録完了（行番号を戻すと再記録）";
            using (new EditorGUI.DisabledScope(tapIndex >= song.lines.Count))
                if (GUILayout.Button(label, GUILayout.Height(28))) TapRecord(track);
            GUILayout.Label("Space で再生／停止、T で再生位置を次の行の開始として記録します（歌唱時間は維持・Undo可）。", Ui.Note);
            EditorGUILayout.EndVertical();
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.T && !EditorGUIUtility.editingTextField) { TapRecord(track); e.Use(); }
        }

        void TapRecord(LyricTrack track)
        {
            var song = track.song;
            if (tapIndex < 0 || tapIndex >= song.lines.Count) return;
            float target = Mathf.Max(0f, visualClock.Time - track.timeOffset);
            if (tapSnap && song.bpm > 0)
            {
                float beat = 60f / song.bpm / 4f;
                target = Mathf.Max(0f, song.beatOffset + Mathf.Round((target - song.beatOffset) / beat) * beat);
            }
            float delta = target - song.lines[tapIndex].start;
            int index = tapIndex;
            Undo.IncrementCurrentGroup();
            EditSong(song, "Record and shift lyric timing", () => song.RecordLineTime(index, target, tapShiftFollowing));
            tuneLine = index;
            tapIndex++;
            Say((index + 1) + "行目を " + Clock(target) + " に記録しました。" + (tapShiftFollowing ? "後続も " + delta.ToString("+0.000;-0.000;0.000") + " 秒移動しました。" : "後続の時刻は変更していません。"), MessageType.Info);
        }

        // ---------- 手動仕上げ → 詳細 ----------

        void DrawLineFont(LyricSong song, LyricLine line)
        {
            GUILayout.Space(6);
            GUILayout.Label("この行のフォント", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(visualProposed))
            {
                bool custom = EditorGUILayout.Toggle("この行だけ別フォント", line.customFont);
                if (custom != line.customFont)
                {
                    Undo.RecordObject(song, "Line font");
                    line.customFont = custom;
                    if (custom) { line.useWindowsFont = song.useWindowsFont; line.windowsFont = song.windowsFont; line.font = song.font; }
                    StyleChanged(song);
                }
                if (!line.customFont) { GUILayout.Label("曲の共通フォントを使用（「詳細」ページの「歌詞の共通設定」で変更）", Ui.Note); return; }
                bool windows = line.useWindowsFont; string name = line.windowsFont; Font font = line.font;
                if (LyricSongSettingsGui.DrawFont("line" + tuneTrack + "_" + tuneLine, ref windows, ref name, ref font))
                {
                    Undo.RecordObject(song, "Line font");
                    line.useWindowsFont = windows; line.windowsFont = name; line.font = font;
                    StyleChanged(song);
                }
            }
        }

        // Per-character styles stay a first-class tool (important characters are emphasised one by one); nothing here clears them automatically.
        void DrawCharacterStyleEditor(LyricSong song, LyricLine line)
        {
            GUILayout.Space(6);
            foldCharacterStyle = EditorGUILayout.Foldout(foldCharacterStyle, "文字ごとの設定（重要な文字を個別に強調）", true);
            if (!foldCharacterStyle) return;
            if (visualProposed) { EditorGUILayout.HelpBox("独立プレビューでAI案を仮表示中は調整できません。", MessageType.Info); return; }
            line.SyncCharacters();
            if (line.characters.Count == 0) { GUILayout.Label("この行には文字がありません。", Ui.Note); return; }
            charEditIndex = Mathf.Clamp(charEditIndex, 0, line.characters.Count - 1);
            int columns = Mathf.Max(4, (int)((position.width - 80) / 42));
            for (int row = 0; row < line.characters.Count; row += columns)
            {
                EditorGUILayout.BeginHorizontal();
                for (int i = row; i < Mathf.Min(row + columns, line.characters.Count); i++)
                {
                    var c = line.characters[i];
                    Color previous = GUI.backgroundColor;
                    if (i == charEditIndex) GUI.backgroundColor = new Color(0f, 1f, 1f, 1f);
                    if (GUILayout.Button((string.IsNullOrWhiteSpace(c.character) ? "空" : c.character) + (c.custom ? "◆" : ""), GUILayout.Width(38), GUILayout.Height(28))) { charEditIndex = i; GUI.FocusControl(null); }
                    GUI.backgroundColor = previous;
                }
                EditorGUILayout.EndHorizontal();
            }
            var character = line.characters[charEditIndex];
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("「" + character.character + "」 " + (character.custom ? "◆ 文字別設定（行の演出より優先）" : "行の演出を使用（変更すると文字別設定になります）"), character.custom ? Ui.Changed : Ui.Muted);
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(!character.custom))
                if (GUILayout.Button("この文字を行の設定に戻す", GUILayout.Height(20)))
                {
                    GUI.FocusControl(null);
                    Undo.IncrementCurrentGroup();
                    Undo.RecordObject(song, "Reset character style");
                    character.custom = false;
                    StyleChanged(song);
                }
            EditorGUILayout.EndHorizontal();
            var settings = character.custom ? character.style.Copy() : song.LineStyle(line);
            EditorGUILayout.BeginHorizontal();
            charPreset = EditorGUILayout.Popup("プリセット", Mathf.Clamp(charPreset, 0, LyricSongSettingsGui.PresetNames.Length - 1), LyricSongSettingsGui.PresetNames);
            bool preset = GUILayout.Button("この文字に適用", GUILayout.Width(110));
            EditorGUILayout.EndHorizontal();
            if (preset) LyricSongSettingsGui.ApplyPreset(settings, charPreset);
            if (LyricSongSettingsGui.DrawStyle(settings, ref charSpatialOpen, ref charEffectsOpen) || preset)
            {
                Undo.RecordObject(song, "Edit character style");
                character.custom = true;
                character.style = settings;
                StyleChanged(song);
            }
        }

        // ---------- 詳細 → 高度な設定 ----------

        void DrawSongCommonSettings()
        {
            BeginCard("歌詞の共通設定（フォント・共通値・配置）", "行独自の設定を持たない行が従う値です。優先順位：文字別設定 ＞ 行の設定 ＞ この共通設定。AI適用・手動仕上げで行独自になった行には反映されません。");
            foldSongCommon = EditorGUILayout.Foldout(foldSongCommon, "表示する", true);
            if (!foldSongCommon) { EndCard(); return; }
            var tracks = SongTracks();
            if (tracks.Count == 0) { GUILayout.Label("歌詞トラックがありません。「素材 → トラック管理」で追加してください。", Ui.Note); EndCard(); return; }
            int ti = LyricTrackIndex(tracks);
            DrawLyricTrackChips(tracks);
            var song = performance.tracks[ti].song;
            GUILayout.Label("対象: " + song.name, Ui.Muted);
            using (new EditorGUI.DisabledScope(visualProposed))
            {
                bool windows = song.useWindowsFont; string name = song.windowsFont; Font font = song.font;
                if (LyricSongSettingsGui.DrawFont("common" + ti, ref windows, ref name, ref font))
                {
                    Undo.RecordObject(song, "Song font");
                    song.useWindowsFont = windows; song.windowsFont = name; song.font = font;
                    StyleChanged(song);
                }
                GUILayout.Space(4);
                Undo.RecordObject(song, "Edit song common settings");
                EditorGUI.BeginChangeCheck();
                LyricSongSettingsGui.DrawCommon(song);
                if (EditorGUI.EndChangeCheck()) StyleChanged(song);
            }
            EndCard();
        }

        // ---------- 出力 → 単体LyricSongの出力 ----------

        void DrawLegacyExport()
        {
            BeginCard("単体の歌詞出力（LyricSong 1曲: Prefab ＋ .anim / 厚み付きFBX）", "1トラック分の歌詞を従来形式で出力します。通常は上の統合Prefabを使用してください。");
            foldLegacyExport = EditorGUILayout.Foldout(foldLegacyExport, "表示する", true);
            if (!foldLegacyExport) { EndCard(); return; }
            PollFbxPackage();
            var tracks = SongTracks();
            if (tracks.Count == 0) { GUILayout.Label("歌詞トラックがありません。", Ui.Note); EndCard(); return; }
            int ti = LyricTrackIndex(tracks);
            DrawLyricTrackChips(tracks);
            var song = performance.tracks[ti].song;
            GUILayout.Label("対象: " + song.name, Ui.Muted);

            Undo.RecordObject(song, "Edit lyric export settings");
            EditorGUI.BeginChangeCheck();
            song.divisions = EditorGUILayout.IntSlider("演出メッシュの分割数", song.divisions, 2, 16);
            GUILayout.Label("分割4は分割8の約1/4の頂点数。粒子の細かさも変わります。", Ui.Note);
            song.bakeFPS = EditorGUILayout.IntPopup("アニメーション密度", song.bakeFPS, new[] { "30fps", "60fps" }, new[] { 30, 60 });
            legacyExportFbx = EditorGUILayout.Toggle("厚み付きFBX文字と再生用Prefabも生成", legacyExportFbx);
            if (legacyExportFbx)
            {
                song.fbxThickness = Mathf.Max(0, EditorGUILayout.FloatField("FBXの厚み（mm）", song.fbxThickness * 1000) / 1000);
                song.fbxQuality = EditorGUILayout.IntPopup("FBXの輪郭品質", song.fbxQuality, new[] { "軽量（32）", "標準（64）", "精細（128）" }, new[] { 32, 64, 128 });
            }
            if (EditorGUI.EndChangeCheck()) EditorUtility.SetDirty(song);
            if (GUILayout.Button("PC向け軽量設定（分割4・輪郭32・30fps）"))
            {
                Undo.RecordObject(song, "Light export settings");
                song.divisions = 4; song.fbxQuality = 32; song.bakeFPS = 30;
                EditorUtility.SetDirty(song);
                Say("分割4・輪郭32・30fpsに設定しました。形状変更なので新規生成が必要です。", MessageType.Info);
            }
            if (legacyExportFbx && !LyricTimelineBuilder.FbxAvailable)
                using (new EditorGUI.DisabledScope(fbxPackageRequest != null))
                    if (GUILayout.Button(fbxPackageRequest == null ? "Unity公式FBX Exporterを導入" : "導入中…"))
                        fbxPackageRequest = UnityEditor.PackageManager.Client.Add("com.unity.formats.fbx@5.1.1");
            if (GUILayout.Button("生成する（Prefab ＋ .anim" + (legacyExportFbx ? " ＋ FBX" : "") + "）", GUILayout.Height(30)))
                Guard(delegate
                {
                    AssetDatabase.SaveAssets();
                    string folder = LyricTimelineBuilder.Export(song, legacyExportFbx);
                    Say("生成先：" + folder, MessageType.Info);
                    EditorUtility.RevealInFinder(Path.GetFullPath(folder));
                });
            GUILayout.Label("出力はAssets/LyricLiveGeneratedの新しいフォルダーです。Lyrics.prefabをTimelineに割り当て、Lyrics.animを置きます。行クリップはLines、FBX文字の再生にはLyrics_FBX.prefabを使用します。", Ui.Note);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("アニメーションだけ更新…", "選んだ出力のLyrics.animとLines内を現在の設定で上書きします（FBXは再生成しません）")))
                Guard(delegate
                {
                    string folder = PickAssetsFolder("更新するLyrics.animの出力フォルダー");
                    if (folder == null) return;
                    LyricAnimationUpdate.Run(song, folder);
                    Say("アニメーションを更新しました。Prefab・Timelineの参照はそのまま使えます。", MessageType.Info);
                });
            if (GUILayout.Button(new GUIContent("既存の出力を修復…", "Lyrics.prefabとLetters.fbxがあるフォルダーを選び、Lyrics_FBX.prefabとアニメーションを設定し直します")))
                Guard(delegate
                {
                    string folder = PickAssetsFolder("Lyrics.prefabとLetters.fbxがあるフォルダーを選択");
                    if (folder == null) return;
                    LyricPrefabOutput.Repair(folder);
                    Say("修復しました：" + folder + "/Lyrics_FBX.prefab", MessageType.Info);
                });
            EditorGUILayout.EndHorizontal();
            GUILayout.Label("「アニメーションだけ更新」は出力後に直接編集したアニメーションも置き換えます。文字・フォントの変更は新規生成が必要です。", Ui.Note);
            EndCard();
        }

        static string PickAssetsFolder(string title)
        {
            string chosen = EditorUtility.OpenFolderPanel(title, Application.dataPath + "/LyricLiveGenerated", "");
            if (string.IsNullOrEmpty(chosen)) return null;
            string full = Path.GetFullPath(chosen).Replace('\\', '/'), assets = Path.GetFullPath(Application.dataPath).Replace('\\', '/');
            if (!full.StartsWith(assets + "/", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Assets内のフォルダーを選んでください。");
            return "Assets" + full.Substring(assets.Length);
        }

        void PollFbxPackage()
        {
            if (fbxPackageRequest == null) return;
            try
            {
                if (!fbxPackageRequest.IsCompleted) return;
                var finished = fbxPackageRequest; fbxPackageRequest = null;
                bool ok = finished.Status == UnityEditor.PackageManager.StatusCode.Success;
                Say(ok ? "FBX Exporterを導入しました。" : finished.Error != null && !string.IsNullOrEmpty(finished.Error.message) ? finished.Error.message : "導入結果を取得できません。Package Managerで状態を確認してください。",
                    ok ? MessageType.Info : MessageType.Warning);
            }
            catch (Exception ex) { fbxPackageRequest = null; Say("導入状態を取得できません。Package Managerで確認してください：" + ex.GetBaseException().Message, MessageType.Warning); }
        }
    }
}
