using System;
using System.Collections.Generic;
using System.Globalization;

namespace HSPE.Reference.Ero219
{
    internal enum FacePart { Brows, Eyes, Mouth }

    internal struct V3
    {
        public float X, Y, Z;
        public V3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) { return new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static V3 operator *(V3 a, float s) { return new V3(a.X * s, a.Y * s, a.Z * s); }
        public bool IsZero { get { return X == 0f && Y == 0f && Z == 0f; } }
    }

    /// <summary>A blend shape: Mesh == null = a PATTERN key applied to every mesh group of the part; else one exact name.</summary>
    internal sealed class ShapeLine
    {
        public FacePart Part; public string Mesh; public string Name; public float Weight;
        /// <summary>2.19.0: drag-point pattern lines only - write the key on this one mesh (alias, e.g. "tongue"), not on
        /// every mesh of the part. The key then reads "tongue@mouth|k44_sitadasi_a".</summary>
        public string Only;
        private string _key;
        /// <summary>"part|key" for patterns, "mesh|name" for exact shapes - built once (the mixer runs per frame under Timeline).</summary>
        public string Key { get { return _key ?? (_key = (Only != null && Mesh == null ? Only + "@" : "") + (Mesh ?? FaceRecipes.PartName(Part)) + "|" + Name); } }
    }
    internal sealed class BoneLine { public FacePart Part; public string Bone; public bool Rotation; public V3 Value; }

    internal sealed class FaceEntry
    {
        public string Name;
        public float Angle;
        public string Sex; // null = both
        public readonly List<ShapeLine> Shapes = new List<ShapeLine>();
        public readonly List<BoneLine> Bones = new List<BoneLine>();
    }

    /// <summary>
    /// A blend shape driven by one direction of a point's drag (x+ / x- / y+ / y- / z+ / z- lines). These ADD to the
    /// face (2.19.0): they never take a part over, so a cheek puff or the tongue leaves the rest of the mouth alone.
    /// </summary>
    internal sealed class PointShape { public int Axis; public int Sign; public ShapeLine Line; }

    /// <summary>
    /// 2.19.0: one bone a drag axis moves: the offset at a full drag one way (Neg: left / down / back) and the other
    /// (Pos: right / up / forward). Recipe x / y / z lines give Neg = -Pos; face_limits.csv can set both.
    /// Bone null = the point's own bone.
    /// </summary>
    /// <summary>
    /// 2.19.0: a shape set for the corners of a point's drag box (face_limits.csv rows like "(left, forward, up)"):
    /// At[node] = the weight with the dot fully that way, node = (x+1)*9 + (y+1)*3 + (z+1), x+ = HER left, y+ = up,
    /// z+ = forward. The middle is 0, nodes nobody listed are 0; in between it blends (trilinear).
    /// </summary>
    internal sealed class PoseShape
    {
        public ShapeLine Line;
        public readonly float[] At = new float[27];

        public static int Node(int x, int y, int z) { return (x + 1) * 9 + (y + 1) * 3 + (z + 1); }

        /// <summary>The weight at drag d (x, y, z in -1..1).</summary>
        public float Weight(float x, float y, float z)
        {
            int nx = x >= 0f ? 1 : -1, ny = y >= 0f ? 1 : -1, nz = z >= 0f ? 1 : -1;
            float tx = Mathf01(x * nx), ty = Mathf01(y * ny), tz = Mathf01(z * nz);
            float w = 0f;
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    for (int k = 0; k < 2; k++)
                    {
                        float f = (i == 1 ? tx : 1f - tx) * (j == 1 ? ty : 1f - ty) * (k == 1 ? tz : 1f - tz);
                        if (f != 0f)
                            w += f * At[Node(i * nx, j * ny, k * nz)];
                    }
            return w;
        }

        private static float Mathf01(float v) { return v < 0f ? 0f : v > 1f ? 1f : v; }
    }

    internal sealed class AxisLine { public int Axis; public string Bone; public bool Rotation; public V3 Neg, Pos; }

