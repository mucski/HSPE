// Stand-ins for the few Unity / HSPE types the real FaceState.cs and FaceApplier.cs touch, so the tests run the
// plugin's own save / load / write code. Values only: no scene, no rendering.
using System;
using System.Collections.Generic;
using System.Xml;
using HSPE.AMModules;

namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero { get { return new Vector3(); } }
        public float sqrMagnitude { get { return x * x + y * y + z * z; } }
        public static Vector3 operator +(Vector3 a, Vector3 b) { return new Vector3(a.x + b.x, a.y + b.y, a.z + b.z); }
        public static Vector3 operator -(Vector3 a, Vector3 b) { return new Vector3(a.x - b.x, a.y - b.y, a.z - b.z); }
        public string ToString(string f) { return x.ToString(f) + "," + y.ToString(f) + "," + z.ToString(f); }
    }

    public struct Quaternion
    {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Quaternion identity { get { return new Quaternion(0f, 0f, 0f, 1f); } }
        public Vector3 eulerAngles { get { return new Vector3(x, y, z); } } // log text only
        public static float Dot(Quaternion a, Quaternion b) { return a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w; }
        public static Quaternion operator *(Quaternion a, Quaternion b)
        {
            return new Quaternion(
                a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
                a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
                a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
                a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
        }
        public static Quaternion Euler(float x, float y, float z)
        {
            double h = Math.PI / 360.0;
            Quaternion qx = new Quaternion((float)Math.Sin(x * h), 0f, 0f, (float)Math.Cos(x * h));
            Quaternion qy = new Quaternion(0f, (float)Math.Sin(y * h), 0f, (float)Math.Cos(y * h));
            Quaternion qz = new Quaternion(0f, 0f, (float)Math.Sin(z * h), (float)Math.Cos(z * h));
            return qy * qx * qz;
        }
    }

    public static class Mathf
    {
        public static float Abs(float v) { return Math.Abs(v); }
        public static float Clamp(float v, float a, float b) { return v < a ? a : v > b ? b : v; }
        public static int Min(int a, int b) { return Math.Min(a, b); }
    }

    public class Component
    {
        public string name;
        public object component;
        public Transform transform;
        public T GetComponent<T>() where T : class { return component as T; }
    }

    public class Transform : Component
    {
        public Vector3 localPosition;
        public Quaternion localRotation = Quaternion.identity;
        public readonly Dictionary<string, Transform> children = new Dictionary<string, Transform>();
        public Transform() { transform = this; }
        public Transform Find(string path) { Transform t; return children.TryGetValue(path, out t) ? t : null; }
    }

    public class Mesh { public int blendShapeCount; public string GetBlendShapeName(int i) { return "" + i; } }
    public class SkinnedMeshRenderer : Component { public Mesh sharedMesh; }
}

public static class FBSTargetInfo { public class CloseOpen { public int Close, Open; } }

namespace ToolBox.Extensions
{
    internal static class Paths { public static string GetPathFrom(this UnityEngine.Transform t, UnityEngine.Transform root) { return t.name; } }
}

namespace HSPE.AMModules
{
    using UnityEngine;

    /// <summary>What HSPE holds per shape (no entry = the game's value).</summary>
    internal sealed class BlendShapesEditor
    {
        public readonly Dictionary<int, float> Held = new Dictionary<int, float>();
        public void KitFaceSetWeight(SkinnedMeshRenderer r, int i, float w) { Held[i] = w; }
        public void KitFaceRelease(SkinnedMeshRenderer r, int i) { Held.Remove(i); }
        public bool KitFaceHolds(SkinnedMeshRenderer r, int i, out float w) { return Held.TryGetValue(i, out w); }
    }

    /// <summary>What HSPE holds per bone coordinate, as BonesEditor's dirty bones do (no entry = the rest pose).</summary>
    internal sealed class BonesEditor
    {
        public readonly Dictionary<Transform, Vector3> Pos = new Dictionary<Transform, Vector3>();
        public readonly Dictionary<Transform, Quaternion> Rot = new Dictionary<Transform, Quaternion>();
        public void KitFaceRest(Transform t, out Vector3 p, out Quaternion r) { p = t.localPosition; r = t.localRotation; }
        public void KitFaceSetPosition(Transform t, Vector3 p) { Pos[t] = p; }
        public void KitFaceSetRotation(Transform t, Quaternion r) { Rot[t] = r; }
        public void KitFaceRelease(Transform t, bool rotation) { if (rotation) Rot.Remove(t); else Pos.Remove(t); }
        public bool KitFaceHolds(Transform t, bool rotation, out Vector3 p, out Quaternion r)
        {
            bool pos = Pos.TryGetValue(t, out p), rot = Rot.TryGetValue(t, out r);
            return rotation ? rot : pos;
        }
    }
}

