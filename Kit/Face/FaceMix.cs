using System.Collections.Generic;

namespace HSPE.Kit.Face
{
    internal sealed class FaceResult
    {
        public readonly Dictionary<string, float> Patterns = new Dictionary<string, float>(); // "eyes|e01_yorokobi_op" -> weight 0..100
        public readonly Dictionary<string, float> Shapes = new Dictionary<string, float>();   // "mesh|exact name" -> weight
        public readonly HashSet<string> MouthShapes = new HashSet<string>();                  // Shapes keys that belong to the mouth
        public readonly Dictionary<string, V3> BonePos = new Dictionary<string, V3>();        // bone pattern -> local position offset
        public readonly Dictionary<string, V3> BoneRot = new Dictionary<string, V3>();        // bone pattern -> local euler offset
        // drag-point shapes (cheek puff, tongue) ADD to whatever the shape already shows; they never take a part over
        public readonly Dictionary<string, float> AddPatterns = new Dictionary<string, float>(); // "part|key" -> weight added
        public readonly Dictionary<string, float> AddShapes = new Dictionary<string, float>();   // "mesh|exact name" -> weight added
        public bool UsesBrows, UsesEyes, UsesMouth; // a part the mix drives: its other keys get zeroed

        public void Clear()
        {
            Patterns.Clear();
            Shapes.Clear();
            AddPatterns.Clear();
            AddShapes.Clear();
            MouthShapes.Clear();
            BonePos.Clear();
            BoneRot.Clear();
            UsesBrows = UsesEyes = UsesMouth = false;
        }

        public bool Uses(FacePart p)
        {
            return p == FacePart.Brows ? UsesBrows : p == FacePart.Eyes ? UsesEyes : UsesMouth;
        }
    }

    internal sealed class FaceInput
    {
        public float Angle;          // degrees, 0 = right, counter-clockwise
        public float Radius;         // 0 = neutral .. 1 = full mood
        public string Vowel;         // null = none
        public float EyeOpen = 1f;   // 1 = as the mood has them .. 0 = closed (Studio's eye slider can't reach held shapes)
        public float MouthOpen;      // 0 = as the mood has it .. 1 = open (same for Studio's mouth slider)
        public Dictionary<string, float[]> Drags = new Dictionary<string, float[]>(); // point -> {dx, dy, dz}, -1..1 (old data: {dx, dy})

        /// <summary>What the drags mean. Legacy (1) = the points as HSPE 2.18 moved them (FaceLegacy): face data saved
        /// without a "dragVersion" mark. Current (2) = face_recipes.txt / face_limits.csv. New faces are Current; a
        /// face keeps its version while it is edited, and becomes Current once its drags are reset or, when it has
        /// none (a 2.18 mood), at its first drag.</summary>
        public int DragVersion = Current;
        public const int Legacy = 1, Current = 2;

        /// <summary>Drags with the OTHER meaning; they add to Drags. Used while a Face track blends a key of each
        /// version (the two cross-fade instead of switching meaning halfway), and for what the user drags on a Legacy
        /// face along an axis 2.18's point didn't have (Set). Empty otherwise.</summary>
        public Dictionary<string, float[]> OtherDrags = new Dictionary<string, float[]>();

        /// <summary>One axis of a drag value (0 when the array is shorter: older data has no z).</summary>
        public static float Axis(float[] d, int i) { return d != null && i < d.Length ? d[i] : 0f; }

        /// <summary>A drag array with all three axes (copies; never returns the caller's array).</summary>
        public static float[] Full(float[] d) { return new[] { Axis(d, 0), Axis(d, 1), Axis(d, 2) }; }

        public static bool IsZero(float[] d) { return Axis(d, 0) == 0f && Axis(d, 1) == 0f && Axis(d, 2) == 0f; }
        public List<FacePoint> ExtraPoints = new List<FacePoint>(); // runtime points for bones the recipes don't know (not saved)

        public bool IsNeutral
        {
            get
            {
                if (Radius > 0f || Vowel != null || EyeOpen < 1f || MouthOpen > 0f)
                    return false;
                return NoDrags(Drags) && NoDrags(OtherDrags);
            }
        }

        /// <summary>True when no drag of the dictionary moves its point.</summary>
        public static bool NoDrags(Dictionary<string, float[]> drags)
        {
            foreach (KeyValuePair<string, float[]> p in drags)
                if (p.Value != null && IsZero(p.Value) == false)
                    return false;
            return true;
        }

