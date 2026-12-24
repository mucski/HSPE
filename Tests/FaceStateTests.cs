using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using HSPE;
using HSPE.Kit.Face;
using UnityEngine;
using R218 = HSPE.Reference.Hspe218;

/// <summary>Scene save / load, undo and playback through the plugin's real FaceState and FaceApplier (Stubs.cs).</summary>
internal static class FaceStateTests
{
    private static Action<bool, string> _check;
    private static void Check(bool ok, string name) { _check(ok, name); }

    private const string YeahRight = "BrowL=0.214114413,1;BrowR=-1,-0.8992806;LidL=-0.299760163,-1;LidR=0.51387465,-1;CornerL=0.7858856,1;CornerR=-1,-1";
    private static readonly string[] Bones = { "cf_J_Mayu_L", "cf_J_Mayu_R", "cf_J_Eye02_L", "cf_J_Eye02_R", "cf_J_Mouth_L", "cf_J_Mouth_R" };
    private static R218.FaceRecipes _r218;

    public static void Run(Action<bool, string> check)
    {
        _check = check;
        string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
        FaceRecipes r = FaceRecipes.Parse(File.ReadAllText(Path.Combine(root, "../Data/face_recipes.txt")));
        FaceLimits.Apply(r, File.ReadAllText(Path.Combine(root, "../Data/face_limits.csv")));
        FaceSession.Recipes = r;
        _r218 = R218.FaceRecipes.Parse(File.ReadAllText(Path.Combine(root, "Reference/Hspe218/face_recipes.txt")));
        TestSaveLoad();
        TestUndo();
        TestOtherCoordinate();
    }

    private static PoseController Head()
    {
        PoseController pc = new PoseController();
        foreach (string b in Bones)
            pc.transform.children[b] = new Transform { name = b, localPosition = new Vector3(0.01f, 0.02f, 0.03f) };
        return pc;
    }

    private static XmlNode Xml(string s) { XmlDocument d = new XmlDocument(); d.LoadXml(s); return d.DocumentElement; }

    private static string Save(PoseController pc)
    {
        StringBuilder sb = new StringBuilder();
        using (XmlTextWriter w = new XmlTextWriter(new StringWriter(sb)))
        {
            w.WriteStartElement("characterInfo");
            FaceState.Save(pc, w);
            w.WriteEndElement();
        }
        return sb.ToString();
    }

    private static PoseController Load(string xml)
    {
        PoseController pc = Head();
        FaceState.Load(pc, Xml(xml));
        return pc;
    }