    internal sealed class FacePoint
    {
        public string Name, Bone, Twin;
        public float AtX, AtY;
        /// <summary>2.19.0: where the dot sits on the drawing, in the sketch's pixels (1255 x 1043, from the top-left):
        /// "front x y" / "profile x y [L|R]". Old "at" / "side" lines are converted.</summary>
        public float FrontX, FrontY;
        /// <summary>2.19.0: "reach x y z" - how far the dot travels for a full drag, per axis (1 = the usual).</summary>
        public float ReachX = 1f, ReachY = 1f, ReachZ = 1f;
        public BoneLine X, Y, Z; // offset at full drag right / up (front view) / forward (profile view)
        /// <summary>2.19.0: what the drag moves (the mixer uses these; X / Y / Z stay for the API).</summary>
        public readonly List<AxisLine> Lines = new List<AxisLine>();
        public readonly List<PointShape> Shapes = new List<PointShape>();
        /// <summary>2.19.0: shapes set per corner of the drag box (face_limits.csv only).</summary>
        public readonly List<PoseShape> Poses = new List<PoseShape>();
        /// <summary>2.19.0: true when face_limits.csv set this point's lines.</summary>
        public bool FromLimits;

        /// <summary>Points built in code (extra bones) only set X / Y / Z: their axis lines, made from those.</summary>
        public void LinesFromAxes()
        {
            if (Lines.Count != 0)
                return;
            BoneLine[] axes = { X, Y, Z };
            for (int i = 0; i < 3; i++)
                if (axes[i] != null)
                    Lines.Add(new AxisLine { Axis = i, Bone = axes[i].Bone, Rotation = axes[i].Rotation, Pos = axes[i].Value, Neg = axes[i].Value * -1f });
        }
        /// <summary>2.19.0: "twin X same" - Shift moves the twin the same way (eyes look together) instead of mirrored.</summary>
        public bool TwinSame;
        /// <summary>2.19.0: "profile x y [L|R]" - where the point sits on the profile view; there a
        /// left-right drag moves it forward / back (its z line) and up-down is the same value as in the front view.</summary>
        public bool HasSide;
        public float SideX, SideY;
        public string SideLabel;
        /// <summary>2.19.0: "shape oval" - drawn as an oval (the tongue); "color RRGGBB" - its dot colour.</summary>
        public bool Oval;
        public string Color;
    }

    /// <summary>
    /// The face recipes file (Unity-free, unit-tested): moods, vowels, drag points and ignored keys. Blend shapes are
    /// referenced by pattern KEY ("e01_yorokobi_op" - every face mesh of the part that has it) or by exact name, bones
    /// by pattern ("*_J_X" = cf_J_X or cm_J_X), so other heads with other numbering still work. Bad lines are
    /// collected in Errors and skipped; everything valid still loads.
    /// </summary>
    internal sealed class FaceRecipes
    {
        public readonly List<FaceEntry> Moods = new List<FaceEntry>();
        public readonly List<FaceEntry> Vowels = new List<FaceEntry>();
        public readonly List<FaceEntry> Neutrals = new List<FaceEntry>(); // the default face: takes the weight the moods leave
        public readonly List<FaceEntry> Closed = new List<FaceEntry>();   // eyes fully closed (for shapes without a _cl partner)
        public readonly List<FaceEntry> Opened = new List<FaceEntry>();   // mouth fully open (for shapes without an _op partner)

        /// <summary>The entry of this sex (or the sex-less one) from a list, or null.</summary>
        public static FaceEntry ForSex(List<FaceEntry> list, string sex)
        {
            FaceEntry any = null;
            foreach (FaceEntry e in list)
            {
                if (e.Sex == sex)
                    return e;
                if (e.Sex == null && any == null)
                    any = e;
            }
            return any;
        }
        public readonly List<FacePoint> Points = new List<FacePoint>();
        public readonly List<string> Ignores = new List<string>();
        public readonly List<string> Errors = new List<string>();

        private static readonly char[] Space = { ' ', '\t' };

        public static string PartName(FacePart p)
        {
            return p == FacePart.Brows ? "brows" : p == FacePart.Eyes ? "eyes" : "mouth";
        }