namespace HSPE
{
    internal class PoseController : UnityEngine.Component
    {
        public BlendShapesEditor _blendShapesEditor = new BlendShapesEditor();
        public BonesEditor _bonesEditor = new BonesEditor();
        public PoseController() { transform = new UnityEngine.Transform(); }
    }
}

namespace HSPE.Kit.Face
{
    using UnityEngine;

    /// <summary>A head with the bones / shapes a test adds.</summary>
    internal sealed class FaceRig
    {
        public sealed class Group { public SkinnedMeshRenderer Renderer; public string Mesh; public FacePart Part; public string[] Keys, FullKeys; public int[] Indices; }
        public sealed class Link { public FacePart Part; public SkinnedMeshRenderer Source, Follower; public FBSTargetInfo.CloseOpen[] SourcePtn, FollowerPtn; }
        public PoseController Target;
        public readonly List<Group> Groups = new List<Group>();
        public readonly List<Link> Links = new List<Link>();
        public readonly Dictionary<string, Transform> Named = new Dictionary<string, Transform>();
        public Transform FindBone(string pattern) { Transform t; return Named.TryGetValue(pattern, out t) ? t : null; }
        public bool FindShape(string key, out SkinnedMeshRenderer r, out int index) { r = null; index = -1; return false; }
    }

    internal static class FaceTimeline
    {
        public static void WriteInput(XmlTextWriter w, FaceInput v) { FaceInputData.Write(w, v); }
        public static FaceInput ReadInput(XmlNode n) { return FaceInputData.Read(n); }
    }

    /// <summary>FaceSession's state without the window (Apply = mix + write, like the plugin's ApplyOnce).</summary>
    internal sealed class FaceSession
    {
        public static FaceRecipes Recipes;
        public readonly FaceInput Input = new FaceInput();
        public readonly FaceApplier Applier = new FaceApplier();
        public FaceRig Rig;
        public int Version;
        private readonly FaceResult _result = new FaceResult();

        public void Apply()
        {
            Applier.Like218 = Input.Plays218;
            if (Input.IsNeutral) { Applier.Release(Rig); return; }
            FaceMix.Mix(Recipes, "female", Input, _result);
            Applier.Apply(Rig, Recipes, _result);
        }

        public void Forget()
        {
            Input.Radius = 0f; Input.Vowel = null; Input.EyeOpen = 1f; Input.MouthOpen = 0f;
            Input.ClearDrags();
            Applier.Forget();
            Version++;
        }

        public void Reset() { Forget(); }
    }

    internal static class FaceSessions
    {
        private static readonly Dictionary<PoseController, FaceSession> _all = new Dictionary<PoseController, FaceSession>();
        public static FaceSession Get(PoseController pc, bool create)
        {
            FaceSession s;
            if (_all.TryGetValue(pc, out s) || create == false)
                return s;
            s = new FaceSession { Rig = new FaceRig { Target = pc } };
            foreach (KeyValuePair<string, Transform> b in pc.transform.children)
                s.Rig.Named["*_" + b.Key.Substring(3)] = b.Value; // cf_J_X -> *_J_X
            return _all[pc] = s;
        }
        public static void Prune() { }
    }
}

namespace HSPE.Reference.Hspe218
{
    using UnityEngine;

    /// <summary>The same head for 2.18's applier.</summary>
    internal sealed class FaceRig
    {
        public sealed class Group { public SkinnedMeshRenderer Renderer; public string Mesh; public FacePart Part; public string[] Keys, FullKeys; public int[] Indices; }
        public sealed class Link { public FacePart Part; public SkinnedMeshRenderer Source, Follower; public FBSTargetInfo.CloseOpen[] SourcePtn, FollowerPtn; }
        public PoseController Target;
        public readonly List<Group> Groups = new List<Group>();
        public readonly List<Link> Links = new List<Link>();
        public readonly Dictionary<string, Transform> Named = new Dictionary<string, Transform>();
        public Transform FindBone(string pattern) { Transform t; return Named.TryGetValue(pattern, out t) ? t : null; }
        public bool FindShape(string key, out SkinnedMeshRenderer r, out int index) { r = null; index = -1; return false; }
    }
}