    /// <summary>Every bone HSPE holds, as text: what the character shows.</summary>
    private static string Shown(PoseController pc)
    {
        StringBuilder sb = new StringBuilder();
        foreach (string b in Bones)
        {
            Transform t = pc.transform.children[b];
            Vector3 p; Quaternion q;
            sb.Append(b);
            if (pc._bonesEditor.Pos.TryGetValue(t, out p)) sb.Append(" p ").Append(p.ToString("F6"));
            if (pc._bonesEditor.Rot.TryGetValue(t, out q)) sb.Append(" r ").Append(q.x.ToString("F5") + "," + q.y.ToString("F5") + "," + q.z.ToString("F5"));
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static string Shown218(string drags)
    {
        PoseController pc = Head();
        Play218 p = new Play218(pc);
        p.Apply(drags);
        return Shown(pc);
    }

    /// <summary>HSPE 2.18's own mixer + applier on one head.</summary>
    private sealed class Play218
    {
        private readonly R218.FaceApplier _applier = new R218.FaceApplier();
        private readonly R218.FaceRig _rig;
        private readonly R218.FaceResult _result = new R218.FaceResult();
        public Play218(PoseController pc)
        {
            _rig = new R218.FaceRig { Target = pc };
            foreach (KeyValuePair<string, Transform> b in pc.transform.children)
                _rig.Named["*_" + b.Key.Substring(3)] = b.Value;
        }
        public void Apply(string drags, float angle = 0f, float radius = 0f)
        {
            R218.FaceInput i = new R218.FaceInput { Angle = angle, Radius = radius };
            foreach (KeyValuePair<string, float[]> d in FaceInputData.Read(Xml("<i drags=\"" + drags + "\"/>")).Drags)
                i.Drags[d.Key] = new[] { d.Value[0], d.Value[1] };
            R218.FaceMix.Mix(_r218, "female", i, _result);
            _applier.Apply(_rig, _r218, _result);
        }
    }

    // ------------------------------------------------------------------ load -> save -> load -> save

    private static void TestSaveLoad()
    {
        string old = "<characterInfo><face v=\"1\" angle=\"0\" radius=\"0\" eyeOpen=\"1\" mouthOpen=\"0\" drags=\"" + YeahRight + "\" /></characterInfo>";
        PoseController a = Load(old);
        string want = Shown218(YeahRight);
        Check(Shown(a) == want, "a 2.18 scene loads with the 2.18 face");
        string x1 = Save(a);
        PoseController b = Load(x1);
        Check(Shown(b) == want, "2.18 face: the same after one save + load");
        string x2 = Save(b);
        PoseController c = Load(x2);
        Check(Shown(c) == want && x1 == x2, "2.18 face: the same after two saves, and the saved data no longer changes");
        Check(x1.Contains("dragVersion") == false, "2.18 face: saved without a mark");

        PoseController n = Head();
        FaceSession s = FaceSessions.Get(n, true);
        s.Input.Drags["CornerR"] = new[] { 1f, 0.5f, 0.25f };
        s.Apply();
        string shown = Shown(n);
        x1 = Save(n);
        b = Load(x1);
        x2 = Save(b);
        c = Load(x2);
        Check(Shown(b) == shown && Shown(c) == shown && x1 == x2 && x1.Contains("dragVersion=\"2\""), "2.19 face: the same after save + load + save + load");
        Check(shown != want, "(the two faces differ)");

        // a mood-only face saved by 2.18 stays an old face through saves too
        a = Load("<characterInfo><face v=\"1\" angle=\"0\" radius=\"1\" eyeOpen=\"1\" mouthOpen=\"0\" /></characterInfo>");
        x1 = Save(a);
        Check(x1.Contains("dragVersion") == false && Save(Load(x1)) == x1, "a 2.18 mood without drags: still saved as a 2.18 face");

        // neutral face with a base (a window edit took over a Bones-page edit, then the face went neutral)
        n = Head();
        Transform brow = n.transform.children["cf_J_Mayu_L"];
        n._bonesEditor.Pos[brow] = new Vector3(0.5f, 0f, 0f);
        s = FaceSessions.Get(n, true);
        s.Input.Drags["BrowL"] = new[] { 0f, 1f, 0f };
        s.Applier.UserEdit = true;
        s.Apply();
        s.Applier.UserEdit = false;
        s.Input.ClearDrags();
        s.Apply();
        Check(s.Input.IsNeutral && s.Applier.HasBase, "neutral face with a base");
        x1 = Save(n);
        b = Load(x1);
        x2 = Save(b);
        Check(x1.Contains("<prevbone") && x1 == x2 && Save(Load(x2)) == x1, "neutral face with a base: the same data after save + load + save + load");
        Check(FaceSessions.Get(b, false).Input.IsNeutral && FaceSessions.Get(b, false).Applier.HasBase, "... still neutral, base kept");
    }

    // ------------------------------------------------------------------ undo / restore: SaveXml, later LoadXml into the same character

    private static void TestUndo()
    {
        string want = Shown218(YeahRight);
        PoseController pc = Load("<characterInfo><face v=\"1\" angle=\"0\" radius=\"0\" eyeOpen=\"1\" mouthOpen=\"0\" drags=\"" + YeahRight + "\" /></characterInfo>");
        string before = Save(pc);
        for (int i = 0; i < 3; i++)
        {
            FaceSession s = FaceSessions.Get(pc, true);
            s.Input.Drags["CornerR"] = new[] { 0.3f, 0f, 0f };
            s.Apply();
            pc._bonesEditor.Pos.Clear(); // HSPE's own LoadXml resets its values first
            pc._bonesEditor.Rot.Clear();
            FaceState.Load(pc, Xml(before));
            Check(Shown(pc) == want && Save(pc) == before, "undo " + (i + 1) + " brings the 2.18 face back as it was");
        }
    }

    // ------------------------------------------------------------------ a Bones-page edit on the coordinate the face doesn't use

    private static string PlayOurs(string mark, bool edit)
    {
        PoseController pc = Head();
        if (edit)
            pc._bonesEditor.Pos[pc.transform.children["cf_J_Mayu_L"]] = new Vector3(0.5f, 0f, 0f);
        FaceSession s = FaceSessions.Get(pc, true);
        FaceInput l = FaceInputData.Read(Xml("<i " + mark + " drags=\"BrowL=0.2,0\"/>")), r = FaceInputData.Read(Xml("<i " + mark + " drags=\"BrowL=1,0\"/>"));
        for (int f = 0; f <= 4; f++)
        {
            FaceInputData.Blend(s.Input, l, r, f / 4f);
            s.Apply();
        }
        return Shown(pc);
    }

    private static void TestOtherCoordinate()
    {
        // 2.18: the Face track turns the brow; the brow position the user set on the Bones page is dropped on the second frame
        PoseController pc = Head();
        pc._bonesEditor.Pos[pc.transform.children["cf_J_Mayu_L"]] = new Vector3(0.5f, 0f, 0f);
        Play218 old = new Play218(pc);
        for (int f = 0; f <= 4; f++)
            old.Apply("BrowL=" + (0.2f + 0.8f * f / 4f).ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ",0");
        string want = Shown(pc);
        Check(want == PlayOurs("", false), "2.18 dropped the brow position under a Face track that turns the brow");
        Check(PlayOurs("", true) == want, "a 2.18 Face track plays the same as in 2.18 over a Bones-page edit");
        Check(PlayOurs("dragVersion=\"2\"", true) != want, "a 2.19 Face track keeps that edit");
    }
}