        public bool HasDrags { get { return Drags.Count != 0 || OtherDrags.Count != 0; } }

        /// <summary>The meaning a drag made now gets (Set): a face without drags has none to keep.</summary>
        public int EditVersion { get { return NoDrags(Drags) && NoDrags(OtherDrags) ? Current : DragVersion; } }

        /// <summary>True when the face plays by 2.18's rules alone (FaceApplier).</summary>
        public bool Plays218 { get { return DragVersion == Legacy && NoDrags(OtherDrags); } }

        private static int Other(int version) { return version == Legacy ? Current : Legacy; }

        /// <summary>One axis of a point as the face shows it, both meanings together: where its dot is. A value 2.18
        /// saved on an axis that moved nothing there (the upper lids' left / right) reads 0.</summary>
        public float Get(string point, int axis)
        {
            return Shown(Drags, DragVersion, point, axis) + Shown(OtherDrags, Other(DragVersion), point, axis);
        }

        private static float Shown(Dictionary<string, float[]> drags, int version, string point, int axis)
        {
            float[] d;
            if (drags.Count == 0 || drags.TryGetValue(point, out d) == false)
                return 0f;
            return version == Legacy && FaceLegacy.Moves(point, axis) == false ? 0f : Axis(d, axis);
        }

        /// <summary>
        /// The user (or the API) drags one axis of a point to v. The face keeps its version; an axis 2.18's point
        /// didn't have moves by the current limits, on top of the 2.18 drags. A face without drags takes the
        /// current meaning first.
        /// </summary>
        public void Set(string point, int axis, float v)
        {
            if (DragVersion != EditVersion)
                ClearDrags();
            bool swap = DragVersion == Legacy && FaceLegacy.Moves(point, axis) == false;
            Dictionary<string, float[]> into = swap ? OtherDrags : Drags, rest = swap ? Drags : OtherDrags;
            v -= Shown(rest, swap ? DragVersion : Other(DragVersion), point, axis);
            v = v < -1f ? -1f : v > 1f ? 1f : v;
            float[] d;
            if (into.TryGetValue(point, out d) == false || d == null || d.Length < 3)
            {
                if (v == 0f && d == null)
                    return;
                into[point] = d = Full(d);
            }
            d[axis] = v;
        }

        /// <summary>One point back to the middle.</summary>
        public void ResetPoint(string point)
        {
            Drags.Remove(point);
            OtherDrags.Remove(point);
        }

        /// <summary>Clears every drag; the face then takes the current meaning (nothing it shows depends on it).</summary>
        public void ClearDrags()
        {
            Drags.Clear();
            OtherDrags.Clear();
            DragVersion = Current;
        }

        /// <summary>
        /// Value equality (tolerance 1e-4): Timeline's auto-key compares a track's old and new value with Equals -
        /// by reference it saw a "change" on every read and keyed constantly.
        /// </summary>
        public override bool Equals(object obj)
        {
            FaceInput o = obj as FaceInput;
            if (o == null)
                return false;
            if (ReferenceEquals(o, this))
                return true;
            if (Near(Radius, o.Radius) == false || Vowel != o.Vowel || Near(EyeOpen, o.EyeOpen) == false || Near(MouthOpen, o.MouthOpen) == false)
                return false;
            if (Radius > 0.0001f && Near(Angle, o.Angle) == false)
                return false; // the angle means nothing at the centre
            if (DragVersion != o.DragVersion && (NoDrags(Drags) == false || NoDrags(o.Drags) == false))
                return false; // the same numbers move the points differently
            return SameDrags(Drags, o.Drags) && SameDrags(o.Drags, Drags) && SameDrags(OtherDrags, o.OtherDrags) && SameDrags(o.OtherDrags, OtherDrags);
        }

        private static bool SameDrags(Dictionary<string, float[]> a, Dictionary<string, float[]> b)
        {
            foreach (KeyValuePair<string, float[]> p in a)
            {
                float[] d;
                b.TryGetValue(p.Key, out d);
                for (int i = 0; i < 3; i++)
                    if (Near(Axis(p.Value, i), Axis(d, i)) == false)
                        return false;
            }
            return true;
        }

        private static bool Near(float a, float b) { return (a > b ? a - b : b - a) <= 0.0001f; }