        public static FaceRecipes Parse(string text)
        {
            FaceRecipes r = new FaceRecipes();
            FaceEntry entry = null;
            FacePoint point = null;
            string[] lines = (text ?? "").Replace("\r", "").Split('\n');
            for (int n = 0; n < lines.Length; n++)
            {
                string line = lines[n];
                int hash = line.IndexOf('#');
                if (hash >= 0)
                    line = line.Substring(0, hash);
                line = line.Trim();
                if (line.Length == 0)
                    continue;
                string[] w = line.Split(Space, StringSplitOptions.RemoveEmptyEntries);
                string where = "line " + (n + 1) + ": ";
                if (line[0] == '[')
                {
                    entry = null;
                    point = null;
                    string[] h = line.Trim('[', ']').Split(Space, StringSplitOptions.RemoveEmptyEntries);
                    if (h.Length >= 3 && h[0] == "mood")
                    {
                        float angle;
                        if (TryFloat(h[2], out angle))
                        {
                            entry = new FaceEntry { Name = h[1], Angle = Wrap(angle), Sex = h.Length >= 4 ? h[3] : null };
                            r.Moods.Add(entry);
                            continue;
                        }
                    }
                    else if (h.Length >= 1 && (h[0] == "neutral" || h[0] == "closed" || h[0] == "open"))
                    {
                        entry = new FaceEntry { Name = h[0], Sex = h.Length >= 2 ? h[1] : null };
                        (h[0] == "neutral" ? r.Neutrals : h[0] == "closed" ? r.Closed : r.Opened).Add(entry);
                        continue;
                    }
                    else if (h.Length >= 2 && h[0] == "vowel")
                    {
                        entry = new FaceEntry { Name = h[1], Sex = h.Length >= 3 ? h[2] : null };
                        r.Vowels.Add(entry);
                        continue;
                    }
                    else if (h.Length >= 2 && h[0] == "point")
                    {
                        point = new FacePoint { Name = h[1] };
                        r.Points.Add(point);
                        continue;
                    }
                    r.Errors.Add(where + "bad header \"" + line + "\"");
                    continue;
                }
                if (w.Length == 2 && w[0] == "ignore")
                {
                    r.Ignores.Add(w[1]);
                    continue;
                }
                if (point != null && ParsePointLine(point, w))
                    continue;
                FacePart part;
                if (entry != null && TryPart(w[0], out part))
                {
                    float weight;
                    if (w.Length == 4 && w[1] == "pattern" && TryFloat(w[3], out weight))
                    {
                        entry.Shapes.Add(new ShapeLine { Part = part, Mesh = null, Name = w[2], Weight = weight });
                        continue;
                    }
                    if (w.Length == 5 && w[1] == "shape" && TryFloat(w[4], out weight))
                    {
                        entry.Shapes.Add(new ShapeLine { Part = part, Mesh = w[2], Name = w[3], Weight = weight });
                        continue;
                    }
                    if (w.Length == 7 && w[1] == "bone" && (w[3] == "pos" || w[3] == "rot"))
                    {
                        V3 v;
                        if (TryV3(w, 4, out v))
                        {
                            entry.Bones.Add(new BoneLine { Part = part, Bone = w[2], Rotation = w[3] == "rot", Value = v });
                            continue;
                        }
                    }
                }
                r.Errors.Add(where + "can't read \"" + line + "\"");
            }
            return r;
        }

