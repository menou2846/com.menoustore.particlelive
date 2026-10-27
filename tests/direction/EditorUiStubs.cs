// Compile-check stubs for LyricShowWindow ONLY (tests/direction/run.sh builds the window against these, it never runs it).
// Not shipped, and NOT Unity: signatures mirror the subset of the Unity 2022.3 API that the window uses, so type errors and typos are caught under Mono.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Field)] public sealed class SerializeField : Attribute { }
    public sealed class GUILayoutOption { }
    public sealed class GUIStyle { }
    public static class GUI { public static void FocusControl(string name) { } }
    public static class Debug { public static void LogException(Exception e) { } }
    public static class Resources { public static T[] FindObjectsOfTypeAll<T>() where T : Object { return new T[0]; } }
    public static class GUILayout
    {
        public static GUILayoutOption Height(float h) { return null; }
        public static GUILayoutOption Width(float w) { return null; }
        public static GUILayoutOption MinHeight(float h) { return null; }
        public static GUILayoutOption MaxHeight(float h) { return null; }
        public static GUILayoutOption ExpandHeight(bool b) { return null; }
        public static bool Button(string text, params GUILayoutOption[] o) { return false; }
        public static void Label(string text, params GUILayoutOption[] o) { }
        public static void Label(string text, GUIStyle style, params GUILayoutOption[] o) { }
        public static void FlexibleSpace() { }
        public static int Toolbar(int selected, string[] texts) { return selected; }
    }
}

namespace UnityEditor
{
    public enum MessageType { None, Info, Warning, Error }
    [AttributeUsage(AttributeTargets.Method)] public sealed class MenuItem : Attribute { public MenuItem(string path, bool validate, int priority) { } }
    public class EditorWindow : UnityEngine.ScriptableObject
    {
        public Vector2 minSize;
        public static T GetWindow<T>(string title) where T : EditorWindow, new() { return new T(); }
        public void Show() { }
        public void Repaint() { }
    }
    public static class EditorStyles
    {
        public static GUIStyle boldLabel, miniBoldLabel, helpBox, textArea, wordWrappedLabel, wordWrappedMiniLabel;
    }
    public static class EditorGUILayout
    {
        public static Vector2 BeginScrollView(Vector2 p, params GUILayoutOption[] o) { return p; }
        public static void EndScrollView() { }
        public static void HelpBox(string message, MessageType type) { }
        public static bool Foldout(bool foldout, string content, bool toggleOnLabelClick) { return foldout; }
        public static UnityEngine.Object ObjectField(string label, UnityEngine.Object obj, Type objType, bool allowScene) { return obj; }
        public static bool ToggleLeft(string label, bool value) { return value; }
        public static string TextField(string label, string text) { return text; }
        public static string TextArea(string text, params GUILayoutOption[] o) { return text; }
        public static float FloatField(string label, float v) { return v; }
        public static void BeginHorizontal() { }
        public static void EndHorizontal() { }
        public static void BeginVertical(GUIStyle style) { }
        public static void EndVertical() { }
        public static void LabelField(string label, GUIStyle style) { }
        public static void LabelField(string label) { }
        public static void SelectableLabel(string text, GUIStyle style, params GUILayoutOption[] o) { }
    }
    public static class EditorGUI
    {
        public static void BeginChangeCheck() { }
        public static bool EndChangeCheck() { return false; }
        public sealed class DisabledScope : IDisposable { public DisabledScope(bool disabled) { } public void Dispose() { } }
    }
    public static class EditorGUIUtility { public static string systemCopyBuffer; }
    public static class EditorUtility
    {
        public static string OpenFilePanel(string title, string dir, string ext) { return null; }
        public static bool DisplayDialog(string title, string message, string ok, string cancel) { return false; }
        public static void SetDirty(UnityEngine.Object o) { }
    }
    public static class AssetDatabase
    {
        public static string GetAssetPath(UnityEngine.Object o) { return ""; }
        public static string GenerateUniqueAssetPath(string p) { return p; }
        public static void CreateAsset(UnityEngine.Object o, string p) { }
        public static bool DeleteAsset(string p) { return true; }
        public static void SaveAssets() { }
    }
    public static class Undo
    {
        public static Action undoRedoPerformed;
        public static void IncrementCurrentGroup() { }
        public static int GetCurrentGroup() { return 0; }
        public static void RevertAllDownToGroup(int g) { }
        public static void SetCurrentGroupName(string n) { }
        public static void RecordObjects(UnityEngine.Object[] o, string name) { }
    }
}

namespace LyricParticleLive
{
    // The real window (LyricLiveWindow.cs) is not compiled here.
    public class LyricLiveWindow : UnityEditor.EditorWindow
    {
        public LyricSong Song { get { return null; } }
        public object Rig { get { return null; } }
        public void RefreshPreview() { }
    }
}