        public override int GetHashCode()
        {
            return (Vowel != null ? Vowel.GetHashCode() : 0) ^ Drags.Count;
        }

        /// <summary>A copy for undo / clipboard (drag arrays copied; ExtraPoints shared - they are rig data).</summary>
        public FaceInput Clone()
        {
            FaceInput c = new FaceInput { ExtraPoints = ExtraPoints };
            c.CopyFrom(this);
            return c;
        }

        /// <summary>Takes another input's values (keeps this one's ExtraPoints).</summary>
        public void CopyFrom(FaceInput o)
        {
            Angle = o.Angle;
            Radius = o.Radius;
            Vowel = o.Vowel;
            EyeOpen = o.EyeOpen;
            MouthOpen = o.MouthOpen;
            DragVersion = o.DragVersion;
            CopyDrags(o.Drags, Drags);
            CopyDrags(o.OtherDrags, OtherDrags);
        }

        private static void CopyDrags(Dictionary<string, float[]> from, Dictionary<string, float[]> to)
        {
            to.Clear();
            foreach (KeyValuePair<string, float[]> p in from)
                if (p.Value != null)
                    to[p.Key] = Full(p.Value);
        }
    }

    /// <summary>
    /// Unity-free mixing: pad mood (two neighbouring moods by angle, scaled by radius), the default face for what the
    /// moods leave, the vowel replacing the MOUTH lines, eye closing / mouth opening, then drag offsets. Called only
    /// when an input changes, never per frame.
    /// </summary>
    internal static class FaceMix
    {
        private static FaceRecipes _moodsFor;
        private static string _moodsSex;

        /// <summary>Moods() for the mixer, re-sorted only when the recipes or the sex change.</summary>
        private static void CachedMoods(FaceRecipes r, string sex)
        {
            if (ReferenceEquals(r, _moodsFor) && sex == _moodsSex)
                return;
            Moods(r, sex, _moods);
            _moodsFor = r;
            _moodsSex = sex;
        }

        /// <summary>The moods usable for this sex (null-sex entries always), sorted by angle.</summary>
        public static void Moods(FaceRecipes r, string sex, List<FaceEntry> into)
        {
            into.Clear();
            foreach (FaceEntry e in r.Moods)
                if (e.Sex == null || e.Sex == sex)
                    into.Add(e);
            into.Sort((x, y) => x.Angle.CompareTo(y.Angle));
        }

        public static void PadWeights(List<FaceEntry> moods, float angle, float radius, out int a, out int b, out float wa, out float wb)
        {
            a = b = -1;
            wa = wb = 0f;
            if (moods.Count == 0 || radius <= 0f)
                return;
            if (radius > 1f)
                radius = 1f;
            angle %= 360f;
            if (angle < 0f)
                angle += 360f;
            if (moods.Count == 1)
            {
                a = b = 0;
                wa = radius;
                return;
            }
            // the last mood whose angle <= angle (wrapping to the last one when angle is before the first)
            a = moods.Count - 1;
            for (int i = 0; i < moods.Count; i++)
                if (moods[i].Angle <= angle)
                    a = i;
            b = (a + 1) % moods.Count;
            float span = moods[b].Angle - moods[a].Angle;
            if (span <= 0f)
                span += 360f;
            float into = angle - moods[a].Angle;
            if (into < 0f)
                into += 360f;
            float t = into / span;
            wa = (1f - t) * radius;
            wb = t * radius;
        }

        private static readonly List<FaceEntry> _moods = new List<FaceEntry>();
        private static readonly List<string> _keys = new List<string>();