        private static bool ParsePointLine(FacePoint p, string[] w)
        {
            if (w.Length == 2 && w[0] == "bone") { p.Bone = w[1]; return true; }
            if (w.Length == 2 && w[0] == "twin") { p.Twin = w[1]; return true; }
            if (w.Length == 3 && w[0] == "twin" && w[2] == "same") { p.Twin = w[1]; p.TwinSame = true; return true; }
            if (w.Length == 2 && w[0] == "shape" && w[1] == "oval") { p.Oval = true; return true; }
            if (w.Length == 2 && w[0] == "color")
            {
                string named = NamedColor(w[1]);
                if (named == null && w[1].Length != 6)
                    return false;
                p.Color = named ?? "#" + w[1]; // no '#' in the file: it starts a comment
                return true;
            }
            if (w.Length == 4 && w[0] == "reach")
                return TryFloat(w[1], out p.ReachX) && TryFloat(w[2], out p.ReachY) && TryFloat(w[3], out p.ReachZ)
                    && p.ReachX > 0f && p.ReachY > 0f && p.ReachZ > 0f;
            // 2.19.0: sketch pixels (the drawing is 1255 x 1043)
            if (w.Length == 3 && w[0] == "front")
                return TryFloat(w[1], out p.FrontX) && TryFloat(w[2], out p.FrontY);
            if ((w.Length == 3 || w.Length == 4) && w[0] == "profile")
            {
                if (TryFloat(w[1], out p.SideX) == false || TryFloat(w[2], out p.SideY) == false)
                    return false;
                p.HasSide = true;
                p.SideLabel = w.Length == 4 ? w[3] : null;
                return true;
            }
            // older "at" / "side" lines (fractions of the old drawing), moved onto the new one
            if (w.Length == 3 && w[0] == "at")
            {
                if (TryFloat(w[1], out p.AtX) == false || TryFloat(w[2], out p.AtY) == false)
                    return false;
                p.FrontX = 852f + (p.AtX - 0.5f) / 0.344f * 394f;
                p.FrontY = 508.5f + (p.AtY - 0.547f) / 0.4375f * 501f;
                return true;
            }
            if ((w.Length == 3 || w.Length == 4) && w[0] == "side")
            {
                float sx, sy;
                if (TryFloat(w[1], out sx) == false || TryFloat(w[2], out sy) == false)
                    return false;
                p.SideX = (sx - 0.12f) * 2548f + 22f;
                p.SideY = (sy - 0.61f) * 2152f + 396f;
                p.HasSide = true;
                p.SideLabel = w.Length == 4 ? w[3] : null;
                return true;
            }
            // x / y / z pos|rot a b c [bone <other bone>] : the bone offset at a full drag (another bone than the point's own)
            if ((w.Length == 5 || (w.Length == 7 && w[5] == "bone")) && (w[0] == "x" || w[0] == "y" || w[0] == "z") && (w[1] == "pos" || w[1] == "rot"))
            {
                V3 v;
                if (TryV3(w, 2, out v) == false)
                    return false;
                BoneLine axis = new BoneLine { Bone = w.Length == 7 ? w[6] : p.Bone, Rotation = w[1] == "rot", Value = v };
                if (w[0] == "x") p.X = axis; else if (w[0] == "y") p.Y = axis; else p.Z = axis;
                p.Lines.Add(new AxisLine { Axis = w[0] == "x" ? 0 : w[0] == "y" ? 1 : 2, Bone = w.Length == 7 ? w[6] : null, Rotation = w[1] == "rot", Pos = v, Neg = v * -1f });
                return true;
            }
            // x+ / x- / y+ / y- / z+ / z- : a blend shape driven by one direction of the drag (0..1 of the weight)
            if (w.Length >= 5 && w[0].Length == 2 && (w[0][0] == 'x' || w[0][0] == 'y' || w[0][0] == 'z') && (w[0][1] == '+' || w[0][1] == '-'))
            {
                FacePart part;
                float weight;
                ShapeLine line = null;
                if (w.Length == 5 && w[1] == "pattern" && TryPart(w[2], out part) && TryFloat(w[4], out weight))
                    line = new ShapeLine { Part = part, Mesh = null, Name = w[3], Weight = weight };
                // 2.19.0: "... pattern <part> <key> <w> only <mesh>" - just that mesh (the tongue without lips / teeth)
                else if (w.Length == 7 && w[1] == "pattern" && w[5] == "only" && TryPart(w[2], out part) && TryFloat(w[4], out weight))
                    line = new ShapeLine { Part = part, Mesh = null, Name = w[3], Weight = weight, Only = w[6] };
                else if (w.Length == 6 && w[1] == "shape" && TryPart(w[2], out part) && TryFloat(w[5], out weight))
                    line = new ShapeLine { Part = part, Mesh = w[3], Name = w[4], Weight = weight };
                if (line == null)
                    return false;
                p.Shapes.Add(new PointShape { Axis = w[0][0] == 'x' ? 0 : w[0][0] == 'y' ? 1 : 2, Sign = w[0][1] == '+' ? 1 : -1, Line = line });
                return true;
            }
            return false;
        }

        /// <summary>2.19.0: "color blue" etc. - the diagram's palette (null = not a name).</summary>
        internal static string NamedColor(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "blue": return "#5B8CFF";
                case "pink": case "red": return "#F0616D";
                case "orange": return "#F0A35B";
                case "green": return "#3DD68C";
                case "purple": return "#B062D8";
                case "grey": case "gray": return "#979DAB";
                default: return null;
            }
        }

        internal static bool TryPartName(string s, out FacePart part) { return TryPart(s, out part); }

        private static bool TryPart(string s, out FacePart part)
        {
            switch (s)
            {
                case "brows": part = FacePart.Brows; return true;
                case "eyes": part = FacePart.Eyes; return true;
                case "mouth": part = FacePart.Mouth; return true;
                default: part = FacePart.Eyes; return false;
            }
        }

        private static bool TryV3(string[] w, int start, out V3 v)
        {
            v = new V3();
            return TryFloat(w[start], out v.X) && TryFloat(w[start + 1], out v.Y) && TryFloat(w[start + 2], out v.Z);
        }

