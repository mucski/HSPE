using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using HSPE.Kit.Face;
using R218 = HSPE.Reference.Hspe218;
using R219 = HSPE.Reference.Ero219;

/// <summary>
/// What the drags of a saved face mean. Faces without a dragVersion mark (HSPE 2.18 and older) must mix exactly as
/// 2.18 did (Reference\Hspe218); faces with dragVersion="2" exactly as EroGraphy's 2.19 points (Reference\Ero219).
/// </summary>
internal static class DragVersionTests
{
    private static Action<bool, string> _check;
    private static void Check(bool ok, string name) { _check(ok, name); }

    private static string Root { get { return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..")); } }
    private static string Read(string relative) { return File.ReadAllText(Path.Combine(Root, relative)); }

    // the 2.18 points and the drags of the user's "Yeah, right" face preset (saved by 2.18)
    private static readonly string[] Points218 = { "BrowL", "BrowR", "LidL", "LidR", "CornerL", "CornerR", "LipUp", "LipLow", "Jaw", "MouthShift", "CheekL", "CheekR", "Tongue" };
    private const string YeahRight = "BrowL=0.214114413,1;BrowR=-1,-0.8992806;LidL=-0.299760163,-1;LidR=0.51387465,-1;CornerL=0.7858856,1;CornerR=-1,-1";

    private static FaceRecipes _ours;
    private static R218.FaceRecipes _r218;
    private static R219.FaceRecipes _r219;

    public static void Run(Action<bool, string> check)
    {
        _check = check;
        _ours = FaceRecipes.Parse(Read("../Data/face_recipes.txt"));
        FaceLimits.Apply(_ours, Read("../Data/face_limits.csv"));
        _r218 = R218.FaceRecipes.Parse(Read("Reference/Hspe218/face_recipes.txt"));
        _r219 = R219.FaceRecipes.Parse(Read("Reference/Ero219/face_recipes.txt"));
        R219.FaceLimits.Apply(_r219, Read("Reference/Ero219/face_limits.csv"));
        Check(_ours.Errors.Count == 0 && _r218.Errors.Count == 0 && _r219.Errors.Count == 0, "reference recipes read");

        TestReadWrite();
        TestYeahRight();
        TestLegacyMatches218();
        TestShippedPresets();
        TestCurrentMatches219();
        TestBlend();
        TestEditing();
        TestNewAxes();
        TestPausedBlend();
        TestApi();
        TestNoGarbage();
    }

    // ------------------------------------------------------------------ save format

    private static XmlNode Node(string attributes)
    {
        XmlDocument d = new XmlDocument();
        d.LoadXml("<input " + attributes + " />");
        return d.DocumentElement;
    }

    private static string Write(FaceInput v)
    {
        StringBuilder sb = new StringBuilder();
        using (XmlTextWriter w = new XmlTextWriter(new StringWriter(sb)))
        {
            w.WriteStartElement("input");
            FaceInputData.Write(w, v);
            w.WriteEndElement();
        }
        return sb.ToString();
    }

    private static void TestReadWrite()
    {
        FaceInput old = FaceInputData.Read(Node("angle=\"0\" radius=\"0\" eyeOpen=\"1\" mouthOpen=\"0\" drags=\"" + YeahRight + "\""));
        Check(old.DragVersion == FaceInput.Legacy && old.Drags.Count == 6, "no mark = 2.18 drags");
        string xml = Write(old);
        Check(xml.Contains("dragVersion") == false && xml.Contains("drags=\"BrowL=0.214114413,1;"), "a 2.18 face is saved without a mark (2.18 reads it as before)");
        Check(FaceInputData.Read(Node(xml.Substring(7, xml.Length - 10))).Equals(old), "2.18 face round trip");

        FaceInput neu = new FaceInput();
        neu.Drags["CornerL"] = new[] { 0.5f, -0.25f, 0.75f };
        xml = Write(neu);
        Check(neu.DragVersion == FaceInput.Current && xml.Contains("dragVersion=\"2\""), "a new face is saved with dragVersion=\"2\"");
        FaceInput back = FaceInputData.Read(Node(xml.Substring(7, xml.Length - 10)));
        Check(back.DragVersion == FaceInput.Current && back.Equals(neu), "new face round trip");
        Check(FaceInputData.Read(Node("dragVersion=\"3\" drags=\"BrowL=1,0\"")).DragVersion == FaceInput.Current, "a newer mark reads as the newest this build knows");
        FaceInput mood = FaceInputData.Read(Node("angle=\"90\" radius=\"1\""));
        Check(mood.DragVersion == FaceInput.Legacy && mood.EditVersion == FaceInput.Current, "no mark, no drags: a 2.18 face");
        mood.Set("CornerR", 0, 0.5f);
        Check(mood.DragVersion == FaceInput.Current && mood.Drags["CornerR"][0] == 0.5f, "... its first drag gets the current points");

        FaceInput mixed = new FaceInput { DragVersion = FaceInput.Legacy };
        mixed.Drags["BrowL"] = new[] { 0.5f, 0f, 0f };
        mixed.OtherDrags["Chin"] = new[] { 0f, 0.5f, 0f };
        xml = Write(mixed);
        back = FaceInputData.Read(Node(xml.Substring(7, xml.Length - 10)));
        Check(xml.Contains("otherDrags=\"Chin=0,0.5\"") && back.Equals(mixed) && back.DragVersion == FaceInput.Legacy, "a mid-blend face keeps both kinds of drags");

        FaceInput a = new FaceInput { DragVersion = FaceInput.Legacy }, b = new FaceInput();
        a.Drags["BrowL"] = new[] { 1f, 0f, 0f };
        b.Drags["BrowL"] = new[] { 1f, 0f, 0f };
        Check(a.Equals(b) == false, "same numbers, different versions: different faces (Timeline auto-key)");
        Check(a.Clone().DragVersion == FaceInput.Legacy, "copies keep the version (undo, clipboard, Timeline keys)");
        a.ClearDrags();
        Check(a.DragVersion == FaceInput.Current && a.IsNeutral, "reset points: the face takes the current points");
    }

    // ------------------------------------------------------------------ mixing

    private static FaceInput Ours(string drags, int version, float angle = 0f, float radius = 0f, string vowel = null, float eye = 1f, float mouth = 0f)
    {
        FaceInput v = FaceInputData.Read(Node("drags=\"" + drags + "\""));
        v.DragVersion = version;
        v.Angle = angle; v.Radius = radius; v.Vowel = vowel; v.EyeOpen = eye; v.MouthOpen = mouth;
        return v;
    }

    private static R218.FaceInput As218(FaceInput v)
    {
        R218.FaceInput o = new R218.FaceInput { Angle = v.Angle, Radius = v.Radius, Vowel = v.Vowel, EyeOpen = v.EyeOpen, MouthOpen = v.MouthOpen };
        foreach (KeyValuePair<string, float[]> d in v.Drags)
            o.Drags[d.Key] = new[] { FaceInput.Axis(d.Value, 0), FaceInput.Axis(d.Value, 1) };
        return o;
    }

    private static R219.FaceInput As219(FaceInput v)
    {
        R219.FaceInput o = new R219.FaceInput { Angle = v.Angle, Radius = v.Radius, Vowel = v.Vowel, EyeOpen = v.EyeOpen, MouthOpen = v.MouthOpen };
        foreach (KeyValuePair<string, float[]> d in v.Drags)
            o.Drags[d.Key] = FaceInput.Full(d.Value);
        return o;
    }

    private static SortedDictionary<string, float> Flat(FaceResult r)
    {
        SortedDictionary<string, float> f = new SortedDictionary<string, float>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, float> p in r.Patterns) Add(f, "P " + p.Key, p.Value);
        foreach (KeyValuePair<string, float> p in r.Shapes) Add(f, "S " + p.Key, p.Value);
        foreach (KeyValuePair<string, float> p in r.AddPatterns) Add(f, "AP " + p.Key, p.Value);
        foreach (KeyValuePair<string, float> p in r.AddShapes) Add(f, "AS " + p.Key, p.Value);
        foreach (string k in r.MouthShapes) f["M " + k] = 1f;
        foreach (KeyValuePair<string, V3> p in r.BonePos) Add3(f, "BP " + p.Key, p.Value.X, p.Value.Y, p.Value.Z);
        foreach (KeyValuePair<string, V3> p in r.BoneRot) Add3(f, "BR " + p.Key, p.Value.X, p.Value.Y, p.Value.Z);
        f["U"] = (r.UsesBrows ? 1 : 0) + (r.UsesEyes ? 2 : 0) + (r.UsesMouth ? 4 : 0);
        return f;
    }

    private static SortedDictionary<string, float> Flat(R218.FaceResult r)
    {
        SortedDictionary<string, float> f = new SortedDictionary<string, float>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, float> p in r.Patterns) Add(f, "P " + p.Key, p.Value);
        foreach (KeyValuePair<string, float> p in r.Shapes) Add(f, "S " + p.Key, p.Value);
        foreach (string k in r.MouthShapes) f["M " + k] = 1f;
        foreach (KeyValuePair<string, R218.V3> p in r.BonePos) Add3(f, "BP " + p.Key, p.Value.X, p.Value.Y, p.Value.Z);
        foreach (KeyValuePair<string, R218.V3> p in r.BoneRot) Add3(f, "BR " + p.Key, p.Value.X, p.Value.Y, p.Value.Z);
        f["U"] = (r.UsesBrows ? 1 : 0) + (r.UsesEyes ? 2 : 0) + (r.UsesMouth ? 4 : 0);
        return f;
    }

