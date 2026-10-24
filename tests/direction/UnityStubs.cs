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
        public static implicit operator bool(Object o) { return !ReferenceEquals(o, null) && !o.destroyed; }
        public static bool operator ==(Object a, Object b) { return ReferenceEquals(a, b); }
        public static bool operator !=(Object a, Object b) { return !ReferenceEquals(a, b); }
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
    public class AudioClip : Object { public float length; }
    public class Font : Object { public bool dynamic = true; }

    public static class Mathf
    {
        public static float Max(float a, float b) { return a > b ? a : b; }
        public static float Min(float a, float b) { return a < b ? a : b; }
        public static float Clamp(float v, float a, float b) { return v < a ? a : v > b ? b : v; }
    }
    public struct Vector2
    {
        public float x, y; public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 one { get { return new Vector2(1, 1); } }
    }
    public struct Vector3
    {
        public float x, y, z; public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
    }
    public struct Color
    {
        public float r, g, b, a; public Color(float r, float g, float b, float a = 1) { this.r = r; this.g = g; this.b = b; this.a = a; }
    }
}
