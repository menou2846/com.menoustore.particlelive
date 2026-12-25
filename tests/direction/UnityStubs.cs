// Minimal UnityEngine/UnityEditor stand-ins so the real LyricSong.cs and the direction code can run under Mono.
// Not shipped in the package. This is NOT Unity: engine behaviour (Instantiate, Undo, serialization) is only approximated.
using System;
using System.Collections;
using System.Reflection;

namespace UnityEditor { public static class StubEditorMarker { } }

namespace UnityEngine
{
    [Flags] public enum HideFlags { None = 0, HideAndDontSave = 61 }

    public class Object
    {
        public string name; public HideFlags hideFlags; public bool destroyed;
        public int GetInstanceID() { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this); }
        public static implicit operator bool(Object o) { return !ReferenceEquals(o, null) && !o.destroyed; }
        // Unity semantics: a destroyed object ("fake null") equals null and other destroyed objects; Equals() stays a plain reference compare, as in Unity's object.Equals.
        public static bool operator ==(Object a, Object b)
        {
            bool an = ReferenceEquals(a, null) || a.destroyed, bn = ReferenceEquals(b, null) || b.destroyed;
            if (an || bn) return an && bn;
            return ReferenceEquals(a, b);
        }
        public static bool operator !=(Object a, Object b) { return !(a == b); }
        public override bool Equals(object o) { return ReferenceEquals(this, o); }
        public override int GetHashCode() { return base.GetHashCode(); }
        public static T Instantiate<T>(T source) where T : Object { return (T)DeepCopy(source); }
        public static void DestroyImmediate(Object o) { if (!ReferenceEquals(o, null)) o.destroyed = true; }