    private static SortedDictionary<string, float> Flat(R219.FaceResult r)
    {
        SortedDictionary<string, float> f = new SortedDictionary<string, float>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, float> p in r.Patterns) Add(f, "P " + p.Key, p.Value);
        foreach (KeyValuePair<string, float> p in r.Shapes) Add(f, "S " + p.Key, p.Value);
        foreach (KeyValuePair<string, float> p in r.AddPatterns) Add(f, "AP " + p.Key, p.Value);
        foreach (KeyValuePair<string, float> p in r.AddShapes) Add(f, "AS " + p.Key, p.Value);
        foreach (string k in r.MouthShapes) f["M " + k] = 1f;
        foreach (KeyValuePair<string, R219.V3> p in r.BonePos) Add3(f, "BP " + p.Key, p.Value.X, p.Value.Y, p.Value.Z);
        foreach (KeyValuePair<string, R219.V3> p in r.BoneRot) Add3(f, "BR " + p.Key, p.Value.X, p.Value.Y, p.Value.Z);
        f["U"] = (r.UsesBrows ? 1 : 0) + (r.UsesEyes ? 2 : 0) + (r.UsesMouth ? 4 : 0);
        return f;
    }

    // zero entries are left out: a key written 0 and a key not written show the same
    private static void Add(SortedDictionary<string, float> f, string k, float v) { if (v != 0f) f[k] = v; }
    private static void Add3(SortedDictionary<string, float> f, string k, float x, float y, float z) { Add(f, k + ".x", x); Add(f, k + ".y", y); Add(f, k + ".z", z); }

    /// <summary>Same keys, values within 1e-5 (relative for large ones); the first difference in <paramref name="why"/>.</summary>
    private static bool Same(SortedDictionary<string, float> a, SortedDictionary<string, float> b, out string why)
    {
        why = "";
        foreach (KeyValuePair<string, float> p in a)
        {
            float o;
            if (b.TryGetValue(p.Key, out o) == false) { why = p.Key + " only on one side (" + p.Value + ")"; return false; }
            if (Math.Abs(p.Value - o) > 1e-5f * Math.Max(1f, Math.Abs(o))) { why = p.Key + ": " + p.Value + " vs " + o; return false; }
        }
        foreach (KeyValuePair<string, float> p in b)
            if (a.ContainsKey(p.Key) == false) { why = p.Key + " only on the other side (" + p.Value + ")"; return false; }
        return true;
    }

    private static SortedDictionary<string, float> MixOurs(FaceInput v, string sex, HashSet<string> known = null)
    {
        FaceResult r = new FaceResult();
        FaceMix.Mix(_ours, sex, v, r, known);
        return Flat(r);
    }

    private static SortedDictionary<string, float> Mix218(FaceInput v, string sex, HashSet<string> known = null)
    {
        R218.FaceResult r = new R218.FaceResult();
        R218.FaceMix.Mix(_r218, sex, As218(v), r, known);
        return Flat(r);
    }

    private static SortedDictionary<string, float> Mix219(FaceInput v, string sex, HashSet<string> known = null)
    {
        R219.FaceResult r = new R219.FaceResult();
        R219.FaceMix.Mix(_r219, sex, As219(v), r, known);
        return Flat(r);
    }

    private static void TestYeahRight()
    {
        string why;
        foreach (string sex in new[] { "female", "male" })
        {
            FaceInput v1 = Ours(YeahRight, FaceInput.Legacy);
            Check(Same(MixOurs(v1, sex), Mix218(v1, sex), out why), "\"Yeah, right\" (2.18 preset) mixes exactly as in 2.18, " + sex + " " + why);
            FaceInput v2 = Ours(YeahRight, FaceInput.Current);
            Check(Same(MixOurs(v2, sex), Mix219(v2, sex), out why), "the same drags as a 2.19 face mix as EroGraphy's points, " + sex + " " + why);
            Check(Same(MixOurs(v1, sex), MixOurs(v2, sex), out why) == false, "and the two differ (the test can tell them apart), " + sex);
        }
        // the corners as 2.18 moved them: CornerR's x the other way round from 2.19, a quarter of the travel
        FaceResult res = new FaceResult();
        FaceMix.Mix(_ours, "female", Ours("CornerR=1,0", FaceInput.Legacy), res);
        Check(Math.Abs(res.BonePos["*_J_Mouth_R"].X - 0.004f) < 1e-7f, "2.18 CornerR: full drag right = +0.004");
        FaceMix.Mix(_ours, "female", Ours("CornerR=1,0", FaceInput.Current), res);
        Check(Math.Abs(res.BonePos["*_J_Mouth_R"].X + 0.01f) < 1e-7f, "2.19 CornerR: full drag right = -0.01 (face_limits.csv)");
        // the cheek puff (2.18) takes the mouth over like the mood does; 2.19 adds on top
        FaceMix.Mix(_ours, "female", Ours("CheekL=1,0", FaceInput.Legacy), res);
        Check(res.UsesMouth && res.Patterns.ContainsKey("mouth|k39_fukure") && res.AddPatterns.Count == 0, "2.18 cheek puff, as 2.18 wrote it");
    }

    private static void TestLegacyMatches218()
    {
        Random rnd = new Random(218);
        string why = "", first = null;
        int bad = 0;
        string[] vowels = { null, "A", "I", "U", "E", "O" };
        HashSet<string> known = new HashSet<string> { "eyes|e01_yorokobi_op", "eyes|e01_yorokobi_cl", "mouth|k07_egao_cl", "mouth|k07_egao_op", "brows|m01_yorokobi_cl" };
        for (int n = 0; n < 400; n++)
        {
            FaceInput v = new FaceInput { DragVersion = FaceInput.Legacy };
            foreach (string p in Points218)
                if (rnd.NextDouble() < 0.5)
                    v.Drags[p] = new[] { Rnd(rnd), Rnd(rnd), 0f };
            if (n % 3 == 0) { v.Angle = (float)(rnd.NextDouble() * 360); v.Radius = (float)rnd.NextDouble(); }
            v.Vowel = vowels[rnd.Next(vowels.Length)];
            if (n % 4 == 0) v.EyeOpen = (float)rnd.NextDouble();
            if (n % 5 == 0) v.MouthOpen = (float)rnd.NextDouble();
            if (n % 7 == 0)
            {
                // an extra bone point (a modded head's bone the recipes don't know)
                v.ExtraPoints = new List<FacePoint> { new FacePoint { Name = "x:mod", Bone = "mod", X = new BoneLine { Bone = "mod", Value = new V3(0.004f, 0f, 0f) }, Y = new BoneLine { Bone = "mod", Value = new V3(0f, 0.004f, 0f) } } };
                v.Drags["x:mod"] = new[] { Rnd(rnd), Rnd(rnd), 0f };
            }
            string sex = n % 2 == 0 ? "female" : "male";
            HashSet<string> k = n % 6 == 0 ? known : null;
            R218.FaceInput o = As218(v);
            if (v.ExtraPoints.Count != 0)
                o.ExtraPoints = new List<R218.FacePoint> { new R218.FacePoint { Name = "x:mod", Bone = "mod", X = new R218.BoneLine { Bone = "mod", Value = new R218.V3(0.004f, 0f, 0f) }, Y = new R218.BoneLine { Bone = "mod", Value = new R218.V3(0f, 0.004f, 0f) } } };
            R218.FaceResult r = new R218.FaceResult();
            R218.FaceMix.Mix(_r218, sex, o, r, k);
            if (Same(MixOurs(v, sex, k), Flat(r), out why) == false)
            {
                bad++;
                if (first == null) first = "input " + n + ": " + why;
            }
        }
        Check(bad == 0, "400 random 2.18 faces (moods, vowels, eyes / mouth, every 2.18 point, extra bones) mix exactly as in 2.18" + (first != null ? " - " + bad + " differ, " + first : ""));
    }

    private static float Rnd(Random r)
    {
        int k = r.Next(6);
        return k == 0 ? -1f : k == 1 ? 1f : k == 2 ? 0f : (float)(r.NextDouble() * 2 - 1);
    }

    /// <summary>The face presets HSPE ships (saved by 2.18) read as 2.18 faces and mix as in 2.18.</summary>
    private static void TestShippedPresets()
    {
        string dir = Path.Combine(Root, "../Data/face_presets");
        if (Directory.Exists(dir) == false)
            return;
        int count = 0, bad = 0;
        string why = "", first = null;
        foreach (string file in Directory.GetFiles(dir, "*.xml"))
        {
            XmlDocument d = new XmlDocument();
            d.Load(file);
            XmlNode input = d.DocumentElement["input"];
            if (input == null)
                continue;
            FaceInput v = FaceInputData.Read(input);
            foreach (string sex in new[] { "female", "male" })
            {
                count++;
                if (FaceInput.NoDrags(v.Drags) == false && v.DragVersion != FaceInput.Legacy)
                    bad++;
                if (Same(MixOurs(v, sex), Mix218(v, sex), out why) == false)
                {
                    bad++;
                    if (first == null) first = Path.GetFileName(file) + " " + sex + ": " + why;
                }
            }
        }
        Check(count != 0 && bad == 0, "shipped face presets mix exactly as in 2.18 (" + count + ")" + (first != null ? " - " + first : ""));
    }

    private static void TestCurrentMatches219()
    {
        Random rnd = new Random(219);
        string why = "", first = null;
        int bad = 0;
        string[] vowels = { null, "A", "I", "U", "E", "O" };
        List<string> names = new List<string>();
        foreach (FacePoint p in _ours.Points)
            names.Add(p.Name);
        for (int n = 0; n < 400; n++)
        {
            FaceInput v = new FaceInput();
            foreach (string p in names)
                if (rnd.NextDouble() < 0.4)
                    v.Drags[p] = new[] { Rnd(rnd), Rnd(rnd), Rnd(rnd) };
            if (n % 3 == 0) { v.Angle = (float)(rnd.NextDouble() * 360); v.Radius = (float)rnd.NextDouble(); }
            v.Vowel = vowels[rnd.Next(vowels.Length)];
            if (n % 4 == 0) v.EyeOpen = (float)rnd.NextDouble();
            if (n % 5 == 0) v.MouthOpen = (float)rnd.NextDouble();
            string sex = n % 2 == 0 ? "female" : "male";
            if (Same(MixOurs(v, sex), Mix219(v, sex), out why) == false)
            {
                bad++;
                if (first == null) first = "input " + n + ": " + why;
            }
        }
        Check(bad == 0, "400 random 2.19 faces (every point, z too) mix exactly as EroGraphy's 2.19" + (first != null ? " - " + bad + " differ, " + first : ""));
    }

    // ------------------------------------------------------------------ Face track: keys of both versions

    private static void TestBlend()
    {
        string why;
        FaceInput old = Ours("CornerR=-1,-1;BrowL=0.5,1", FaceInput.Legacy);
        FaceInput neu = Ours("CornerR=1,0.5,0.25;Chin=0,1", FaceInput.Current);
        FaceInput o = new FaceInput();

        FaceInputData.Blend(o, old, Ours("BrowL=-0.5,0", FaceInput.Legacy), 0.25f);
        Check(o.DragVersion == FaceInput.Legacy && FaceInput.NoDrags(o.OtherDrags) && Math.Abs(o.Drags["BrowL"][0] - 0.25f) < 1e-6f, "two 2.18 keys blend as before");

        FaceInput empty = new FaceInput();
        FaceInputData.Blend(o, old, empty, 0.75f);
        Check(o.DragVersion == FaceInput.Legacy && FaceInput.NoDrags(o.OtherDrags), "a key without drags takes the other key's version");

        // at the ends: exactly each key
        FaceInputData.Blend(o, old, neu, 0f);
        Check(Same(MixOurs(o, "female"), MixOurs(old, "female"), out why), "mixed keys, at the 2.18 key: the 2.18 face " + why);
        FaceInputData.Blend(o, old, neu, 1f);
        Check(Same(MixOurs(o, "female"), MixOurs(neu, "female"), out why), "mixed keys, at the 2.19 key: the 2.19 face " + why);

        // in between: each key's drags keep their meaning (bones add up: 0.7 of one + 0.3 of the other)
        FaceInputData.Blend(o, old, neu, 0.3f);
        Check(o.DragVersion == FaceInput.Legacy && FaceInput.NoDrags(o.OtherDrags) == false, "mixed keys: the nearer key's meaning leads, the other's drags kept apart");
        SortedDictionary<string, float> mid = MixOurs(o, "female");
        SortedDictionary<string, float> sum = MixOurs(Scaled(old, 0.7f), "female");
        foreach (KeyValuePair<string, float> p in MixOurs(Scaled(neu, 0.3f), "female"))
            if (p.Key.StartsWith("B", StringComparison.Ordinal))
            {
                float s;
                sum.TryGetValue(p.Key, out s);
                sum[p.Key] = s + p.Value;
            }
        bool bonesOk = true;
        foreach (KeyValuePair<string, float> p in sum)
            if (p.Key.StartsWith("B", StringComparison.Ordinal))
            {
                float m;
                mid.TryGetValue(p.Key, out m);
                if (Math.Abs(m - p.Value) > 1e-6f) bonesOk = false;
            }
        Check(bonesOk, "mixed keys cross-fade: each key's bone moves with its own meaning");

        // no jump where the leading meaning changes sides
        FaceInputData.Blend(o, old, neu, 0.4999f);
        SortedDictionary<string, float> a = MixOurs(o, "female");
        FaceInputData.Blend(o, old, neu, 0.5001f);
        SortedDictionary<string, float> b = MixOurs(o, "female");
        float jump = 0f;
        foreach (KeyValuePair<string, float> p in a)
        {
            float q;
            b.TryGetValue(p.Key, out q);
            if (p.Key != "U") jump = Math.Max(jump, Math.Abs(p.Value - q) / Math.Max(1f, Math.Abs(p.Value)));
        }
        Check(jump < 1e-3f && o.DragVersion == FaceInput.Current, "mixed keys: no jump halfway");
    }

    private static FaceInput Scaled(FaceInput v, float w)
    {
        FaceInput c = v.Clone();
        foreach (KeyValuePair<string, float[]> d in c.Drags)
            for (int i = 0; i < d.Value.Length; i++)
                d.Value[i] *= w;
        return c;
    }

    // ------------------------------------------------------------------ the window

    private static void TestEditing()
    {
        string why;
        FaceInput v = Ours(YeahRight, FaceInput.Legacy);
        v.Drags["CornerR"] = new[] { -0.5f, -1f, 0f }; // the user drags a corner of an old face
        Check(v.DragVersion == FaceInput.Legacy, "editing an old face keeps its version (no jump on the first drag)");
        FaceInput as218 = Ours("BrowL=0.214114413,1;BrowR=-1,-0.8992806;LidL=-0.299760163,-1;LidR=0.51387465,-1;CornerL=0.7858856,1;CornerR=-0.5,-1", FaceInput.Legacy);
        Check(Same(MixOurs(v, "female"), Mix218(as218, "female"), out why), "an edited old face still moves like 2.18 " + why);
        // a point 2.18 didn't have, dragged on an old face: its current lines (2.18 has nothing to keep)
        v.Drags["Chin"] = new[] { 0f, 1f, 0f };
        FaceResult res = new FaceResult();
        FaceMix.Mix(_ours, "female", v, res);
        Check(res.BonePos.ContainsKey("*_J_Chin_rs"), "a new point on an old face moves with its current lines");
        v.ClearDrags();
        Check(v.DragVersion == FaceInput.Current, "reset points: new drags use the current points");
    }

    private static readonly string[] Cur = { "x", "y", "z" };

    /// <summary>An axis 2.18's point didn't have, dragged on a 2.18 face: the dot and the face move together.</summary>
    private static void TestNewAxes()
    {
        string why;
        FaceInput v = Ours(YeahRight, FaceInput.Legacy);
        SortedDictionary<string, float> before = MixOurs(v, "female");
        Check(v.Get("LidL", 0) == 0f && v.Get("LidL", 1) == -1f && v.Get("CornerR", 0) == -1f, "dots sit where the face shows them (2.18's upper lids had no left / right)");
        v.Set("CornerR", 2, 0f);
        v.Set("LidL", 0, 0f);
        Check(Same(before, MixOurs(v, "female"), out why) && v.OtherDrags.Count == 0, "touching nothing changes nothing " + why);

        foreach (string name in Points218)
            for (int axis = 0; axis < 3; axis++)
            {
                if (FaceLegacy.Moves(name, axis))
                    continue;
                v = Ours(YeahRight, FaceInput.Legacy);
                v.Set(name, axis, 0.5f);
                FaceInput only = new FaceInput();
                only.Drags[name] = new[] { axis == 0 ? 0.5f : 0f, axis == 1 ? 0.5f : 0f, axis == 2 ? 0.5f : 0f };
                SortedDictionary<string, float> want = new SortedDictionary<string, float>(before, StringComparer.Ordinal);
                foreach (KeyValuePair<string, float> p in MixOurs(only, "female"))
                    if (p.Key != "U")
                    {
                        float o;
                        want.TryGetValue(p.Key, out o);
                        want[p.Key] = o + p.Value;
                    }
                Check(v.DragVersion == FaceInput.Legacy && v.Get(name, axis) == 0.5f && Same(MixOurs(v, "female"), want, out why), "2.18 face, " + name + " " + Cur[axis] + ": the current limits on top, the rest unchanged " + why);
            }
        v = Ours(YeahRight, FaceInput.Legacy);
        v.Set("CornerR", 2, 1f);
        Check(MixOurs(v, "female")["BP *_J_Mouth_R.z"] == 0.01f, "2.18 face: the mouth corner moves forward");
        string xml = Write(v);
        FaceInput back = FaceInputData.Read(Node(xml.Substring(7, xml.Length - 10)));
        Check(back.Equals(v) && Same(MixOurs(back, "female"), MixOurs(v, "female"), out why) && xml.Contains("dragVersion") == false, "... and is saved with it");
        Check(xml.Contains("CornerR=-1,-1;") || xml.Contains("CornerR=-1,-1\""), "... the 2.18 values stay as 2.18 reads them");
        v.ResetPoint("CornerR");
        Check(v.Get("CornerR", 0) == 0f && v.Get("CornerR", 2) == 0f, "right-click resets both");
    }

    /// <summary>Paused between a 2.18 key and a 2.19 key: dots, drags and reset work on both meanings.</summary>
    private static void TestPausedBlend()
    {
        FaceInput old = Ours("CornerL=1,0", FaceInput.Legacy), neu = Ours("CornerL=0,1;Chin=0,1", FaceInput.Current);
        foreach (float f in new[] { 0.25f, 0.75f })
        {
            FaceInput o = new FaceInput();
            FaceInputData.Blend(o, old, neu, f);
            Check(Math.Abs(o.Get("CornerL", 0) - (1f - f)) < 1e-6f && Math.Abs(o.Get("CornerL", 1) - f) < 1e-6f && Math.Abs(o.Get("Chin", 1) - f) < 1e-6f, "paused at " + f + ": the dots show both keys' drags");
            o.Set("CornerL", 1, 0.1f);
            Check(Math.Abs(o.Get("CornerL", 1) - 0.1f) < 1e-6f && Math.Abs(o.Get("CornerL", 0) - (1f - f)) < 1e-6f, "... a drag puts the dot where it is dragged");
            o.ResetPoint("CornerL");
            o.ResetPoint("Chin");
            Check(o.IsNeutral, "... and reset leaves nothing behind");
        }
        // two 2.18 keys without drags stay 2.18, so a 2.18 mood track plays by its rules
        FaceInput a = FaceInputData.Read(Node("angle=\"0\" radius=\"1\"")), m = new FaceInput();
        FaceInputData.Blend(m, a, a.Clone(), 0.5f);
        Check(m.Plays218, "a track of 2.18 moods plays as a 2.18 face");
    }

    private static float Bone(FaceInput v, string point, float apiX)
    {
        FacePoint p = _ours.Points.Find(k => k.Name == point), t = _ours.Points.Find(k => k.Name == p.Twin);
        FaceInput c = v.Clone();
        c.Set(point, 0, FaceMix.ApiFlipsX(p, t, c) ? -apiX : apiX);
        FaceInput was = v.Clone();
        float a, b;
        MixOurs(c, "female").TryGetValue("BP " + p.Bone + ".x", out a);
        MixOurs(was, "female").TryGetValue("BP " + p.Bone + ".x", out b);
        return a - b;
    }

    /// <summary>What HSRig / HSRigLite rely on: FullDrag is where +x really moves the point, same x on both twins mirrors.</summary>
    private static void TestApi()
    {
        FaceInput old = Ours("BrowL=0,1", FaceInput.Legacy), neu = Ours("BrowL=0,1", FaceInput.Current), none = Ours("", FaceInput.Legacy);
        foreach (FaceInput v in new[] { old, neu, none })
            foreach (string name in new[] { "CornerL", "CornerR", "CheekL", "CheekR", "CheekLowL", "CheekLowR" })
            {
                FacePoint p = _ours.Points.Find(k => k.Name == name), t = _ours.Points.Find(k => k.Name == p.Twin);
                BoneLine l = FaceMix.LineFor(p, 0, v);
                float full = l == null ? 0f : FaceMix.ApiFlipsX(p, t, v) ? -l.Value.X : l.Value.X;
                Check(Math.Abs(Bone(v, name, 1f) - full) < 1e-6f, "API, " + name + " on a " + (ReferenceEquals(v, old) ? "2.18" : ReferenceEquals(v, neu) ? "2.19" : "drag-less 2.18") + " face: FullDrag is what +x does");
                if (l != null)
                    Check(Math.Abs(Bone(v, name, 1f) + Bone(v, p.Twin, 1f)) < 1e-6f, "API, " + name + ": the same x on both twins mirrors");
            }
        Check(Math.Abs(Bone(old, "CornerR", 1f) - 0.004f) < 1e-6f && Math.Abs(Bone(neu, "CornerR", 1f) - 0.01f) < 1e-6f, "API: +x on CornerR goes the way it did in 2.18, by each face's own limits");
        FacePoint brow = _ours.Points.Find(k => k.Name == "BrowR");
        Check(FaceMix.ApiFlipsX(brow, _ours.Points.Find(k => k.Name == "BrowL"), neu) == false, "API: turning axes are not turned around");
    }

    private static void TestNoGarbage()
    {
        FaceInput t = Ours("Tongue=0.3,-1,0.5;CornerR=1,0,0", FaceInput.Current);
        FaceResult r = new FaceResult();
        FaceMix.Mix(_ours, "female", t, r);
        GC.Collect();
        long before = GC.GetTotalMemory(true);
        for (int i = 0; i < 20000; i++)
            FaceMix.Mix(_ours, "female", t, r);
        long grown = GC.GetTotalMemory(false) - before;
        Check(grown < 20000 && GC.CollectionCount(0) >= 0, "mixing a tongue drag makes no garbage (" + grown + " bytes in 20000 frames)");
    }
}