        /// <param name="known">"part|key" of every pattern key the head has (to find _cl / _op partners); null = assume none.</param>
        public static void Mix(FaceRecipes r, string sex, FaceInput input, FaceResult into, HashSet<string> known = null)
        {
            into.Clear();
            FaceEntry vowel = null;
            if (input.Vowel != null)
                foreach (FaceEntry v in r.Vowels)
                    if (v.Name == input.Vowel && (v.Sex == null || v.Sex == sex))
                        vowel = v;
            FaceEntry neutral = FaceRecipes.ForSex(r.Neutrals, sex);

            CachedMoods(r, sex);
            int a, b;
            float wa, wb;
            PadWeights(_moods, input.Angle, input.Radius, out a, out b, out wa, out wb);
            if (a >= 0)
                Add(_moods[a], wa, vowel != null, into);
            if (b >= 0 && b != a)
                Add(_moods[b], wb, vowel != null, into);
            // the default face fills what the moods leave (half a mood = half mood + half default, not half-closed eyes)
            float total = a >= 0 ? (b != a ? wa + wb : wa) : 0f;
            if (neutral != null && total > 0f && total < 1f)
                Add(neutral, 1f - total, vowel != null, into);
            if (vowel != null)
                Add(vowel, 1f, false, into);

            float close = 1f - Clamp01(input.EyeOpen);
            if (close > 0f)
            {
                if (into.UsesEyes == false && neutral != null)
                    AddPart(neutral, 1f, FacePart.Eyes, true, into);
                Shift(into, "eyes|", close, false, known, FaceRecipes.ForSex(r.Closed, sex), FacePart.Eyes);
                // the game closes the brows with the eyes too (they have _cl / _op pairs on female heads)
                if (HasClosedKeys(known, "brows|"))
                {
                    if (into.UsesBrows == false && neutral != null)
                        AddPart(neutral, 1f, FacePart.Brows, true, into);
                    Shift(into, "brows|", close, false, known, FaceRecipes.ForSex(r.Closed, sex), FacePart.Brows);
                }
            }
            float open = Clamp01(input.MouthOpen);
            if (open > 0f)
            {
                if (into.UsesMouth == false && neutral != null)
                    AddPart(neutral, 1f, FacePart.Mouth, true, into);
                Shift(into, "mouth|", open, true, known, FaceRecipes.ForSex(r.Opened, sex), FacePart.Mouth);
            }

            AddDrags(r.Points, input.Drags, input.DragVersion, into);
            AddDrags(input.ExtraPoints, input.Drags, input.DragVersion, into);
            if (FaceInput.NoDrags(input.OtherDrags) == false)
            {
                int other = input.DragVersion == FaceInput.Legacy ? FaceInput.Current : FaceInput.Legacy;
                AddDrags(r.Points, input.OtherDrags, other, into);
                AddDrags(input.ExtraPoints, input.OtherDrags, other, into);
            }
        }

        /// <summary>
        /// Moves the fraction t of a part's weights to the other state: a key's partner when the head has it
        /// (eyes: X_op / X -> X_cl; mouth: X_cl -> X_op, X -> X_op), otherwise to the fallback entry's lines. For the
        /// mouth, exact shape lines (male teeth) fade to the fallback's shape lines the same way.
        /// </summary>
        private static void Shift(FaceResult into, string prefix, float t, bool opening, HashSet<string> known, FaceEntry fallback, FacePart part)
        {
            _keys.Clear();
            foreach (KeyValuePair<string, float> p in into.Patterns)
                if (p.Key.StartsWith(prefix, System.StringComparison.Ordinal))
                    _keys.Add(p.Key);
            bool fallbackHasPart = false;
            if (fallback != null)
                foreach (ShapeLine s in fallback.Shapes)
                    if (s.Part == part && s.Mesh == null)
                        fallbackHasPart = true;
            float unpaired = 0f;
            foreach (string k in _keys)
            {
                float w = into.Patterns[k];
                if (w == 0f)
                    continue;
                if (opening ? k.EndsWith("_op", System.StringComparison.Ordinal) : k.EndsWith("_cl", System.StringComparison.Ordinal))
                    continue; // already in the target state
                string partner = Partner(k, opening);
                if (known != null && known.Contains(partner))
                {
                    into.Patterns[k] = w * (1f - t);
                    float old;
                    into.Patterns.TryGetValue(partner, out old);
                    into.Patterns[partner] = old + w * t;
                }
                else if (fallbackHasPart)
                {
                    into.Patterns[k] = w * (1f - t);
                    unpaired += w * t;
                }
                // no partner and no fallback lines for this part: leave it (fading it out would break the face)
            }
            if (fallback == null)
                return;
            if (unpaired > 0f)
                AddPart(fallback, unpaired / 100f, part, false, into);
            if (part == FacePart.Mouth && into.MouthShapes.Count != 0 && HasShapeLines(fallback, part))
            {
                _keys.Clear();
                foreach (string k in into.MouthShapes)
                    _keys.Add(k);
                foreach (string k in _keys)
                    into.Shapes[k] = into.Shapes[k] * (1f - t);
                AddPart(fallback, t, part, false, into, true);
            }
        }

