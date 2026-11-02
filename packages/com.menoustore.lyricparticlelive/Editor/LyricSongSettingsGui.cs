using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace LyricParticleLive
{
    // Song-wide / per-character setting fields, moved from the retired lyric editor (LyricLiveWindow) so AI Director can draw them.
    // Same fields, ranges and save sequence as before: nothing about the LyricSong data or the builder changes.
    // Callers wrap these in Undo.RecordObject + EditorGUI change checks; the helpers only draw and write the passed values.
    public static class LyricSongSettingsGui
    {
        public static readonly string[] LayoutNames = { "横並び", "円形", "アーチ", "らせん" };
        public static readonly string[] PresetNames = { "3D集合", "曲線", "円軌道", "らせん", "震え", "グリッチ", "ネオン", "背景", "3Dらせん（軸移動）" };
        static readonly string[] FontModes = { "Windowsにインストール済み", "AssetsのTTF / OTF" };

        static string[] installedFonts;
        static bool favoritesOnly;
        static readonly Dictionary<string, string> fontSearches = new Dictionary<string, string>();
        static readonly Dictionary<string, Vector2> fontScrolls = new Dictionary<string, Vector2>();

        // Font picker (installed fonts with search and ★ favorites, or a Font asset). Returns true when the font changed.
        public static bool DrawFont(string key, ref bool windows, ref string fontName, ref Font font)
        {
            bool changed = false;
            bool nextWindows = EditorGUILayout.Popup("フォントの選び方", windows ? 0 : 1, FontModes) == 0;
            if (nextWindows != windows) { windows = nextWindows; changed = true; }
            if (!windows)
            {
                var next = (Font)EditorGUILayout.ObjectField("フォント", font, typeof(Font), false);
                if (next != font) { font = next; changed = true; }
                return changed;
            }
            if (installedFonts == null) installedFonts = LyricTimelineBuilder.InstalledFonts();
            string search; fontSearches.TryGetValue(key, out search);
            Vector2 listScroll; fontScrolls.TryGetValue(key, out listScroll);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("検索", GUILayout.Width(36));
            search = EditorGUILayout.TextField(search ?? "", GUILayout.ExpandWidth(true));
            if (GUILayout.Button("再読込", GUILayout.Width(65))) installedFonts = LyricTimelineBuilder.InstalledFonts();
            EditorGUILayout.EndHorizontal();
            fontSearches[key] = search;
            favoritesOnly = EditorGUILayout.Toggle("★ お気に入りのみ", favoritesOnly);
            var filtered = installedFonts.Where(n => (!favoritesOnly || LyricFontFavorites.Contains(n)) && n.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .OrderByDescending(LyricFontFavorites.Contains).ToArray();
            GUILayout.Label("使用中：" + fontName + " / " + filtered.Length + "件", EditorStyles.miniLabel);
            float height = EditorPrefs.GetFloat("LyricLive.FontListHeight", 280);
            height = EditorGUILayout.Slider("フォント一覧の高さ", height, 150, 500);
            EditorPrefs.SetFloat("LyricLive.FontListHeight", height);
            listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.Height(height));
            var style = new GUIStyle(EditorStyles.miniButton) { alignment = TextAnchor.MiddleLeft, fixedHeight = 25 };
            foreach (string name in filtered)
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button(LyricFontFavorites.Contains(name) ? "★" : "☆", GUILayout.Width(28), GUILayout.Height(25))) LyricFontFavorites.Toggle(name);
                if (GUILayout.Toggle(name == fontName, (name == fontName ? "● " : "   ") + name, style, GUILayout.MinWidth(200)) && name != fontName)
                { fontName = name; GUI.FocusControl(null); changed = true; }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
            fontScrolls[key] = listScroll;
            return changed;
        }

        // The song-wide values every line without its own style follows (the old 共通設定 tab, fonts excluded).
        public static void DrawCommon(LyricSong song)
        {
            song.height = Mathf.Max(.001f, EditorGUILayout.FloatField("共通サイズ（mm）", song.height * 1000) / 1000);
            song.color = EditorGUILayout.ColorField("共通色", song.color);
            song.brightness = Mathf.Max(0, EditorGUILayout.FloatField("明るさ", song.brightness));
            song.entrance = EditorGUILayout.Popup("出現", song.entrance, CharacterStyle.EntranceNames);
            song.exit = EditorGUILayout.Popup("消滅", song.exit, CharacterStyle.ExitNames);
            song.assembleOnEnter = EditorGUILayout.Toggle("粒子の集合を出現に重ねる", song.assembleOnEnter);
            song.scatterWithExit = EditorGUILayout.Toggle("粒子散開を消滅の動きに重ねる", song.scatterWithExit);
            if (song.exit == 9) song.exitDirection = EditorGUILayout.Vector3Field("消滅時の移動量（m）", song.exitDirection);
            song.enter = Mathf.Max(.01f, EditorGUILayout.FloatField("出現時間（秒）", song.enter));
            song.scatterTime = Mathf.Max(.01f, EditorGUILayout.FloatField("消滅時間（秒）", song.scatterTime));
            song.scatterDistance = Mathf.Max(0, EditorGUILayout.FloatField("散る距離（m）", song.scatterDistance));
            song.drift = Mathf.Max(0, EditorGUILayout.FloatField("浮遊（m）", song.drift));
            song.spacing = EditorGUILayout.FloatField("字間（m）", song.spacing);
            song.stagger = Mathf.Max(0, EditorGUILayout.FloatField("文字ごとの時間差（秒）", song.stagger));
            song.staggerOrder = EditorGUILayout.Popup("時間差の順序", song.staggerOrder, LyricMotion.StaggerOrderNames);
            song.layout = EditorGUILayout.Popup("全行の配置", song.layout, LayoutNames);
            if (song.layout != 0)
            {
                song.layoutRadius = Mathf.Max(.01f, EditorGUILayout.FloatField("配置半径（m）", song.layoutRadius));
                song.layoutRotation = EditorGUILayout.Vector3Field("配置面の角度", song.layoutRotation);
            }
            song.position = EditorGUILayout.Vector3Field("全体の位置", song.position);
            song.rotation = EditorGUILayout.Vector3Field("全体の角度", song.rotation);
        }

        public static void ApplyPreset(CharacterStyle s, int preset)
        {
            if (preset == 0) s.entrance = 8;
            else if (preset == 1) { s.path = 1; s.move = new Vector3(.6f, 0, .6f); }
            else if (preset == 2) s.path = 2;
            else if (preset == 3) { s.path = 3; s.move = new Vector3(0, 0, 1); }
            else if (preset == 4) s.jitter = .02f;
            else if (preset == 5) s.glitch = .65f;
            else if (preset == 6) s.entrance = 13;
            else if (preset == 7) s.background = true;
            else if (preset == 8) { s.path = LyricMotion.PathHelix; s.move = new Vector3(0, 0, 1); s.radius = .3f; s.turns = 2; s.pathStrength = 1; }
        }

        // Full CharacterStyle editor (used for a single character's own style). Returns true when a value changed.
        public static bool DrawStyle(CharacterStyle s, ref bool spatialOpen, ref bool effectsOpen)
        {
            EditorGUI.BeginChangeCheck();
            s.height = Mathf.Max(.001f, EditorGUILayout.FloatField("サイズ（mm）", s.height * 1000) / 1000);
            s.proportions = EditorGUILayout.Vector2Field("横 / 縦の倍率", s.proportions);
            s.color = EditorGUILayout.ColorField("色", s.color);
            s.brightness = Mathf.Max(0, EditorGUILayout.FloatField("明るさ", s.brightness));
            s.offset = EditorGUILayout.Vector3Field("配置のずれ（m）", s.offset);
            s.rotation = EditorGUILayout.Vector3Field("角度（度）", s.rotation);
            s.entrance = EditorGUILayout.Popup("出現", s.entrance, CharacterStyle.EntranceNames);
            s.exit = EditorGUILayout.Popup("消滅", s.exit, CharacterStyle.ExitNames);
            s.assembleOnEnter = EditorGUILayout.Toggle("粒子の集合を出現に重ねる", s.assembleOnEnter);
            s.scatterWithExit = EditorGUILayout.Toggle("粒子散開を消滅の動きに重ねる", s.scatterWithExit);
            if (s.exit == 9) s.exitDirection = EditorGUILayout.Vector3Field("消滅時の移動量（m）", s.exitDirection);
            s.enter = Mathf.Max(.01f, EditorGUILayout.FloatField("出現時間（秒）", s.enter));
            s.delay = EditorGUILayout.FloatField("開始のずれ（秒）", s.delay);
            s.endOffset = EditorGUILayout.FloatField("消滅開始のずれ（秒）", s.endOffset);
            s.move = EditorGUILayout.Vector3Field("表示中の移動量（m）", s.move);
            s.drift = Mathf.Max(0, EditorGUILayout.FloatField("浮遊（m）", s.drift));
            s.scatterTime = Mathf.Max(.01f, EditorGUILayout.FloatField("消滅時間（秒）", s.scatterTime));
            s.scatterDistance = Mathf.Max(0, EditorGUILayout.FloatField("散る距離（m）", s.scatterDistance));
            spatialOpen = EditorGUILayout.Foldout(spatialOpen, "3Dの軌道", true);
            if (spatialOpen)
            {
                s.path = EditorGUILayout.Popup("移動経路", s.path, new[] { "直線", "ベジェ曲線", "円軌道", "らせん", "3Dらせん（移動方向を軸に回る）" });
                if (s.path == 1) { s.curveA = EditorGUILayout.Vector3Field("開始側の曲がり", s.curveA); s.curveB = EditorGUILayout.Vector3Field("終了側の曲がり", s.curveB); }
                if (s.path >= 2)
                {
                    s.radius = Mathf.Max(0, EditorGUILayout.FloatField("軌道半径（m）", s.radius));
                    s.turns = EditorGUILayout.FloatField("周回数", s.turns);
                    if (s.path < LyricMotion.PathHelix) s.pathRotation = EditorGUILayout.Vector3Field("軌道面の角度", s.pathRotation);
                }
                if (s.path == LyricMotion.PathHelix) s.pathStrength = Mathf.Clamp(EditorGUILayout.Slider("動きの強さ（半径に掛ける）", s.pathStrength, 0, 5), 0, 5);
                s.entryDistance = Mathf.Max(0, EditorGUILayout.FloatField("3D集合の広がり（m）", s.entryDistance));
            }
            effectsOpen = EditorGUILayout.Foldout(effectsOpen, "震え・色ズレ・歪み・背景", true);
            if (effectsOpen)
            {
                s.jitter = Mathf.Max(0, EditorGUILayout.FloatField("震えの幅（m）", s.jitter));
                s.frequency = EditorGUILayout.Slider("震えの速さ", s.frequency, .1f, 15);
                s.glitch = EditorGUILayout.Slider("グリッチ", s.glitch, 0, 1);
                s.warp = EditorGUILayout.Slider("歪み", s.warp, 0, 1);
                s.background = EditorGUILayout.Toggle("矩形背景", s.background);
                if (s.background) s.backgroundColor = EditorGUILayout.ColorField("背景色", s.backgroundColor);
            }
            return EditorGUI.EndChangeCheck();
        }
    }
}
