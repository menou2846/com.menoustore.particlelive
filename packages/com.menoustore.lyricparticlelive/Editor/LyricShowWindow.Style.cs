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
        static readonly string[] OrderNames = { "前の文字から", "後ろの文字から" };

        static readonly string[] MotionFields = { "entrance", "enter", "entryDistance", "move", "path", "curveA", "curveB", "radius", "turns", "pathRotation", "pathStrength",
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
            if (StyleGroup("enter", "登場", line, "entrance", "enter", "entryDistance"))
            {
                PopupRow(song, line, "entrance", "登場の動き", CharacterStyle.EntranceNames);
                SliderRow(song, line, "enter", "登場にかかる時間", "秒", .05f, 3f);
                if (entrance == 8 || LyricManualStyle.IsEdited(line, "entryDistance")) SliderRow(song, line, "entryDistance", "バラバラから集まる広がり", "m", 0f, 5f);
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
            if (StyleGroup("stagger", "文字ごとの時間差", line, "stagger", "staggerOrder"))
            {
                SliderRow(song, line, "stagger", "文字ごとの時間差", "秒", 0f, .5f);
                PopupRow(song, line, "staggerOrder", "順番", OrderNames);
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
            GUILayout.Label("フォント・マテリアルはこの画面では変更しません。", Ui.Note);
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
