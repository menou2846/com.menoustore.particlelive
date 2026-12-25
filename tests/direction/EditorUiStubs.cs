// Compile-check stubs for AI Director and Motion Knowledge Library EditorWindows (tests/direction/run.sh builds the window against these, it never runs it).
// Not shipped, and NOT Unity: signatures mirror the subset of the Unity 2022.3 API that the window uses, so type errors and typos are caught under Mono.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Field)] public sealed class SerializeField : Attribute { }
    public sealed class GUILayoutOption { }
    public enum TextAnchor { UpperLeft, MiddleLeft, MiddleCenter, MiddleRight }
    public enum TextClipping { Overflow, Clip }
    public sealed class RectOffset { public RectOffset(int left, int right, int top, int bottom) { } }
    public sealed class GUIStyleState { public Color textColor; }
    public sealed class GUIStyle
    {
        public int fontSize; public float fixedHeight; public bool richText, wordWrap; public TextAnchor alignment; public TextClipping clipping;
        public RectOffset padding, margin; public GUIStyleState normal = new GUIStyleState();
        public GUIStyle() { } public GUIStyle(GUIStyle other) { }
        public static implicit operator GUIStyle(string name) { return new GUIStyle(); }
    }
    public static class Application { public static string dataPath = "/stub-project/Assets"; }
    public static class JsonUtility
    {
        public static string ToJson(object data) { return ""; }
        public static T FromJson<T>(string json) { return default(T); }
    }
    public enum EventType { Layout, Repaint, ScrollWheel, MouseDrag, MouseDown, MouseUp, KeyDown }
    public enum KeyCode { None, Space, LeftArrow, RightArrow, T }
    public enum FocusType { Passive, Keyboard }
    public static class GUIUtility { public static int hotControl; public static int GetControlID(FocusType f) { return 1; } }
    public sealed class GUIContent { public static readonly GUIContent none = new GUIContent(""); public GUIContent(string text) { } public GUIContent(string text, string tooltip) { } }
    public enum CameraClearFlags { SolidColor }
    public enum ScaleMode { StretchToFill }
    public struct Rect
    {
        public float x, y, width, height;
        public Rect(float x, float y, float w, float h) { this.x = x; this.y = y; width = w; height = h; }
        public float yMax { get { return y + height; } }
        public float xMax { get { return x + width; } }
        public Vector2 center { get { return new Vector2(x + width / 2, y + height / 2); } }
        public bool Contains(Vector2 p) { return p.x >= x && p.y >= y && p.x < x + width && p.y < y + height; }
    }
    public struct Bounds
    {
        public Vector3 center, size;
        public Bounds(Vector3 c, Vector3 s) { center = c; size = s; }
        public Vector3 extents { get { return size * .5f; } }
    }
    public class Texture : Object { }
    public class Texture2D : Texture { }
    public struct Matrix4x4
    {
        public static Matrix4x4 TRS(Vector3 p, Quaternion r, Vector3 s) { return new Matrix4x4(); }
        public Vector3 MultiplyPoint3x4(Vector3 v) { return v; }
    }
    public class Camera : Object
    {
        public CameraClearFlags clearFlags;
        public Color backgroundColor;
        public bool orthographic, allowHDR;
        public Transform transform = new Transform();
        public float orthographicSize, nearClipPlane, farClipPlane, fieldOfView;
    }
    public sealed class Event { public EventType type; public Vector2 mousePosition, delta; public int button; public bool alt, shift; public KeyCode keyCode; public void Use() { } public static Event current = new Event(); }
    public static class GUI
    {
        public static bool changed;
        public static UnityEngine.Color backgroundColor;
        public static bool Toggle(Rect position, bool value, GUIContent content) { return value; }
        public static void FocusControl(string name) { }
        public static void DrawTexture(Rect rect, Texture texture, ScaleMode scale, bool alphaBlend) { }
        public static void Label(Rect rect, string text, GUIStyle style) { }
    }
    public static class Debug { public static void LogException(Exception e) { } }
    public static class Resources { public static T[] FindObjectsOfTypeAll<T>() where T : Object { return new T[0]; } }
    public static class GUILayoutUtility
    {
        public static Rect GetRect(float minWidth, float minHeight, params GUILayoutOption[] options) { return new Rect(0, 0, minWidth, minHeight); }
        public static Rect GetLastRect() { return new Rect(0, 0, 0, 0); }
    }
    public static class GUILayout
    {
        public static GUILayoutOption Height(float h) { return null; }
        public static GUILayoutOption Width(float w) { return null; }
        public static GUILayoutOption MinHeight(float h) { return null; }
        public static GUILayoutOption MaxHeight(float h) { return null; }
        public static GUILayoutOption ExpandHeight(bool b) { return null; }
        public static GUILayoutOption ExpandWidth(bool b) { return null; }
        public static GUILayoutOption MaxWidth(float w) { return null; }
        public static GUILayoutOption MinWidth(float w) { return null; }
        public static bool Toggle(bool value, GUIContent content, GUIStyle style, params GUILayoutOption[] o) { return value; }
        public static bool Toggle(bool value, GUIContent content, params GUILayoutOption[] o) { return value; }
        public static bool Button(GUIContent content, GUIStyle style, params GUILayoutOption[] o) { return false; }
        public static bool Button(GUIContent content, params GUILayoutOption[] o) { return false; }
        public static bool Toggle(bool value, string text, GUIStyle style, params GUILayoutOption[] o) { return value; }
        public static float HorizontalSlider(float v, float min, float max, params GUILayoutOption[] o) { return v; }
        public static void Space(float pixels) { }
        public static bool Button(string text, params GUILayoutOption[] o) { return false; }
        public static void Label(string text, params GUILayoutOption[] o) { }
        public static void Label(string text, GUIStyle style, params GUILayoutOption[] o) { }
        public static void Label(GUIContent content, GUIStyle style, params GUILayoutOption[] o) { }
        public static void FlexibleSpace() { }
        public static int Toolbar(int selected, string[] texts, params GUILayoutOption[] o) { return selected; }
        public static float HorizontalScrollbar(float v, float size, float left, float right, params GUILayoutOption[] o) { return v; }
        public static bool Button(string text, GUIStyle style, params GUILayoutOption[] o) { return false; }
    }
}