        internal static bool TryFloat(string s, out float f)
        {
            if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f))
                return true;
            // 2.19.0: a decimal comma ("0,004", typed or saved on a PC set to a comma-decimal language)
            int comma = s.IndexOf(',');
            return comma >= 0 && s.IndexOf(',', comma + 1) < 0 && s.IndexOf('.') < 0
                && float.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out f);
        }

        private static float Wrap(float a)
        {
            a %= 360f;
            return a < 0f ? a + 360f : a;
        }

        /// <summary>"*_J_X" matches cf_J_X and cm_J_X; anything else must match exactly.</summary>
        public static bool BoneMatches(string pattern, string name)
        {
            if (pattern == null || name == null)
                return false;
            if (pattern.StartsWith("*_", StringComparison.Ordinal))
            {
                string rest = pattern.Substring(1); // "_J_X"
                return name.Length == rest.Length + 2 && name.EndsWith(rest, StringComparison.Ordinal) && (name.StartsWith("cf", StringComparison.Ordinal) || name.StartsWith("cm", StringComparison.Ordinal));
            }
            return pattern == name;
        }

        /// <summary>
        /// A group's pattern keys: the text after the last '.', minus the mesh tag the group's names end with
        /// ("_mu", "_ha" ...; none for the male head). "bs02_mayuge.e01_yorokobi_op_mu" -> "e01_yorokobi_op".
        /// </summary>
        public static string[] Keys(IList<string> groupNames)
        {
            string[] keys = new string[groupNames.Count];
            for (int i = 0; i < keys.Length; i++)
            {
                string n = groupNames[i];
                int dot = n.LastIndexOf('.');
                keys[i] = dot >= 0 ? n.Substring(dot + 1) : n;
            }
            string suffix = CommonSuffix(keys);
            if (suffix.Length != 0)
            {
                for (int i = 0; i < keys.Length; i++)
                    keys[i] = keys[i].Substring(0, keys[i].Length - suffix.Length);
                return keys;
            }
            // One stray name used to stop the tag from being stripped at all. Stock heads 01 / 03 / 04 have
            // a 57th teeth shape "キー 57" (no "_ha") and a tongue backup "k39_fukure_sita_bak", so every teeth /
            // tongue key kept its "_ha" / "_sita" and never matched the mouth: the teeth stayed shut. Now the tag
            // most names end with is stripped from those names; the odd ones keep their names (and match nothing).
            suffix = DominantTag(keys);
            if (suffix.Length != 0)
                for (int i = 0; i < keys.Length; i++)
                    if (keys[i].Length > suffix.Length && keys[i].EndsWith(suffix, StringComparison.Ordinal))
                        keys[i] = keys[i].Substring(0, keys[i].Length - suffix.Length);
            return keys;
        }

        /// <summary>
        /// The last "_xxx" part at least 3 in 4 names of the group end with - never the open / closed state
        /// ("_op" / "_cl"), which belongs to the key. "" when there is no such part.
        /// </summary>
        private static string DominantTag(string[] keys)
        {
            if (keys.Length < 2)
                return "";
            Dictionary<string, int> count = new Dictionary<string, int>();
            foreach (string k in keys)
            {
                int us = k.LastIndexOf('_');
                if (us <= 0 || us == k.Length - 1)
                    continue;
                string tag = k.Substring(us);
                int c;
                count.TryGetValue(tag, out c);
                count[tag] = c + 1;
            }
            string best = "";
            int bestCount = 0;
            foreach (KeyValuePair<string, int> p in count)
                if (p.Value > bestCount)
                {
                    best = p.Key;
                    bestCount = p.Value;
                }
            if (best == "_op" || best == "_cl" || bestCount * 4 < keys.Length * 3)
                return "";
            return best;
        }

        private static string CommonSuffix(string[] keys)
        {
            if (keys.Length < 2)
                return "";
            string first = keys[0];
            int len = first.Length;
            for (int i = 1; i < keys.Length; i++)
            {
                string k = keys[i];
                int m = 0;
                while (m < len && m < k.Length && first[first.Length - 1 - m] == k[k.Length - 1 - m])
                    m++;
                len = m;
            }
            // only a whole "_xxx" part counts (never eat into the key itself), and never the whole key
            string s = first.Substring(first.Length - len);
            int us = s.IndexOf('_');
            if (us < 0)
                return "";
            s = s.Substring(us);
            if (s == "_op" || s == "_cl")
                return ""; // a group of only open (or closed) shapes: the state is part of every key
            for (int i = 0; i < keys.Length; i++)
                if (keys[i].Length <= s.Length)
                    return "";
            return s;
        }
    }
}
