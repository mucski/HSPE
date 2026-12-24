using HSPE.Kit.Face;
using UnityEngine;

namespace HSPE
{
    /// <summary>
    /// Lets other plugins drive the Face window's state: its drag points and mouth openness.
    /// Values go through the same FaceSession as the window, so saving, presets, the window's diagram and the
    /// Timeline face track all see them. c = the character's guideObject.transformTarget (where PoseController is).
    /// </summary>
    public static class FaceApi
    {
        public const int Version = 1;

        private static FaceSession Session(Component c, bool create)
        {
            PoseController pc = c != null ? c.GetComponent<PoseController>() : null;
            if (pc == null)
                return null;
            FaceSession s = FaceSessions.Get(pc, create);
            if (s != null && s.Valid == false)
                s.Rebind();
            return s != null && s.Valid ? s : null;
        }

        private static FacePoint Point(string name)
        {
            foreach (FacePoint p in FaceSessions.Recipes.Points)
                if (p.Name == name)
                    return p;
            return null;
        }

        public static bool Has(Component c, string point)
        {
            FacePoint p = Point(point);
            FaceSession s = Session(c, true);
            if (p == null || s == null)
                return false;
            return p.Bone == null ? p.Shapes.Count > 0 || p.Poses.Count > 0 : s.Rig.FindBone(p.Bone) != null;
        }

        private static bool FlipsX(FacePoint p, FaceSession s)
        {
            return p != null && p.Twin != null && FaceMix.ApiFlipsX(p, Point(p.Twin), s.Input);
        }

        /// <summary>A point's drag, -1..1. Giving a point and its Twin the same x (and y) mirrors the move wherever x
        /// slides the bones (mouth corners, cheeks); FullDrag tells which way +x goes for each point.</summary>
        public static void GetDrag(Component c, string point, out float x, out float y)
        {
            x = y = 0f;
            FaceSession s = Session(c, false);
            if (s == null)
                return;
            x = s.Input.Get(point, 0);
            if (FlipsX(Point(point), s))
                x = -x;
            y = s.Input.Get(point, 1);
        }

        public static void SetDrag(Component c, string point, float x, float y)
        {
            FaceSession s = Session(c, true);
            FacePoint p = Point(point);
            if (s == null || p == null)
                return;
            // (the point's forward / back value stays)
            s.Input.Set(point, 0, Mathf.Clamp(FlipsX(p, s) ? -x : x, -1f, 1f));
            s.Input.Set(point, 1, Mathf.Clamp(y, -1f, 1f));
            s.Apply();
            s.Version++; // the window refreshes its diagram
        }

        /// <summary>The forward / back value of a point (profile view), -1..1.</summary>
        public static float GetDragZ(Component c, string point)
        {
            FaceSession s = Session(c, false);
            return s != null ? s.Input.Get(point, 2) : 0f;
        }

        public static void SetDragZ(Component c, string point, float z)
        {
            FaceSession s = Session(c, true);
            if (s == null || Point(point) == null)
                return;
            s.Input.Set(point, 2, Mathf.Clamp(z, -1f, 1f));
            s.Apply();
            s.Version++;
        }

        public static float GetMouthOpen(Component c)
        {
            FaceSession s = Session(c, false);
            return s != null ? s.Input.MouthOpen : 0f;
        }

        public static void SetMouthOpen(Component c, float v)
        {
            FaceSession s = Session(c, true);
            if (s == null)
                return;
            s.Input.MouthOpen = Mathf.Clamp01(v);
            s.Apply();
            s.Version++;
        }

        public static string Twin(string point)
        {
            FacePoint p = Point(point);
            return p != null ? p.Twin : null;
        }

        // World displacement of the point's bone at a full drag on axis 0 (x) / 1 (y) when that axis is a
        // position line; zero for rotation / shape-only axes. By the limits this character's face has now (a face
        // saved by 2.18 keeps its own moves), in GetDrag / SetDrag's x.
        public static Vector3 FullDrag(Component c, string point, int axis)
        {
            FacePoint p = Point(point);
            FaceSession s = Session(c, false);
            if (p == null || s == null || p.Bone == null)
                return Vector3.zero;
            BoneLine line = FaceMix.LineFor(p, axis == 0 ? 0 : 1, s.Input);
            Transform t = s.Rig.FindBone(p.Bone);
            if (line == null || line.Rotation || t == null || t.parent == null)
                return Vector3.zero;
            Vector3 v = t.parent.TransformVector(new Vector3(line.Value.X, line.Value.Y, line.Value.Z));
            return axis == 0 && FlipsX(p, s) ? -v : v;
        }

        public static Transform Bone(Component c, string point)
        {
            FacePoint p = Point(point);
            FaceSession s = Session(c, true);
            return p != null && s != null && p.Bone != null ? s.Rig.FindBone(p.Bone) : null;
        }
    }
}