namespace UnityEditor
{
    public class AssetImporter : UnityEngine.Object { public static AssetImporter GetAtPath(string path) { return null; } }
    public struct AudioImporterSampleSettings { public UnityEngine.AudioClipLoadType loadType; }
    public class AudioImporter : AssetImporter { public AudioImporterSampleSettings defaultSampleSettings; }
    public enum MessageType { None, Info, Warning, Error }
    [AttributeUsage(AttributeTargets.Method)] public sealed class MenuItem : Attribute { public MenuItem(string path, bool validate, int priority) { } }
    public static class EditorApplication
    {
        public static Action update;
        public static double timeSinceStartup;
    }
    public sealed class PreviewRenderUtility
    {
        public UnityEngine.Camera camera = new UnityEngine.Camera();
        public void BeginPreview(UnityEngine.Rect rect, UnityEngine.GUIStyle style) { }
        public void Render(bool allowScriptableRenderPipeline = false) { }
        public UnityEngine.Texture EndPreview() { return null; }
        public void DrawMesh(UnityEngine.Mesh mesh, UnityEngine.Matrix4x4 matrix, UnityEngine.Material material, int subMesh) { }
        public void Cleanup() { }
    }
    public class EditorWindow : UnityEngine.ScriptableObject
    {
        public Vector2 minSize;
        public UnityEngine.Rect position;
        public static T GetWindow<T>(string title) where T : EditorWindow, new() { return new T(); }
        public static bool HasOpenInstances<T>() where T : EditorWindow { return false; }
        public void Show() { }
        public void Repaint() { }
    }
    public static class EditorStyles
    {
        public static GUIStyle miniButton, label, boldLabel, miniBoldLabel, miniLabel, helpBox, textArea, wordWrappedLabel, wordWrappedMiniLabel;
    }
    public static class EditorGUILayout
    {
        public static Vector2 BeginScrollView(Vector2 p, params GUILayoutOption[] o) { return p; }
        public static void EndScrollView() { }
        public static void HelpBox(string message, MessageType type) { }
        public static bool Foldout(bool foldout, string content, bool toggleOnLabelClick) { return foldout; }
        public static UnityEngine.Object ObjectField(string label, UnityEngine.Object obj, Type objType, bool allowScene) { return obj; }
        public static bool ToggleLeft(string label, bool value, params GUILayoutOption[] o) { return value; }
        public static string TextField(string label, string text) { return text; }
        public static string TextArea(string text, params GUILayoutOption[] o) { return text; }
        public static float FloatField(string label, float v) { return v; }
        public static float Slider(float v, float min, float max) { return v; }
        public static float Slider(string label, float v, float min, float max) { return v; }
        public static float Slider(GUIContent label, float v, float min, float max) { return v; }
        public static int Popup(string label, int value, string[] options) { return value; }
        public static int Popup(int value, string[] options, params GUILayoutOption[] o) { return value; }
        public static float DelayedFloatField(float v, params GUILayoutOption[] o) { return v; }
        public static string DelayedTextField(string label, string text) { return text; }
        public static string DelayedTextField(GUIContent label, string text) { return text; }
        public static string DelayedTextField(string text, params GUILayoutOption[] o) { return text; }
        public static Color ColorField(string label, Color c) { return c; }
        public static Color ColorField(GUIContent label, Color c, bool eyedropper, bool alpha, bool hdr, params GUILayoutOption[] o) { return c; }
        public static bool Toggle(bool value, params GUILayoutOption[] o) { return value; }
        public static bool Toggle(string label, bool value, params GUILayoutOption[] o) { return value; }
        public static int IntField(string label, int value, params GUILayoutOption[] o) { return value; }
        public static int IntSlider(string label, int value, int min, int max, params GUILayoutOption[] o) { return value; }
        public static int IntPopup(string label, int value, string[] names, int[] values, params GUILayoutOption[] o) { return value; }
        public static Vector3 Vector3Field(string label, Vector3 v, params GUILayoutOption[] o) { return v; }
        public static Vector3 Vector3Field(GUIContent label, Vector3 v, params GUILayoutOption[] o) { return v; }
        public static Vector2 Vector2Field(string label, Vector2 v, params GUILayoutOption[] o) { return v; }
        public static string TextField(string text, params GUILayoutOption[] o) { return text; }
        public static void BeginHorizontal() { }
        public static void BeginHorizontal(GUIStyle style, params GUILayoutOption[] o) { }
        public static UnityEngine.Rect BeginHorizontal(params GUILayoutOption[] o) { return new UnityEngine.Rect(); }
        public static void EndHorizontal() { }
        public static void BeginVertical(GUIStyle style, params GUILayoutOption[] o) { }
        public static void BeginVertical(params GUILayoutOption[] o) { }
        public static void EndVertical() { }
        public static void LabelField(string label, GUIStyle style, params GUILayoutOption[] o) { }
        public static void LabelField(string label) { }
        public static void SelectableLabel(string text, GUIStyle style, params GUILayoutOption[] o) { }
    }
    public static class EditorGUI
    {
        public static void BeginChangeCheck() { }
        public static bool EndChangeCheck() { return false; }
        public static void DrawRect(UnityEngine.Rect r, Color c) { }
        public sealed class DisabledScope : IDisposable { public DisabledScope(bool disabled) { } public void Dispose() { } }
    }
    public static class EditorGUIUtility { public static bool isProSkin = true, editingTextField; public static string systemCopyBuffer; public static void PingObject(UnityEngine.Object o) { } }
    public static class EditorUtility
    {
        public static void RevealInFinder(string path) { }
        public static string OpenFilePanel(string title, string dir, string ext) { return null; }
        public static string OpenFolderPanel(string title, string dir, string def) { return null; }
        public static string SaveFilePanel(string title, string dir, string def, string ext) { return null; }
        public static string SaveFilePanelInProject(string title, string def, string ext, string message) { return null; }
        public static void DisplayProgressBar(string t, string m, float p) { }
        public static void ClearProgressBar() { }
        public static bool DisplayDialog(string title, string message, string ok, string cancel) { return false; }
        public static void SetDirty(UnityEngine.Object o) { }
        public static int GetDirtyCount(UnityEngine.Object o) { return 0; }
    }
    public static class EditorPrefs
    {
        public static float GetFloat(string key, float def) { return def; }
        public static void SetFloat(string key, float value) { }
        public static string GetString(string key, string fallback) { return fallback; }
        public static void SetString(string key, string value) { }
    }
    public static class SessionState
    {
        public static string GetString(string key, string fallback) { return fallback; }
        public static void SetString(string key, string value) { }
    }
    public static class AssetDatabase
    {
        public static string AssetPathToGUID(string path) { return ""; }
        public static string GUIDToAssetPath(string guid) { return ""; }
        public static string GetAssetPath(UnityEngine.Object o) { return ""; }
        public static string GenerateUniqueAssetPath(string p) { return p; }
        public static string CreateFolder(string parent, string name) { return "guid"; }
        public static bool IsValidFolder(string p) { return true; }
        public static T LoadAssetAtPath<T>(string p) where T : UnityEngine.Object { return null; }
        public static string MoveAsset(string a, string b) { return ""; }
        public static void Refresh() { }
        public static string RenameAsset(string p, string n) { return ""; }
        public static bool OpenAsset(UnityEngine.Object o) { return true; }
        public static void CreateAsset(UnityEngine.Object o, string p) { }
        public static bool DeleteAsset(string p) { return true; }
        public static void SaveAssets() { }
        public static void SaveAssetIfDirty(UnityEngine.Object o) { }
    }
    public static class Undo
    {
        public static Action undoRedoPerformed;
        public static void IncrementCurrentGroup() { }
        public static int GetCurrentGroup() { return 0; }
        public static void RevertAllDownToGroup(int g) { }
        public static void SetCurrentGroupName(string n) { }
        public static void RecordObjects(UnityEngine.Object[] o, string name) { }
        public static void RecordObject(UnityEngine.Object o, string name) { }
        public static void PerformUndo() { }
        public static void PerformRedo() { }
        public static void CollapseUndoOperations(int g) { }
    }
}