        static object DeepCopy(object v)
        {
            if (v == null) return null;
            var t = v.GetType();
            if (t.IsValueType || t == typeof(string) || v is Object && !(v is ScriptableObject)) return v;
            if (v is IList && t.IsGenericType)
            {
                var list = (IList)Activator.CreateInstance(t);
                foreach (var e in (IList)v) list.Add(DeepCopy(e));
                return list;
            }
            var copy = Activator.CreateInstance(t);
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance)) f.SetValue(copy, DeepCopy(f.GetValue(v)));
            return copy;
        }
    }
    public class ScriptableObject : Object { public static T CreateInstance<T>() where T : ScriptableObject, new() { return new T(); } }
    public class AudioClip : Object
    {
        public float length; public int samples, channels = 1, frequency = 44100; public AudioDataLoadState loadState;
        public bool LoadAudioData() { return true; }
        public bool GetData(float[] data, int offset) { return false; }
    }
    public enum AudioDataLoadState { Unloaded, Loading, Loaded, Failed }
    public enum AudioClipLoadType { DecompressOnLoad, CompressedInMemory, Streaming }
    public class Font : Object { public bool dynamic = true; }

    public static class Mathf
    {
        public static float Max(float a, float b) { return a > b ? a : b; }
        public static float Tan(float f) { return (float)System.Math.Tan(f); }
        public static float Min(float a, float b) { return a < b ? a : b; }
        public static float Clamp(float v, float a, float b) { return v < a ? a : v > b ? b : v; }
        public const float PI = 3.14159265358979f;
        public static float Abs(float v) { return v < 0 ? -v : v; }
        // Added for the AI Director window compile check
        public static int Max(int a, int b) { return a > b ? a : b; }
        public static int Abs(int v) { return v < 0 ? -v : v; }
        public static int Min(int a, int b) { return a < b ? a : b; }
        public static int Clamp(int v, int a, int b) { return v < a ? a : v > b ? b : v; }
        public static bool Approximately(float a, float b) { return Abs(a - b) < 1e-6f; }
        public static int RoundToInt(float v) { return (int)System.Math.Round(v); }
        public static float Sin(float v) { return (float)System.Math.Sin(v); }
        public static float Cos(float v) { return (float)System.Math.Cos(v); }
        // Added for the GPU lyric tests
        public const float Deg2Rad = PI / 180f;
        public static float Pow(float a, float b) { return (float)System.Math.Pow(a, b); }
        public static float Sqrt(float v) { return (float)System.Math.Sqrt(v); }
        public static float Clamp01(float v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
        public static float Floor(float v) { return (float)System.Math.Floor(v); }   // D3B-2
        public static int FloorToInt(float v) { return (int)System.Math.Floor(v); }
        public static int CeilToInt(float v) { return (int)System.Math.Ceiling(v); }
        public static float Lerp(float a, float b, float t) { return a + (b - a) * Clamp01(t); }
        // Added for the lyric timeline editor
        public static float Round(float v) { return (float)System.Math.Round(v); }
        public static float Ceil(float v) { return (float)System.Math.Ceiling(v); }
        public static float Exp(float v) { return (float)System.Math.Exp(v); }
    }
    public struct Vector2
    {
        public float x, y; public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 one { get { return new Vector2(1, 1); } }
        public static Vector2 zero { get { return new Vector2(0, 0); } }
        public static Vector2 operator +(Vector2 a, Vector2 b) { return new Vector2(a.x + b.x, a.y + b.y); }
    }
    public struct Vector3
    {
        public float x, y, z; public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public float sqrMagnitude { get { return x * x + y * y + z * z; } }
        public float magnitude { get { return (float)System.Math.Sqrt(sqrMagnitude); } }
        public Vector3 normalized { get { float m = magnitude; return m > 1e-5f ? new Vector3(x / m, y / m, z / m) : new Vector3(0, 0, 0); } }
        public static Vector3 Cross(Vector3 a, Vector3 b) { return new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x); }
        public static Vector3 operator +(Vector3 a, Vector3 b) { return new Vector3(a.x + b.x, a.y + b.y, a.z + b.z); }
        public static Vector3 operator *(Vector3 a, float f) { return new Vector3(a.x * f, a.y * f, a.z * f); }
        public static Vector3 operator /(Vector3 a, float f) { return new Vector3(a.x / f, a.y / f, a.z / f); }
        // Added for the GPU lyric tests
        public static Vector3 operator *(float f, Vector3 a) { return new Vector3(a.x * f, a.y * f, a.z * f); }
        public static Vector3 operator -(Vector3 a, Vector3 b) { return new Vector3(a.x - b.x, a.y - b.y, a.z - b.z); }
        public static Vector3 zero { get { return new Vector3(0, 0, 0); } }
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) { t = Mathf.Clamp01(t); return new Vector3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t); }   // D3B-1
        public float this[int i] { get { return i == 0 ? x : i == 1 ? y : z; } }
        // Added for the Prefab origin / readable size code
        public static Vector3 one { get { return new Vector3(1, 1, 1); } }
        public static Vector3 Min(Vector3 a, Vector3 b) { return new Vector3(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z)); }
        public static Vector3 Max(Vector3 a, Vector3 b) { return new Vector3(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z)); }
        public static Vector3 Scale(Vector3 a, Vector3 b) { return new Vector3(a.x * b.x, a.y * b.y, a.z * b.z); }
        public static bool operator ==(Vector3 a, Vector3 b) { return (a - b).sqrMagnitude < 1e-10f; }
        public static bool operator !=(Vector3 a, Vector3 b) { return !(a == b); }
        public override bool Equals(object o) { return o is Vector3 && this == (Vector3)o; }
        public override int GetHashCode() { return x.GetHashCode() ^ y.GetHashCode() ^ z.GetHashCode(); }
    }
    // Real quaternion algebra (Unity's Euler = Y * X * Z), deliberately independent of LyricGpuEval.RotateEuler's matrix form.
    public struct Quaternion
    {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        static Quaternion Axis(float ax, float ay, float az, float deg)
        {
            float h = deg * Mathf.Deg2Rad / 2, s = Mathf.Sin(h);
            return new Quaternion(ax * s, ay * s, az * s, Mathf.Cos(h));
        }
        public static Quaternion operator *(Quaternion a, Quaternion b)
        {
            return new Quaternion(a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y, a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
                a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w, a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
        }
        public static Quaternion identity { get { return new Quaternion(0, 0, 0, 1); } }
        public static bool operator ==(Quaternion a, Quaternion b) { return a.x == b.x && a.y == b.y && a.z == b.z && a.w == b.w; }
        public static bool operator !=(Quaternion a, Quaternion b) { return !(a == b); }
        public override bool Equals(object o) { return o is Quaternion && this == (Quaternion)o; }
        public override int GetHashCode() { return x.GetHashCode() ^ w.GetHashCode(); }
        public static Quaternion Euler(Vector3 e) { return Axis(0, 1, 0, e.y) * Axis(1, 0, 0, e.x) * Axis(0, 0, 1, e.z); }
        public static Vector3 operator *(Quaternion q, Vector3 v)
        {
            var qv = new Quaternion(v.x, v.y, v.z, 0);
            var conj = new Quaternion(-q.x, -q.y, -q.z, q.w);
            var r = q * qv * conj;
            return new Vector3(r.x, r.y, r.z);
        }
    }
    public struct Vector4
    {
        public float x, y, z, w; public Vector4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
    }
    public struct Color
    {
        public float r, g, b, a; public Color(float r, float g, float b, float a = 1) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static Color white { get { return new Color(1, 1, 1, 1); } }   // D3B-1
        public static Color black { get { return new Color(0, 0, 0, 1); } }
        public static bool operator ==(Color x, Color y) { return x.r == y.r && x.g == y.g && x.b == y.b && x.a == y.a; }
        public static bool operator !=(Color x, Color y) { return !(x == y); }
        public override bool Equals(object o) { return o is Color && (Color)o == this; }
        public override int GetHashCode() { return r.GetHashCode() ^ g.GetHashCode() ^ b.GetHashCode() ^ a.GetHashCode(); }
    }
}
