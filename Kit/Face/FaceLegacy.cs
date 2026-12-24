using System.Collections.Generic;

namespace HSPE.Kit.Face
{
    /// <summary>
    /// The drag points as HSPE 2.18 shipped them (face data without a dragVersion mark: scenes, presets and Face
    /// track keys saved by 2.18 and older). A face saved that way plays with exactly these moves, whatever
    /// face_recipes.txt / face_limits.csv say now, so old scenes look the same. Built in, never read from a file:
    /// the files describe the current points (dragVersion 2).
    /// </summary>
    internal static class FaceLegacy
    {
        internal const string Points218 = @"
[point BrowL]
bone *_J_Mayu_L
at 0.66 0.30
twin BrowR
x rot 0 0 -10
y pos 0 0.004 0

[point BrowR]
bone *_J_Mayu_R
at 0.34 0.30
twin BrowL
x rot 0 0 -10
y pos 0 0.004 0

[point LidL]
bone *_J_Eye02_L
at 0.64 0.40
twin LidR
y rot -15 0 0

[point LidR]
bone *_J_Eye02_R
at 0.36 0.40
twin LidL
y rot -15 0 0

[point CornerL]
bone *_J_Mouth_L
at 0.60 0.72
twin CornerR
x pos -0.004 0 0
y pos 0 0.004 0

[point CornerR]
bone *_J_Mouth_R
at 0.40 0.72
twin CornerL
x pos 0.004 0 0
y pos 0 0.004 0

[point LipUp]
bone *_J_Mouthup
at 0.50 0.69
y pos 0 0.003 0

[point LipLow]
bone *_J_MouthLow
at 0.50 0.76
y pos 0 0.004 0

[point Jaw]
bone *_J_ChinLow
at 0.50 0.88
y pos 0 0.008 0

[point MouthShift]
bone *_J_MouthMove
at 0.50 0.80
x pos -0.006 0 0
y pos 0 0.004 0

[point CheekL]
bone *_J_CheekUp_L
at 0.72 0.56
twin CheekR
y pos 0 0.003 0
x+ pattern mouth k39_fukure 100

[point CheekR]
bone *_J_CheekUp_R
at 0.28 0.56
twin CheekL
y pos 0 0.003 0
x- pattern mouth k39_fukure 100

[point Tongue]
at 0.50 0.84
y- pattern mouth k44_sitadasi_a 100
x+ pattern mouth k55_name_a 100
x- pattern mouth k56_name_b 100
";

        private static Dictionary<string, FacePoint> _points;

        /// <summary>Whether this axis (0 x, 1 y, 2 z) of a Legacy point moves something by its own rules: false for an
        /// axis 2.18's point had no line for (forward / back, the upper lids' and lips' left / right).</summary>
        public static bool Moves(string name, int axis)
        {
            FacePoint p = Find(name);
            if (p == null)
                return true; // a point 2.18 didn't have, or an extra bone: its own lines
            if ((axis == 0 ? p.X : axis == 1 ? p.Y : p.Z) != null)
                return true;
            foreach (PointShape s in p.Shapes)
                if (s.Axis == axis)
                    return true;
            return false;
        }

        /// <summary>The 2.18 point of that name, or null (a point 2.18 didn't have).</summary>
        public static FacePoint Find(string name)
        {
            if (_points == null)
            {
                Dictionary<string, FacePoint> d = new Dictionary<string, FacePoint>();
                foreach (FacePoint p in FaceRecipes.Parse(Points218).Points)
                    d[p.Name] = p;
                _points = d;
            }
            FacePoint found;
            return name != null && _points.TryGetValue(name, out found) ? found : null;
        }
    }
}