        private static bool HasClosedKeys(HashSet<string> known, string prefix)
        {
            if (known == null)
                return false;
            foreach (string k in known)
                if (k.StartsWith(prefix, System.StringComparison.Ordinal) && k.EndsWith("_cl", System.StringComparison.Ordinal))
                    return true;
            return false;
        }

        private static bool HasShapeLines(FaceEntry e, FacePart part)
        {
            foreach (ShapeLine s in e.Shapes)
                if (s.Part == part && s.Mesh != null)
                    return true;
            return false;
        }

        private static readonly Dictionary<string, string> _openPartner = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> _closePartner = new Dictionary<string, string>();

        private static string Partner(string key, bool opening)
        {
            Dictionary<string, string> cache = opening ? _openPartner : _closePartner;
            string p;
            if (cache.TryGetValue(key, out p))
                return p;
            if (opening)
                p = key.EndsWith("_cl") ? key.Substring(0, key.Length - 3) + "_op" : key + "_op";
            else
                p = key.EndsWith("_op") ? key.Substring(0, key.Length - 3) + "_cl" : key + "_cl";
            cache.Add(key, p);
            return p;
        }

        private static float Clamp01(float v) { return v < 0f ? 0f : v > 1f ? 1f : v; }

        /// <summary>
        /// The drag points' offsets. Legacy drags (face data from HSPE 2.18 and older): every point 2.18 had moves
        /// exactly as it did there (FaceLegacy's lines; its shapes take their part over, like the mood's), extra bone
        /// points too; points 2.18 didn't have use their current lines.
        /// </summary>
        private static void AddDrags(List<FacePoint> points, Dictionary<string, float[]> drags, int version, FaceResult into)
        {
            if (drags.Count == 0)
                return;
            foreach (FacePoint p in points)
            {
                float[] d;
                if (drags.TryGetValue(p.Name, out d) == false || d == null)
                    continue;
                if (version == FaceInput.Legacy)
                {
                    FacePoint old = FaceLegacy.Find(p.Name);
                    if (old == null && p.Name.StartsWith("x:", System.StringComparison.Ordinal))
                        old = p; // an extra bone point: 2.18 moved it with its x / y lines the same way
                    if (old != null)
                    {
                        AddDrag218(old, d, into);
                        continue;
                    }
                }
                AddDrag(p, d, into);
            }
        }

        /// <summary>One point exactly as HSPE 2.18 mixed it: x / y lines times the drag, shapes for one direction.</summary>
        private static void AddDrag218(FacePoint p, float[] d, FaceResult into)
        {
            float x = FaceInput.Axis(d, 0), y = FaceInput.Axis(d, 1);
            if (p.Bone != null)
            {
                if (p.X != null && x != 0f)
                    AddBone(p.X.Rotation ? into.BoneRot : into.BonePos, p.Bone, p.X.Value * x);
                if (p.Y != null && y != 0f)
                    AddBone(p.Y.Rotation ? into.BoneRot : into.BonePos, p.Bone, p.Y.Value * y);
            }
            foreach (PointShape s in p.Shapes)
            {
                float amount = (s.Axis == 0 ? x : s.Axis == 1 ? y : 0f) * s.Sign;
                if (amount > 0f)
                    AddShape(s.Line, amount > 1f ? 1f : amount, into);
            }
        }

        /// <summary>One point with its current lines (face_recipes.txt / face_limits.csv).</summary>
        private static void AddDrag(FacePoint p, float[] d, FaceResult into)
        {
            if (p.Lines.Count == 0)
                p.LinesFromAxes();
            foreach (AxisLine line in p.Lines)
                AddAxis(p, line, FaceInput.Axis(d, line.Axis), into);
            foreach (PointShape s in p.Shapes)
            {
                float amount = FaceInput.Axis(d, s.Axis) * s.Sign;
                if (amount > 0f)
                {
                    // additive: no Use() - the part's other shapes stay as they are
                    Dictionary<string, float> dict = s.Line.Mesh == null ? into.AddPatterns : into.AddShapes;
                    float old;
                    dict.TryGetValue(s.Line.Key, out old);
                    dict[s.Line.Key] = old + s.Line.Weight * (amount > 1f ? 1f : amount);
                }
            }
            // shapes set per corner of the drag box, blended for where the dot is
            foreach (PoseShape s in p.Poses)
            {
                float w = s.Weight(FaceInput.Axis(d, 0), FaceInput.Axis(d, 1), FaceInput.Axis(d, 2));
                if (w == 0f)
                    continue;
                Dictionary<string, float> dict = s.Line.Mesh == null ? into.AddPatterns : into.AddShapes;
                float old;
                dict.TryGetValue(s.Line.Key, out old);
                dict[s.Line.Key] = old + w;
            }
        }