// ---- Phase 3: what LyricShowExporter uses (signatures only) ----
namespace UnityEngine.Rendering
{
    public enum ShadowCastingMode { Off, On }
    public enum LightProbeUsage { Off, BlendProbes }
    public enum ReflectionProbeUsage { Off, Simple }
}

namespace UnityEngine
{
    using UnityEngine.Rendering;
    public class Component : Object
    {
        public GameObject gameObject { get { return null; } }
        public Transform transform { get { return null; } }
        public T GetComponent<T>() where T : class { return null; }
        public T[] GetComponentsInChildren<T>(bool includeInactive) where T : class { return new T[0]; }
    }
    public class Transform : Component, System.Collections.IEnumerable
    {
        public Vector3 localEulerAngles; public Vector3 localPosition;
        public Vector3 position; public Quaternion rotation;
        public Quaternion localRotation; public Vector3 localScale;
        public Vector3 right, up, forward;
        public void SetPositionAndRotation(Vector3 p, Quaternion r) { }
        public System.Collections.IEnumerator GetEnumerator() { return new Transform[0].GetEnumerator(); }
        public void SetParent(Transform parent, bool worldPositionStays) { }
        public Transform Find(string n) { return null; }
    }
    public sealed class GameObject : Object
    {
        public GameObject(string name) { }
        public Transform transform { get { return null; } }
        public T AddComponent<T>() where T : Component, new() { return new T(); }
        public T GetComponent<T>() where T : class { return null; }
        public T[] GetComponentsInChildren<T>(bool includeInactive) where T : class { return new T[0]; }
    }
    public class Mesh : Object { }
    public class Material : Object { public void SetFloat(string n, float v) { } }
    public class MeshFilter : Component { public Mesh sharedMesh; }
    public class Renderer : Component { public Material sharedMaterial; public ShadowCastingMode shadowCastingMode; public bool receiveShadows; public LightProbeUsage lightProbeUsage; public ReflectionProbeUsage reflectionProbeUsage; }
    public sealed class MeshRenderer : Renderer { }
    public sealed class ParticleSystem : Component { }
    public class RuntimeAnimatorController : Object { }
    public sealed class Animator : Component { public RuntimeAnimatorController runtimeAnimatorController; }
    public sealed class Keyframe { public float time, value; }
    public sealed class AnimationCurve { public Keyframe[] keys; }
    public sealed class AnimationClip : Object { public float length; }
}

