using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // AI Director 手動仕上げ Phase 2: 動き / 見た目 / 粒子 tabs edit the selected line's own direction values.
    // Every edit goes through LyricManualStyle (per-field record of the AI baseline, same freeze as the AI apply) and lands in
    // the fields LyricTimelineBuilder already reads, so the detached preview (rebuilt in place from the dirty count) and the
    // exported clips show the same thing. Particle Fusion is performance-wide and is only shown here, never edited per line.
    public sealed partial class LyricShowWindow
    {
        static readonly string[] PathNames = { "直線", "ベジェ曲線", "円軌道", "らせん", "3Dらせん（移動方向を軸に回る）" };
        static readonly string[] OrderNames = { "前の文字から", "後ろの文字から", "中央の文字から外へ", "両端の文字から中央へ" };
        // Motion Engine 2.0: one-click start positions of the fly-in (relative to the rest position; +x = audience right, +y = up, +z = away from the audience)
        static readonly string[] FlyPresetNames = { "左の遠方", "右の遠方", "上から", "下から", "奥から", "手前から", "左上の奥", "右上の奥" };
        static readonly Vector3[] FlyPresets = { new Vector3(-4, 0, 0), new Vector3(4, 0, 0), new Vector3(0, 3, 0), new Vector3(0, -2.5f, 0), new Vector3(0, 0, 6), new Vector3(0, 0, -2), new Vector3(-3, 2, 3), new Vector3(3, 2, 3) };

        static readonly string[] MotionFields = { "entrance", "enter", "entryDistance", "entryOffset", "entrySpin", "entryScale", "enterEase", "exitEase", "pulseAt", "pulseTime", "pulseScale", "exitStagger", "move", "path", "curveA", "curveB", "radius", "turns", "pathRotation", "pathStrength",
            "stagger", "staggerOrder", "drift", "jitter", "frequency", "glitch", "warp", "exit", "exitDirection" };
        static readonly string[] LookFields = { "height", "proportions", "spacing", "offset", "rotation", "color", "brightness", "background", "backgroundColor" };
        static readonly string[] ParticleFields = { "scatterWithExit", "assembleOnEnter", "scatterDistance", "scatterTime" };

        [SerializeField] List<string> openStyleGroups = new List<string> { "enter", "path", "exit", "text", "place", "color", "particleBase", "particleSpread", "particleVanish" };
        [NonSerialized] LyricSong pendingStyleSave;

        // ---------- tabs ----------

        void DrawMotionTab(LyricTrack track, LyricLine line)
        {
            var song = track.song;
            if (!StyleHeader(song, line, MotionFields, "動き")) return;
            int entrance = LyricManualStyle.Get<int>(song, line, "entrance");
            if (StyleGroup("enter", "登場", line, "entrance", "enter", "entryDistance", "entryOffset", "enterEase", "entrySpin", "entryScale"))
            {
                PopupRow(song, line, "entrance", "登場の動き", CharacterStyle.EntranceNames);
                SliderRow(song, line, "enter", "登場にかかる時間", "秒", .05f, 3f);
                PopupRow(song, line, "enterEase", "動き方（イージング）", LyricMotion.EnterEaseNames);
                if (entrance == 8 || LyricManualStyle.IsEdited(line, "entryDistance")) SliderRow(song, line, "entryDistance", "バラバラから集まる広がり", "m", 0f, 5f);
                if (entrance == LyricMotion.EntranceFly)
                {
                    // Motion Engine 2.0: free 3D fly-in. Basic = where it starts; details = size / spin at the start.
                    VectorRow(song, line, "entryOffset", "飛来の開始位置（静止位置から）", "m");
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.Label("方向のプリセット", Ui.PropLabel, GUILayout.Width(190));
                    int pick = EditorGUILayout.Popup(-1, FlyPresetNames);
                    EditorGUILayout.EndHorizontal();
                    if (pick >= 0) EditStyle(song, "entryOffset", FlyPresets[pick]);
                    var off = LyricManualStyle.Get<Vector3>(song, line, "entryOffset"); float en = LyricManualStyle.Get<float>(song, line, "enter");
                    float speed = off.magnitude / Mathf.Max(.01f, en);
                    GUILayout.Label("移動距離 " + F(off.magnitude) + " m ／ 平均速度 約 " + F(speed) + " m/秒" + (speed > LyricDirectionSchema.ComfortEntrySpeed ? "（速すぎます。VRでは " + F(LyricDirectionSchema.ComfortEntrySpeed) + " m/秒以下が目安）" : ""), speed > LyricDirectionSchema.ComfortEntrySpeed ? Ui.Changed : Ui.Note);
                    if (StyleGroup("enterDetail", "飛来の詳細（大きさ・回転）", line, "entryScale", "entrySpin"))
                    {
                        SliderRow(song, line, "entryScale", "開始時の大きさ", "倍", .05f, 3f);
                        VectorRow(song, line, "entrySpin", "開始時の追加の回転", "度");
                        EndStyleGroup();
                    }
                    GUILayout.Label("+x = 観客から見て右　+y = 上　+z = 奥。GPU出力（独立プレビュー・統合Prefab）で再生されます。", Ui.Note);
                }
                EndStyleGroup();
            }
            int path = LyricManualStyle.Get<int>(song, line, "path");
            if (StyleGroup("path", "移動・軌道", line, "move", "path", "curveA", "curveB", "radius", "turns", "pathRotation", "pathStrength"))
            {
                VectorRow(song, line, "move", "表示中の移動量", "m");
                PopupRow(song, line, "path", "移動経路", PathNames);
                if (path == 1) { VectorRow(song, line, "curveA", "開始側の曲がり", "m"); VectorRow(song, line, "curveB", "終了側の曲がり", "m"); }
                if (path >= 2) { SliderRow(song, line, "radius", "軌道半径", "m", 0f, 3f); SliderRow(song, line, "turns", "周回数", "回", -10f, 10f); }
                if (path == 2 || path == 3) VectorRow(song, line, "pathRotation", "軌道面の角度", "度");
                if (path == LyricMotion.PathHelix) SliderRow(song, line, "pathStrength", "動きの強さ（半径に掛ける）", "倍", 0f, 5f);
                EndStyleGroup();
            }
            if (StyleGroup("stagger", "文字ごとの時間差", line, "stagger", "staggerOrder", "exitStagger"))
            {
                SliderRow(song, line, "stagger", "登場の時間差", "秒", 0f, .5f);
                PopupRow(song, line, "staggerOrder", "順番（登場・退場）", OrderNames);
                SliderRow(song, line, "exitStagger", "退場の時間差", "秒", 0f, .3f);
                EndStyleGroup();
            }
            if (StyleGroup("pulse", "保持中の強調（1回だけ拡大して戻る）", line, "pulseAt", "pulseTime", "pulseScale"))
            {
                SliderRow(song, line, "pulseTime", "強調の長さ（0 = なし）", "秒", 0f, 1.5f);
                SliderRow(song, line, "pulseAt", "現れてから強調までの時間", "秒", 0f, 6f);
                SliderRow(song, line, "pulseScale", "最大の大きさ", "倍", .8f, 1.6f);
                EndStyleGroup();
            }
            if (StyleGroup("wobble", "ゆれ・震え・歪み", line, "drift", "jitter", "frequency", "glitch", "warp"))
            {
                SliderRow(song, line, "drift", "浮遊", "m", 0f, .5f);
                SliderRow(song, line, "jitter", "震えの幅", "m", 0f, .2f);
                SliderRow(song, line, "frequency", "震えの速さ", "回/秒", .1f, 15f);
                SliderRow(song, line, "glitch", "グリッチ", "0〜1", 0f, 1f);
                SliderRow(song, line, "warp", "歪み", "0〜1", 0f, 1f);
                EndStyleGroup();
            }
            int exit = LyricManualStyle.Get<int>(song, line, "exit");
            if (StyleGroup("exit", "退場", line, "exit", "exitDirection"))
            {
                PopupRow(song, line, "exit", "退場の動き", CharacterStyle.ExitNames);
                PopupRow(song, line, "exitEase", "動き方（イージング）", LyricMotion.ExitEaseNames);
                if (exit == 9 || LyricManualStyle.IsEdited(line, "exitDirection")) VectorRow(song, line, "exitDirection", "退場時の移動量", "m");
                GUILayout.Label("退場にかかる時間は「粒子 → 消滅」の「消えるまでの時間」です。", Ui.Note);
                EndStyleGroup();
            }
        }

        void DrawLookTab(LyricTrack track, LyricLine line)
        {
            var song = track.song;
            if (!StyleHeader(song, line, LookFields, "見た目")) return;
            if (StyleGroup("text", "文字", line, "height", "proportions", "spacing"))
            {
                SliderRow(song, line, "height", "文字サイズ", "m", .02f, 1f);
                Vector2Row(song, line, "proportions", "横 / 縦の倍率", "倍");
                SliderRow(song, line, "spacing", "文字間隔", "m", -.1f, .3f);
                EndStyleGroup();
            }
            if (StyleGroup("place", "配置", line, "offset", "rotation"))
            {
                VectorRow(song, line, "offset", "位置のずれ", "m");
                VectorRow(song, line, "rotation", "回転", "度");
                EndStyleGroup();
            }
            if (StyleGroup("color", "色・発光", line, "color", "brightness"))
            {
                ColorRow(song, line, "color", "文字色（A = 不透明度）", false);
                SliderRow(song, line, "brightness", "発光強度", "倍", 0f, 10f);
                var c = LyricManualStyle.Get<Color>(song, line, "color");
                float b = LyricManualStyle.Get<float>(song, line, "brightness");
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label("出力される色（HDR）", Ui.PropLabel, GUILayout.Width(170));
                Rect sw = GUILayoutUtility.GetRect(48f, 16f, GUILayout.Width(48), GUILayout.Height(16));
                if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(sw, new Color(Mathf.Clamp01(c.r * b), Mathf.Clamp01(c.g * b), Mathf.Clamp01(c.b * b), 1f));
                GUILayout.Label("RGB × " + F(b) + " = (" + F(c.r * b) + ", " + F(c.g * b) + ", " + F(c.b * b) + ")　不透明度 " + F(c.a), Ui.Note);
                EditorGUILayout.EndHorizontal();
                EndStyleGroup();
            }
            if (StyleGroup("back", "背景", line, "background", "backgroundColor"))
            {
                ToggleRow(song, line, "background", "矩形背景");
                if (LyricManualStyle.Get<bool>(song, line, "background") || LyricManualStyle.IsEdited(line, "backgroundColor")) ColorRow(song, line, "backgroundColor", "背景色", false);
                EndStyleGroup();
            }
            DrawGlyphLookGroup();
            GUILayout.Label("フォント・マテリアルはこの画面では変更しません。", Ui.Note);
        }

        // ---------- 3.0: readable glyphs (Visual settings of this line: core / glow / sharpness, and the atlas resolution) ----------
        static readonly string[] GlyphStyleNames = { "通常（発光なし）", "発光（Glow）", "輪郭（Outline）", "輪郭 + 発光" };
        static readonly string[] GlyphPixelNames = { "標準 64px（従来どおり）", "高精細 96px", "高精細 128px（大きな文字向け）", "最高 192px（文字数が少ない曲向け）" };
        static readonly int[] GlyphPixelValues = { 0, 96, 128, 192 };

        void DrawGlyphLookGroup()
        {
            bool open = openStyleGroups.Contains("glyphLook");
            bool next = EditorGUILayout.Foldout(open, "文字の芯と発光（GPU出力）", true);
            if (next != open) { if (next) openStyleGroups.Add("glyphLook"); else openStyleGroups.Remove("glyphLook"); }
            if (!next) return;
            EditorGUILayout.BeginVertical(Ui.Inset);
            if (!visual)
            {
                EditorGUILayout.HelpBox("Visual設定がありません。AI案の適用で作成されます。手動で使う場合は、下のボタンでこの曲用のVisual設定を作成します。", MessageType.Info);
                if (GUILayout.Button("この曲のVisual設定を作成", GUILayout.Width(220))) Guard(CreateVisualSettings);
                EditorGUILayout.EndVertical();
                return;
            }
            var e = visual.Find(tuneTrack, tuneLine);
            var v = e ?? LyricVisualSettings.NewLine(tuneTrack, tuneLine);
            GUILayout.Label("文字本体（芯）はくっきり、光は周囲（Glow）に。独立プレビューの「GPU」表示と統合Prefabに反映されます。", Ui.Note);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("プリセット", Ui.PropLabel, GUILayout.Width(190));
            if (GUILayout.Button(new GUIContent("読みやすい文字", "曲名・演者名・大きな文字・白い文字向け。芯はHDRにせず、輪郭をシャープに"))) EditVisual("Readable glyph look", x => { x.style = LyricGlyphStyle.Glow; x.sharpness = .7f; x.bodyLimit = 1f; x.core = 1f; x.coreWhite = 0f; x.glow = .6f; x.halo = 1f; x.haloWidth = .22f; });
            if (GUILayout.Button(new GUIContent("幻想的な発光", "静かな場面・余韻向け。やわらかく広い光"))) EditVisual("Dreamy glyph look", x => { x.style = LyricGlyphStyle.Glow; x.sharpness = .3f; x.bodyLimit = 1.25f; x.core = 1f; x.glow = 1.2f; x.halo = 1f; x.haloWidth = .4f; });
            if (GUILayout.Button(new GUIContent("強い演出用HDR", "短い見せ場向け。Bloomの強いワールドでは輪郭が白く飛びます"))) EditVisual("HDR glyph look", x => { x.style = LyricGlyphStyle.Glow; x.sharpness = .5f; x.bodyLimit = 0f; x.core = 2.5f; x.glow = 1.2f; x.halo = 1f; x.haloWidth = .3f; });
            EditorGUILayout.EndHorizontal();

            EditorGUI.BeginChangeCheck();
            int style = EditorGUILayout.Popup("表示スタイル", (int)v.style, GlyphStyleNames);
            float sharp = EditorGUILayout.Slider(new GUIContent("輪郭のシャープさ", "大きく表示する文字のぼやけを抑えます。0 = 従来どおり"), v.sharpness, 0f, 1f);
            float limit = EditorGUILayout.Slider(new GUIContent("文字本体の明るさ上限", "0 = 無制限。1 前後にすると、強いBloomでも文字の形が残ります（0.25刻み）"), v.bodyLimit, 0f, LyricVisualParams.MaxBodyLimit);
            float core = EditorGUILayout.Slider(new GUIContent("Core（芯のHDR倍率）", "1 を超えると文字本体がBloomに乗ります"), v.core, 0f, LyricVisualParams.MaxCore);
            float white = EditorGUILayout.Slider(new GUIContent("芯を白へ寄せる量", "色付きの文字の中心を白くします"), v.coreWhite, 0f, 1f);
            float glow = EditorGUILayout.Slider(new GUIContent("Glow（周囲の光の強さ）", "発光スタイルのときに使われます"), v.glow, 0f, LyricVisualParams.MaxGlow);
            float width = EditorGUILayout.Slider(new GUIContent("光の広がり（文字の高さ比）", "Halo Width"), v.haloWidth, 0f, LyricVisualParams.MaxHaloWidth);
            if (EditorGUI.EndChangeCheck())
            {
                limit = Mathf.Round(limit * 4) / 4f;
                EditVisual("Edit glyph look", x => { x.style = (LyricGlyphStyle)style; x.sharpness = sharp; x.bodyLimit = limit; x.core = core; x.coreWhite = white; x.glow = glow; x.haloWidth = width; });
            }
            var lookSong = performance.tracks[tuneTrack].song; var lookLine = lookSong.lines[tuneLine];
            var st = LyricManualStyle.Get<Color>(lookSong, lookLine, "color");
            float br = LyricManualStyle.Get<float>(lookSong, lookLine, "brightness");
            float peak = Mathf.Max(st.r, Mathf.Max(st.g, st.b)) * br * Mathf.Max(1f, v.core);
            if (peak > 1.05f && v.bodyLimit <= 0f)
                EditorGUILayout.HelpBox("この行の文字本体はHDR（最大 約 " + F(peak) + "）です。Bloomのあるワールドでは輪郭が白く飛ぶことがあります。読みやすさを優先する行は「文字本体の明るさ上限」を 1 前後にしてください。", MessageType.Warning);
            using (new EditorGUI.DisabledScope(e == null))
                if (GUILayout.Button("この行の発光設定を消す（従来の描画に戻す）", GUILayout.Width(300))) { Undo.RecordObject(visual, "Clear glyph look"); visual.lines.Remove(e); VisualEdited(); }

            GUILayout.Space(4);
            // The whole show: the size the glyphs are drawn into the atlas at. Not a per-line value.
            int cur = System.Array.IndexOf(GlyphPixelValues, visual.glyphPixels); if (cur < 0) cur = visual.glyphPixels <= 64 ? 0 : visual.glyphPixels <= 96 ? 1 : visual.glyphPixels <= 128 ? 2 : 3;
            int pick = EditorGUILayout.Popup("文字の解像度（曲全体）", cur, GlyphPixelNames);
            GUILayout.Label("大きく表示する曲名・演者名がぼやける場合に上げます。文字テクスチャのメモリは 96px で約2.3倍、128px で約4倍、192px で約9倍です。", Ui.Note);
            if (pick != cur) { Undo.RecordObject(visual, "Glyph resolution"); visual.glyphPixels = GlyphPixelValues[pick]; VisualEdited(); }
            if (visual.glyphPixels > 64) GUILayout.Label("解像度 " + visual.GlyphPixels + "px: 文字テクスチャが大きくなります。文字の種類が多い曲では、出力時に「フォントのテクスチャに収まりません」と出ることがあります（その場合は下げてください）。", Ui.Note);
            EditorGUILayout.EndVertical();
        }

        void EditVisual(string undoName, Action<LyricLineVisual> change)
        {
            Undo.RecordObject(visual, undoName);
            var e = visual.Find(tuneTrack, tuneLine);
            if (e == null) { e = LyricVisualSettings.NewLine(tuneTrack, tuneLine); visual.lines.Add(e); }
            change(e);
            VisualEdited();
        }

        void VisualEdited()
        {
            EditorUtility.SetDirty(visual);
            CheckStale();
            if (visualPrepared && !visualProposed) RestoreCurrentVisual(visualClock.Time, visualClock.IsPlaying);
            RepaintBoth();
        }

        void CreateVisualSettings()
        {
            string path = AssetDatabase.GenerateUniqueAssetPath(AssetFolder() + "/ShowVisualSettings.asset");
            var created = ScriptableObject.CreateInstance<LyricVisualSettings>();
            created.performance = performance; created.typography = typography;
            AssetDatabase.CreateAsset(created, path);
            visual = created;
            AssetDatabase.SaveAssets();
            SaveDraft();
            Say("Visual設定を作成して割り当てました: " + path, MessageType.Info);
        }

        void DrawParticleTab(LyricTrack track, LyricLine line)
        {
            var song = track.song;
            if (StyleHeader(song, line, ParticleFields, "粒子"))
            {
                if (StyleGroup("particleBase", "基本（この行の文字の粒子化）", line, "scatterWithExit", "assembleOnEnter"))
                {
                    ToggleRow(song, line, "scatterWithExit", "退場時に粒子へ散る");
                    ToggleRow(song, line, "assembleOnEnter", "登場時に粒子から集合");
                    if (LyricManualStyle.Get<int>(song, line, "exit") == 0) GUILayout.Label("退場の動きが「粒子に散る」のため、退場時は常に粒子へ散ります。", Ui.Note);
                    EndStyleGroup();
                }
                if (StyleGroup("particleSpread", "広がり", line, "scatterDistance"))
                {
                    SliderRow(song, line, "scatterDistance", "散る距離", "m", 0f, 3f);
                    EndStyleGroup();
                }
                if (StyleGroup("particleVanish", "消滅", line, "scatterTime"))
                {
                    SliderRow(song, line, "scatterTime", "消えるまでの時間（退場の長さ）", "秒", .05f, 5f);
                    EndStyleGroup();
                }
            }
            GUILayout.Space(6);
            EditorGUILayout.BeginVertical(Ui.Inset);
            GUILayout.Label("曲全体の粒子（Particle Fusion）", Ui.RowLabel);
            Prop("設定アセット", fusion ? fusion.name : "未保存（既定プリセットを使用）");
            GUILayout.Label("粒子量・粒子サイズ・粒子色・速度などは Performance 全体の設定です。行ごとには変えられないため、この画面では変更しません。", Ui.Note);
            EditorGUILayout.EndVertical();
        }

        // ---------- per-character overrides ----------

        static string OverrideText(LyricManualStyle.CharacterOverride o)
        {
            string fields = o.Fields.Count == 0 ? "行と同じ値" : string.Join(", ", o.Fields.Take(6).ToArray()) + (o.Fields.Count > 6 ? " ほか" + (o.Fields.Count - 6) : "");
            return "「" + o.Char + "」(" + (o.Index + 1) + "文字目): " + fields;
        }

        // Shown under the line text when old per-character styles override the line's direction.
        void DrawCharacterOverrideNotice(LyricSong song, LyricLine line)
        {
            var overrides = LyricManualStyle.CharacterOverrides(song, line);
            if (overrides.Count == 0) return;
            EditorGUILayout.BeginVertical(Ui.Inset);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("◆ 文字別設定が " + overrides.Count + " 文字にあります（行の演出より優先されます）", string.Join("\n", overrides.Select(OverrideText).ToArray())), Ui.Changed);
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(visualProposed))
                if (GUILayout.Button(new GUIContent("この行の文字別設定をクリア", "行の演出・タイミングは残し、文字ごとの上書きだけを外します（Undo可）"), GUILayout.Height(20)))
                    ClearCharacterOverrides(song, tuneLine, overrides);
            EditorGUILayout.EndHorizontal();
            foreach (var o in overrides.Take(4)) GUILayout.Label(OverrideText(o), Ui.Note);
            if (overrides.Count > 4) GUILayout.Label("ほか " + (overrides.Count - 4) + " 文字（詳細タブに一覧）", Ui.Note);
            EditorGUILayout.EndVertical();
        }

        void ClearCharacterOverrides(LyricSong song, int index, List<LyricManualStyle.CharacterOverride> overrides)
        {
            GUI.FocusControl(null);
            string chars = string.Join("", overrides.Select(o => o.Char).ToArray());
            if (!EditorUtility.DisplayDialog("文字別設定をクリア", "行 " + (index + 1) + " の文字別設定（" + overrides.Count + " 文字: " + chars + "）を外し、行の演出にそろえます。\n行の演出・タイミング・歌詞は変わりません。Undoで戻せます。", "クリア", "キャンセル")) return;
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(song, "Clear per-character styles");
            int cleared;
            try { cleared = LyricManualStyle.ClearCharacterStyles(song, index); }
            catch (InvalidOperationException ex) { Say(ex.Message, MessageType.Warning); return; }
            EditorUtility.SetDirty(song);
            AssetDatabase.SaveAssetIfDirty(song);
            CheckStale();
            // Refresh the current-direction preview in place (same as the timing tab).
            if (visualPrepared && !visualProposed) RestoreCurrentVisual(visualClock.Time, visualClock.IsPlaying);
            if (visualDirty.ContainsKey(song)) visualDirty[song] = EditorUtility.GetDirtyCount(song);
            Say("行 " + (index + 1) + " の文字別設定を " + cleared + " 文字クリアしました（Undo可）。", MessageType.Info);
            RepaintBoth();
        }

        // ---------- layout pieces ----------

        // Tab header: the edit lock while an AI proposal is previewed, the count of hand-edited fields, and "reset this tab".
        bool StyleHeader(LyricSong song, LyricLine line, string[] fields, string tabName)
        {
            if (visualProposed)
            {
                EditorGUILayout.HelpBox("独立プレビューでAI案を仮表示中は調整できません。AI案を適用してから、独立プレビューで「現在の演出を表示」にしてください。", MessageType.Info);
                return false;
            }
            int edited = fields.Count(n => LyricManualStyle.IsEdited(line, n));
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(edited == 0 ? "手動変更なし（AI適用時の値）" : "● 手動変更 " + edited + " 項目", edited == 0 ? Ui.Muted : Ui.Changed);
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(edited == 0))
                if (GUILayout.Button(new GUIContent("「" + tabName + "」をAI適用時の値へ戻す", "このタブで手動変更した項目だけを戻します（Undo可）"), GUILayout.Height(20)))
                    ResetStyles(song, fields);
            EditorGUILayout.EndHorizontal();
            int custom = LyricManualStyle.CharacterOverrideCount(line);
            if (custom > 0) GUILayout.Label("文字別設定のある " + custom + " 文字には、ここでの変更は反映されません（上の「文字別設定をクリア」で行の設定にそろえられます）。", Ui.Note);
            GUILayout.Space(2);
            return true;
        }

        bool StyleGroup(string key, string title, LyricLine line, params string[] fields)
        {
            int edited = fields.Count(n => LyricManualStyle.IsEdited(line, n));
            bool open = openStyleGroups.Contains(key);
            bool next = EditorGUILayout.Foldout(open, title + (edited > 0 ? "　● " + edited : ""), true);
            if (next != open) { if (next) openStyleGroups.Add(key); else openStyleGroups.Remove(key); }
            if (!next) return false;
            EditorGUILayout.BeginVertical(Ui.Inset);
            return true;
        }
        static void EndStyleGroup() { EditorGUILayout.EndVertical(); GUILayout.Space(2); }

        // label (● = edited, tooltip = AI value) | control | ↺ (back to the AI value of this field only)
        void StyleRow(LyricSong song, LyricLine line, string name, string label, string unit, Func<object, object> control)
        {
            var f = LyricManualStyle.Field(name);
            object value = LyricManualStyle.Get(song, line, f);
            bool edited = LyricManualStyle.IsEdited(line, name);
            string ai = edited ? "AI適用時の値: " + Show(LyricManualStyle.Baseline(song, line, name)) : "AI適用時の値のまま";
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent((edited ? "● " : "") + label + (unit.Length > 0 ? "（" + unit + "）" : ""), ai), edited ? Ui.Changed : Ui.PropLabel, GUILayout.Width(190));
            EditorGUI.BeginChangeCheck();
            object next = control(value);
            bool changed = EditorGUI.EndChangeCheck();
            using (new EditorGUI.DisabledScope(!edited))
                if (GUILayout.Button(new GUIContent("↺", edited ? "AI適用時の値（" + Show(LyricManualStyle.Baseline(song, line, name)) + "）へ戻す" : "手動変更なし"), GUILayout.Width(24)))
                { ResetStyles(song, new[] { name }); changed = false; }
            EditorGUILayout.EndHorizontal();
            if (changed && !Equals(next, value)) EditStyle(song, name, next);
        }

        void SliderRow(LyricSong song, LyricLine line, string name, string label, string unit, float min, float max)
        {
            StyleRow(song, line, name, label, unit, v =>
            {
                float x = (float)v;
                // The slider range is a comfortable range; an AI value outside it widens it instead of being clamped.
                return EditorGUILayout.Slider(x, Mathf.Min(min, x), Mathf.Max(max, x));
            });
        }
        void PopupRow(LyricSong song, LyricLine line, string name, string label, string[] names)
        { StyleRow(song, line, name, label, "", v => EditorGUILayout.Popup((int)v, names)); }
        void ToggleRow(LyricSong song, LyricLine line, string name, string label)
        { StyleRow(song, line, name, label, "", v => EditorGUILayout.Toggle((bool)v)); }
        void VectorRow(LyricSong song, LyricLine line, string name, string label, string unit)
        { StyleRow(song, line, name, label, unit, v => EditorGUILayout.Vector3Field("", (Vector3)v)); }
        void Vector2Row(LyricSong song, LyricLine line, string name, string label, string unit)
        { StyleRow(song, line, name, label, unit, v => EditorGUILayout.Vector2Field("", (Vector2)v)); }
        void ColorRow(LyricSong song, LyricLine line, string name, string label, bool hdr)
        { StyleRow(song, line, name, label, "", v => EditorGUILayout.ColorField(GUIContent.none, (Color)v, true, true, hdr)); }

        static string Show(object v)
        {
            if (v is float) return F((float)v);
            if (v is bool) return (bool)v ? "オン" : "オフ";
            if (v is Vector2) { var a = (Vector2)v; return "(" + F(a.x) + ", " + F(a.y) + ")"; }
            if (v is Vector3) return V((Vector3)v);
            if (v is Color) { var c = (Color)v; return "RGBA(" + F(c.r) + ", " + F(c.g) + ", " + F(c.b) + ", " + F(c.a) + ")"; }
            return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }

        // ---------- edits (Undo; saved once the mouse is released) ----------

        void EditStyle(LyricSong song, string name, object value)
        {
            try
            {
                // A slider drag records into the same Undo group (Unity groups everything until the next mouse down).
                Undo.RecordObject(song, "Edit line " + name);
                LyricManualStyle.Set(song, tuneLine, name, value);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                Say(ex.Message, MessageType.Warning);
                return;
            }
            StyleChanged(song);
        }

        void ResetStyles(LyricSong song, IEnumerable<string> names)
        {
            GUI.FocusControl(null);
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(song, "Reset line style to AI values");
            var failed = LyricManualStyle.ResetMany(song, tuneLine, names);
            if (failed.Count > 0) Say("タイミング調整と両立しないため戻せなかった項目: " + string.Join(", ", failed.ToArray()) + "（先にタイミングを戻してください）", MessageType.Warning);
            else Say("行 " + (tuneLine + 1) + " をAI適用時の値へ戻しました（Undo可）。", MessageType.Info);
            StyleChanged(song);
        }

        void StyleChanged(LyricSong song)
        {
            EditorUtility.SetDirty(song);   // the preview is rebuilt in place from the dirty count (keeps time and playback)
            pendingStyleSave = song;
            RepaintBoth();
        }

        // Called from the update loop: save after the slider / field is released, not on every drag step.
        void FlushStyleSave()
        {
            if (!pendingStyleSave || GUIUtility.hotControl != 0) return;
            var song = pendingStyleSave;
            pendingStyleSave = null;
            AssetDatabase.SaveAssetIfDirty(song);
            CheckStale();
        }
    }
}