        /// <summary>The bone line a drag along x (0) / y (1) of this face's point follows now, or null.</summary>
        public static BoneLine LineFor(FacePoint p, int axis, FaceInput input)
        {
            if (input.EditVersion == FaceInput.Legacy && FaceLegacy.Moves(p.Name, axis))
                p = FaceLegacy.Find(p.Name) ?? p;
            return axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;
        }

        /// <summary>
        /// FaceApi's x for a right-side point ("...R") is turned around when the same x would slide both twins the same
        /// way: for API users the same x on a point and its twin is a mirrored move, as the mouth corners had it in 2.18.
        /// Only x axes that move a bone; turning ones (brows, lids) have the same x on both sides, as in 2.18.
        /// </summary>
        public static bool ApiFlipsX(FacePoint p, FacePoint twin, FaceInput input)
        {
            if (p == null || twin == null || p.TwinSame || p.Name.EndsWith("R", System.StringComparison.Ordinal) == false)
                return false;
            BoneLine a = LineFor(p, 0, input), b = LineFor(twin, 0, input);
            return a != null && b != null && a.Rotation == false && b.Rotation == false && a.Value.X * b.Value.X > 0f;
        }

        /// <summary>One axis line of a point: its own bone, or the bone the line names ("... bone *_J_X"). A
        /// drag left / down / back scales the line's Neg offset, right / up / forward its Pos offset.</summary>
        private static void AddAxis(FacePoint p, AxisLine line, float amount, FaceResult into)
        {
            if (line == null || amount == 0f)
                return;
            string bone = line.Bone ?? p.Bone;
            if (bone == null)
                return;
            if (amount > 1f) amount = 1f; else if (amount < -1f) amount = -1f;
            V3 v = amount > 0f ? line.Pos * amount : line.Neg * -amount;
            AddBone(line.Rotation ? into.BoneRot : into.BonePos, bone, v);
        }

        private static void Add(FaceEntry e, float w, bool skipMouth, FaceResult into)
        {
            if (w == 0f)
                return;
            foreach (ShapeLine s in e.Shapes)
                if (skipMouth == false || s.Part != FacePart.Mouth)
                    AddShape(s, w, into);
            foreach (BoneLine bl in e.Bones)
                if (skipMouth == false || bl.Part != FacePart.Mouth)
                    AddBone(bl.Rotation ? into.BoneRot : into.BonePos, bl.Bone, bl.Value * w);
        }

        /// <summary>Only one part's lines of an entry (shapes only, or exact shapes only).</summary>
        private static void AddPart(FaceEntry e, float w, FacePart part, bool withShapes, FaceResult into, bool shapesOnly = false)
        {
            foreach (ShapeLine s in e.Shapes)
                if (s.Part == part && (s.Mesh == null ? shapesOnly == false : (withShapes || shapesOnly)))
                    AddShape(s, w, into);
        }

        private static void AddShape(ShapeLine s, float w, FaceResult into)
        {
            Dictionary<string, float> d = s.Mesh == null ? into.Patterns : into.Shapes;
            string key = s.Key;
            float old;
            d.TryGetValue(key, out old);
            d[key] = old + s.Weight * w;
            if (s.Mesh != null && s.Part == FacePart.Mouth)
                into.MouthShapes.Add(key);
            Use(into, s.Part);
        }

        private static void Use(FaceResult r, FacePart p)
        {
            if (p == FacePart.Brows) r.UsesBrows = true;
            else if (p == FacePart.Eyes) r.UsesEyes = true;
            else r.UsesMouth = true;
        }

        private static void AddBone(Dictionary<string, V3> d, string bone, V3 v)
        {
            V3 old;
            d.TryGetValue(bone, out old);
            d[bone] = old + v;
        }

        /// <summary>Shift-drag mirror: the twin moves the same amount, x flipped (z and y the same).</summary>
        public static float[] MirrorDrag(float[] d)
        {
            return new[] { -FaceInput.Axis(d, 0), FaceInput.Axis(d, 1), FaceInput.Axis(d, 2) };
        }
    }
}