namespace UnityEditor
{
    public struct EditorCurveBinding
    {
        public string path, propertyName; public Type type;
        public static EditorCurveBinding FloatCurve(string path, Type type, string prop) { return new EditorCurveBinding { path = path, type = type, propertyName = prop }; }
    }
    public static class AnimationUtility
    {
        public static EditorCurveBinding[] GetCurveBindings(UnityEngine.AnimationClip c) { return new EditorCurveBinding[0]; }
        public static UnityEngine.AnimationCurve GetEditorCurve(UnityEngine.AnimationClip c, EditorCurveBinding b) { return null; }
        public static void SetEditorCurve(UnityEngine.AnimationClip c, EditorCurveBinding b, UnityEngine.AnimationCurve curve) { }
        public static string CalculateTransformPath(UnityEngine.Transform t, UnityEngine.Transform root) { return ""; }
    }
    public static class PrefabUtility
    {
        public static UnityEngine.GameObject LoadPrefabContents(string path) { return null; }
        public static UnityEngine.GameObject SaveAsPrefabAsset(UnityEngine.GameObject root, string path, out bool success) { success = true; return root; }
        public static void UnloadPrefabContents(UnityEngine.GameObject root) { }
    }
    public static class Selection { public static UnityEngine.Object activeObject; }
}
namespace UnityEditor.Animations
{
    public sealed class AnimatorController : UnityEngine.RuntimeAnimatorController { public UnityEngine.AnimationClip[] animationClips; }
}

namespace LyricParticleLive
{
    // The real waveform (LyricWaveform.cs) reads Unity audio data and is not compiled here.
    public sealed class LyricWaveform
    {
        public readonly float[] peaks = new float[2048];
        public readonly string source = "stub";
        public static LyricWaveform For(UnityEngine.AudioClip clip) { return new LyricWaveform(); }
        public float NormalGain() { return 1; }
    }

    public class LyricPerformanceWindow : UnityEditor.EditorWindow { public static void Open() { } }

    // Legacy single-song export / fonts / lyric replace: real implementations need Unity and are not compiled here.
    public static class LyricTimelineBuilder
    {
        public static string[] InstalledFonts() { return new string[0]; }
        public static bool FbxAvailable { get { return false; } }
        public static string Export(LyricSong song, bool fbx) { return "Assets"; }
    }
    public static class LyricFontFavorites { public static bool Contains(string name) { return false; } public static void Toggle(string name) { } }
    public static class LyricAnimationUpdate { public static void Run(LyricSong song, string folder) { } }
    public static class LyricPrefabOutput { public static void Repair(string folder) { } }
    public class LyricReplaceWindow : UnityEditor.EditorWindow { public static void Open(LyricSong song) { } }

    // Minimal compile-only signatures: real PPS / shader rendering requires Unity.
    public sealed class LyricProfilePreview : IDisposable
    {
        public static bool Available { get { return false; } }
        public static Type ProfileType { get { return typeof(UnityEngine.Object); } }
        public bool TryConfigure(UnityEditor.PreviewRenderUtility preview, UnityEngine.Object profile, out string issue)
        { issue = null; return true; }
        public void Dispose() { }
    }
    public sealed class LyricPreviewBloom : IDisposable
    {
        public UnityEngine.Texture Apply(UnityEngine.Texture frame, float strength, float threshold, float radius) { return frame; }
        public void Dispose() { }
    }

    // The real editor's preview session and audio are outside the Mono compile-only source set.
    public sealed class LyricPerformanceSession : IDisposable
    {
        public readonly List<string> Errors = new List<string>();
        public bool HasRigs { get { return true; } }
        public void Rebuild(LyricPerformance p) { }
        public bool TryGetBounds(out UnityEngine.Bounds b) { b = new UnityEngine.Bounds(UnityEngine.Vector3.zero, new UnityEngine.Vector3(1, 1, 1)); return true; }
        public void Draw(UnityEditor.PreviewRenderUtility renderer, float time) { }
        public void Dispose() { }
    }
    public static class AudioPreview
    {
        public static void Play(UnityEngine.AudioClip a, float time) { }
        public static void Stop() { }
        public static bool IsLoading { get { return false; } }
        public static float Volume { get; set; }
        public static bool Muted { get; set; }
        public static string Error { get { return null; } }
    }

    // Existing exporters: their real files need the full Unity API; only the surface LyricShowExporter calls is declared here.
    public sealed class LyricGpuExportResult { public string folder, prefabPath, clipPath, controllerPath; public LyricGpuLayoutResult layout; }
    public sealed class LyricGpuBuild : System.IDisposable { public LyricPerformanceExportPlan plan; public LyricGpuLayoutResult layout; public System.Collections.Generic.List<UnityEngine.Mesh> meshes = new System.Collections.Generic.List<UnityEngine.Mesh>(); public System.Collections.Generic.List<UnityEngine.Texture2D> dataTextures = new System.Collections.Generic.List<UnityEngine.Texture2D>(); public System.Collections.Generic.List<UnityEngine.Material> materials = new System.Collections.Generic.List<UnityEngine.Material>(); public UnityEngine.Texture2D atlas; public void Dispose() { } }
    public static class LyricGpuBuilder { public static LyricGpuBuild Build(LyricPerformance p, LyricGpuBuildOptions o) { return null; } }
    public sealed class LyricParticleFusionResult { public LyricGpuExportResult gpu; public LyricFusionPlan plan; public string folder, prefabPath, clipPath; }
    public static class LyricGpuExporter { public static LyricGpuExportResult Export(LyricPerformance p, string baseFolder, LyricGpuBuildOptions o) { return null; } }
    public static class LyricParticleFusionExporter { public static LyricParticleFusionResult Export(LyricPerformance p, LyricParticleFusionSettings s, LyricGpuBuildOptions o, string baseFolder) { return null; } }
    public sealed class LyricSpatialFxExportResult { public LyricSpatialFxPlan plan; public string folder, meshPath, materialPath, clipPath; }
    public static class LyricSpatialFxExporter { public const string ChildName = "SpatialFx"; public static LyricSpatialFxExportResult Export(LyricSpatialFxSettings s, LyricPerformance p, string baseFolder, string name) { return null; } }
}
namespace UnityEditor.PackageManager
{
    public enum StatusCode { InProgress, Success, Failure }
    public sealed class Error { public string message; }
    public static class Client { public static Requests.AddRequest Add(string id) { return new Requests.AddRequest(); } }
}
namespace UnityEditor.PackageManager.Requests
{
    public sealed class AddRequest { public bool IsCompleted { get { return true; } } public StatusCode Status { get { return StatusCode.Success; } } public Error Error { get { return null; } } }
}

namespace MenouStore.License
{
    // com.menoustore.license is a separate VPM package
    public static class LicenseAuth
    {
        public static bool IsAuthenticated(string productId = "default") { return true; }
        public static void OpenAuthWindow(string productId = "default") { }
    }
}
