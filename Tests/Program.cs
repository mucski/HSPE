using System.Globalization;
using System;
using System.Collections.Generic;
using System.Xml;
using HSPE.Kit.Face;
using HSPE.Kit.Transfer;

internal static class Program
{
    private static int _failed, _passed;

    private static void Check(bool condition, string name)
    {
        if (condition) { _passed++; return; }
        _failed++;
        Console.WriteLine("FAIL: " + name);
    }

    // A <characterInfo> as CharaPoseController.SaveXml writes it (all six modules).
    private const string Sample =
        "<characterInfo optimizeIK=\"False\" crotchCorrection=\"True\" leftAnkleCorrection=\"False\" rightAnkleCorrection=\"False\" uniqueId=\"123\">" +
        "<advancedObjects><object name=\"BodyTop/p_cf_anim/cf_J_Root/cf_J_Hips\" rotW=\"1\" rotX=\"0\" rotY=\"0\" rotZ=\"0\" /><object name=\"missing/bone\" posX=\"0\" posY=\"1\" posZ=\"0\" /></advancedObjects>" +
        "<colliders><collider name=\"a/col\" radius=\"0.1\"><ignoredDynamicBone poseControllerId=\"55\" root=\"x\" /><ignoredDynamicBone2 poseControllerId=\"55\" id=\"BreastL\" /></collider></colliders>" +
        "<dynamicBones><dynamicBone root=\"hair/root\" enabled=\"True\" /></dynamicBones>" +
        "<skinnedMeshes eyesPtn=\"2\"><skinnedMesh name=\"head/face\"><blendShape index=\"3\" weight=\"50\" /></skinnedMesh><skinnedMesh name=\"head/other\"><blendShape index=\"1\" weight=\"10\" /></skinnedMesh></skinnedMeshes>" +
        "<iks />" +
        "<boobs alternativeUpdateMode=\"True\"><left enabled=\"True\" /></boobs>" +
        "</characterInfo>";

    private static List<MeshInfo> SampleMeshes()
    {
        return new List<MeshInfo>
        {
            new MeshInfo { Path = "head/face", Count = 4, Names = "a|b|c|d" },
            new MeshInfo { Path = "head/other", Count = 2, Names = "x|y" },
        };
    }

    private static void TestCaptureKeepsOnlySelectedModules()
    {
        PresetDocument d = PresetDocument.FromCharacterXml(Sample, "character", true, ModuleMask.Bones | ModuleMask.Boobs, SampleMeshes());
        Check(d.Character["advancedObjects"] != null, "capture keeps Bones node");
        Check(d.Character["boobs"] != null, "capture keeps Boobs node");
        Check(d.Character["colliders"] == null, "capture drops Colliders node");
        Check(d.Character["skinnedMeshes"] == null, "capture drops BlendShapes node");
        Check(d.Modules == (ModuleMask.Bones | ModuleMask.Boobs), "Modules records the selection");
        Check(d.Character.GetAttribute("crotchCorrection") == "True", "switches kept with Bones");
        Check(d.Character.HasAttribute("uniqueId") == false, "uniqueId stripped");
        Check(d.Meshes.Count == 0, "no mesh info without BlendShapes");
    }

    private static void TestCaptureWithoutBonesDropsSwitches()
    {
        PresetDocument d = PresetDocument.FromCharacterXml(Sample, "character", true, ModuleMask.DynamicBones, SampleMeshes());
        Check(d.Character.HasAttribute("optimizeIK") == false, "no switches without Bones");
        Check(d.Character.HasAttribute("crotchCorrection") == false, "no crotch switch without Bones");
    }

    private static void TestColliderLinksStripped()
    {
        PresetDocument d = PresetDocument.FromCharacterXml(Sample, "character", true, ModuleMask.Colliders, SampleMeshes());
        XmlElement collider = (XmlElement)d.Character["colliders"].FirstChild;
        Check(collider.ChildNodes.Count == 0, "ignore links removed from colliders");
        Check(collider.GetAttribute("radius") == "0.1", "collider values kept");
    }

    private static void TestRoundTrip()
    {
        PresetDocument d = PresetDocument.FromCharacterXml(Sample, "character", true, ModuleMask.All, SampleMeshes());
        PresetDocument p = PresetDocument.Parse(d.ToXml());
        Check(p != null, "parse own output");
        Check(p != null && p.Kind == "character" && p.IsFemale, "kind/sex round trip");
        Check(p != null && p.Modules == ModuleMask.All, "modules round trip");
        Check(p != null && p.Meshes.Count == 2 && p.Meshes[0].Names == "a|b|c|d", "mesh info round trip");
        Check(p != null && p.Character["skinnedMeshes"] != null, "module nodes round trip");
        Check(PresetDocument.Parse("<something/>") == null, "foreign xml rejected");
        Check(PresetDocument.Parse("not xml at all") == null, "garbage rejected");
        Check(PresetDocument.Parse("<hspePreset version=\"1\"><broken") == null, "truncated preset rejected");
        Check(PresetDocument.Parse(null) == null, "null rejected");
    }

    private static void TestApplyNodeFiltersModulesAndMeshes()
    {
        PresetDocument d = PresetDocument.FromCharacterXml(Sample, "character", true, ModuleMask.All, SampleMeshes());
        List<string> skipped = new List<string>();
        // target: head/face identical, head/other has different shapes
        XmlElement node = d.BuildApplyNode(ModuleMask.BlendShapes | ModuleMask.Bones, path =>
            path == "head/face" ? new MeshInfo { Path = path, Count = 4, Names = "a|b|c|d" }
            : path == "head/other" ? new MeshInfo { Path = path, Count = 3, Names = "x|y|z" } : null, skipped);
        Check(node.Name == "characterInfo", "apply node is a characterInfo");
        Check(node["colliders"] == null && node["boobs"] == null, "unselected modules not in apply node");
        XmlElement meshes = node["skinnedMeshes"];
        Check(meshes != null && meshes.ChildNodes.Count == 1, "mismatching mesh dropped");
        Check(meshes != null && ((XmlElement)meshes.FirstChild).GetAttribute("name") == "head/face", "matching mesh kept");
        Check(meshes != null && meshes.GetAttribute("eyesPtn") == "2", "eye pattern kept");
        Check(skipped.Count == 1 && skipped[0].Contains("head/other"), "skip reported");
        Check(node.GetAttribute("crotchCorrection") == "True", "switches present when Bones applied");
        XmlElement noBones = d.BuildApplyNode(ModuleMask.Boobs, p => null, new List<string>());
        Check(noBones.HasAttribute("crotchCorrection") == false, "switches absent when Bones not applied");
        // the document itself is untouched by building apply nodes
        Check(d.Character["skinnedMeshes"].ChildNodes.Count == 2, "BuildApplyNode does not modify the preset");
    }

    private static void TestCountEntries()
    {
        PresetDocument d = PresetDocument.FromCharacterXml(Sample, "character", true, ModuleMask.All, SampleMeshes());
        XmlElement node = d.BuildApplyNode(ModuleMask.Bones | ModuleMask.DynamicBones, p => null, new List<string>());
        int total;
        int found = PresetDocument.CountEntries(node, ModuleMask.Bones | ModuleMask.DynamicBones,
            (module, key) => key != "missing/bone", out total);
        Check(total == 3, "total counts bones + dynamic bones entries (got " + total + ")");
        Check(found == 2, "found skips the missing bone (got " + found + ")");
    }

    private const string SampleWithPose =
        "<characterInfo crotchCorrection=\"True\"><advancedObjects><object name=\"a\" posX=\"0\" posY=\"0\" posZ=\"0\" /></advancedObjects>" +
        "<studioPose version=\"101\" data=\"AAEC\" /></characterInfo>";

    private static void TestPoseIsOptIn()
    {
        Check((ModuleMask.All & ModuleMask.Pose) == 0, "All (the default) does not include Pose");
        PresetDocument without = PresetDocument.FromCharacterXml(SampleWithPose, "character", true, ModuleMask.All, null);
        Check(without.Character["studioPose"] == null, "pose not captured unless ticked");
        PresetDocument with = PresetDocument.FromCharacterXml(SampleWithPose, "character", true, ModuleMask.All | ModuleMask.Pose, null);
        Check(with.Character["studioPose"] != null && with.Character["studioPose"].GetAttribute("data") == "AAEC", "pose captured when ticked");
        PresetDocument parsed = PresetDocument.Parse(with.ToXml());
        Check(parsed != null && parsed.Character["studioPose"] != null, "pose survives the round trip");
        XmlElement apply = with.BuildApplyNode(ModuleMask.Bones, p => null, new List<string>());
        Check(apply["studioPose"] == null, "pose not applied unless ticked");
        XmlElement applyPose = with.BuildApplyNode(ModuleMask.Pose, p => null, new List<string>());
        Check(applyPose["studioPose"] != null, "pose applied when ticked");
    }

    // ---------------------------------------------------------------- face core

    private const string Recipe =
        "# test\n" +
        "ignore e00_face01\n" +
        "[mood Joy 0]\n" +
        "eyes pattern e01_yorokobi_op 80\n" +
        "mouth pattern k07_egao_op 60\n" +
        "mouth bone *_J_Mouth_L pos 0 0.002 0\n" +
        "[mood Anger 180]\n" +
        "eyes pattern e03_ikari_op 100\n" +
        "brows shape brows bs02_mayuge.e03_ikari_op_mu 40\n" +
        "[mood Pout 90 male]\n" +
        "mouth pattern k00_kiss 100\n" +
        "[vowel A]\n" +
        "mouth pattern k00_def_op 100\n" +
        "[neutral female]\n" +
        "eyes pattern e00_def_op 100\n" +
        "[point BrowL]\n" +
        "bone *_J_Mayu_L\n" +
        "at 0.3 0.2\n" +
        "twin BrowR\n" +
        "x pos -0.003 0 0\n" +
        "y rot 0 0 10\n";

    private static void TestRecipeParse()
    {
        FaceRecipes r = FaceRecipes.Parse(Recipe);
        Check(r.Errors.Count == 0, "recipe parses without errors");
        Check(r.Ignores.Count == 1 && r.Ignores[0] == "e00_face01", "ignore line");
        Check(r.Moods.Count == 3, "three moods");
        Check(r.Moods[0].Name == "Joy" && r.Moods[0].Angle == 0f, "mood name + angle");
        Check(r.Moods[2].Sex == "male", "mood sex");
        ShapeLine s = r.Moods[0].Shapes[1];
        Check(s.Part == FacePart.Mouth && s.Mesh == null && s.Name == "k07_egao_op" && s.Weight == 60f, "pattern line");
        ShapeLine e = r.Moods[1].Shapes[1];
        Check(e.Part == FacePart.Brows && e.Mesh == "brows" && e.Name == "bs02_mayuge.e03_ikari_op_mu", "exact shape line");
        Check(r.Moods[0].Bones.Count == 1 && r.Moods[0].Bones[0].Rotation == false && r.Moods[0].Bones[0].Value.Y == 0.002f, "bone line");
        Check(r.Vowels.Count == 1 && r.Vowels[0].Name == "A", "vowel");
        FacePoint p = r.Points[0];
        Check(p.Name == "BrowL" && p.Bone == "*_J_Mayu_L" && p.Twin == "BrowR" && p.AtX == 0.3f && p.AtY == 0.2f, "point header lines");
        Check(p.X.Rotation == false && p.X.Value.X == -0.003f && p.Y.Rotation && p.Y.Value.Z == 10f, "point axes");
    }

    private static void TestRecipeErrors()
    {
        FaceRecipes r = FaceRecipes.Parse("[mood Joy 0]\neyes pattern e01\nnonsense line\n[mood Bad]\n");
        Check(r.Errors.Count == 3, "bad pattern line, unknown line, header without angle -> 3 errors");
        Check(r.Moods.Count == 1, "valid entries still load");
    }

    private static void TestBoneMatches()
    {
        Check(FaceRecipes.BoneMatches("*_J_Mayu_L", "cf_J_Mayu_L"), "wildcard female");
        Check(FaceRecipes.BoneMatches("*_J_Mayu_L", "cm_J_Mayu_L"), "wildcard male");
        Check(FaceRecipes.BoneMatches("*_J_Mayu_L", "cf_J_Mayu_R") == false, "wildcard wrong bone");
        Check(FaceRecipes.BoneMatches("mod_brow", "mod_brow") && FaceRecipes.BoneMatches("mod_brow", "mod_brow2") == false, "exact names");
    }

    private static void TestPatternKeys()
    {
        string[] brows = FaceRecipes.Keys(new[] { "bs02_mayuge.e00_def_cl_mu", "bs02_mayuge.e00_def_op_mu", "bs02_mayuge.e07_egao_mu" });
        Check(brows[0] == "e00_def_cl" && brows[2] == "e07_egao", "female brows: common _mu stripped");
        string[] teeth = FaceRecipes.Keys(new[] { "bs06_ha.k00_def_cl_ha", "bs06_ha.k01_yoyokobi_op_ha" });
        Check(teeth[1] == "k01_yoyokobi_op", "teeth: _ha stripped");
        string[] head = FaceRecipes.Keys(new[] { "bs00_eye.e00_def_cl", "bs00_eye.e00_def_op", "bs00_eye.e07_egao" });
        Check(head[0] == "e00_def_cl" && head[2] == "e07_egao", "head eyes: nothing stripped");
        string[] male = FaceRecipes.Keys(new[] { "bs02_kuchi.k00_defo", "bs02_kuchi.k00_defo_op", "bs02_kuchi.k00_smile1_op" });
        Check(male[1] == "k00_defo_op", "male mouth: nothing stripped");
        string[] one = FaceRecipes.Keys(new[] { "bs04_sita.k00_defo" });
        Check(one[0] == "k00_defo", "single-name group");

        // stock heads 01 / 03 / 04 (cf_head_00.unity3d): a stray 57th teeth shape and a tongue backup shape
        string[] teeth57 = FaceRecipes.Keys(new[] { "bs06_ha.k00_def_cl_ha", "bs06_ha.k00_def_op_ha", "bs06_ha.k01_yoyokobi_op_ha", "bs06_ha.k39_fukure_ha", "bs06_ha.k56_name_b_ha", "bs06_ha.キー 57" });
        Check(teeth57[1] == "k00_def_op" && teeth57[3] == "k39_fukure", "teeth with a stray shape: _ha still stripped");
        Check(teeth57[5] == "キー 57", "stray shape keeps its name");
        string[] tongue57 = FaceRecipes.Keys(new[] { "bs07_sita.k00_def_cl_sita", "bs07_sita.k00_def_op_sita", "bs07_sita.k07_egao_op_sita", "bs07_sita.k39_fukure_sita", "bs07_sita.k39_fukure_sita_bak" });
        Check(tongue57[1] == "k00_def_op" && tongue57[3] == "k39_fukure", "tongue with a backup shape: _sita still stripped");
        Check(tongue57[4] == "k39_fukure_sita_bak", "backup shape keeps its name");
        string[] openOnly = FaceRecipes.Keys(new[] { "x.k00_def_op", "x.k07_egao_op", "x.k11_odoroki_op" });
        Check(openOnly[0] == "k00_def_op", "only-open group: _op is part of the key, never stripped");
        string[] mostlyOpen = FaceRecipes.Keys(new[] { "x.k00_def_op", "x.k07_egao_op", "x.k11_odoroki_op", "x.k39_fukure" });
        Check(mostlyOpen[0] == "k00_def_op", "mostly-open group: _op kept");
    }

    private static bool Near(float a, float b) { return Math.Abs(a - b) < 0.0001f; }
    private static bool Near(float a, float b, float tolerance) { return Math.Abs(a - b) < tolerance; }

    private static void TestPadWeights()
    {
        FaceRecipes r = FaceRecipes.Parse(Recipe);
        List<FaceEntry> moods = new List<FaceEntry>();
        FaceMix.Moods(r, "female", moods);
        Check(moods.Count == 2, "male-only mood filtered out for females");
        int a, b; float wa, wb;
        FaceMix.PadWeights(moods, 0f, 1f, out a, out b, out wa, out wb);
        Check(moods[a].Name == "Joy" && Near(wa, 1f) && Near(wb, 0f), "on a mood = that mood");
        FaceMix.PadWeights(moods, 90f, 1f, out a, out b, out wa, out wb);
        Check(Near(wa, 0.5f) && Near(wb, 0.5f), "halfway = half each");
        FaceMix.PadWeights(moods, 270f, 0.5f, out a, out b, out wa, out wb);
        Check(Near(wa + wb, 0.5f), "radius scales the total (wrap-around 180 -> 360)");
        FaceMix.PadWeights(moods, 45f, 0f, out a, out b, out wa, out wb);
        Check(wa == 0f && wb == 0f, "centre = neutral");
    }

    private static void TestMix()
    {
        FaceRecipes r = FaceRecipes.Parse(Recipe);
        FaceResult res = new FaceResult();
        FaceInput input = new FaceInput { Angle = 0f, Radius = 1f };
        FaceMix.Mix(r, "female", input, res);
        Check(Near(res.Patterns["eyes|e01_yorokobi_op"], 80f) && Near(res.Patterns["mouth|k07_egao_op"], 60f), "mood patterns");
        Check(Near(res.BonePos["*_J_Mouth_L"].Y, 0.002f), "mood bone");
        Check(res.UsesEyes && res.UsesMouth && res.UsesBrows == false, "parts used");
        Check(res.Patterns.ContainsKey("eyes|e00_def_op") == false, "full mood: no neutral");
        input.Radius = 0.25f;
        FaceMix.Mix(r, "female", input, res);
        Check(Near(res.Patterns["eyes|e01_yorokobi_op"], 20f) && Near(res.Patterns["eyes|e00_def_op"], 75f), "quarter mood: neutral fills the rest");
        Check(FaceRecipes.Parse(Recipe).Neutrals.Count == 1, "neutral entry parsed");
        input.Radius = 1f;
        input.Angle = 180f;
        FaceMix.Mix(r, "female", input, res);
        Check(Near(res.Shapes["brows|bs02_mayuge.e03_ikari_op_mu"], 40f) && res.UsesBrows, "exact shape + brows part");
        input.Angle = 0f;
        input.Vowel = "A";
        FaceMix.Mix(r, "female", input, res);
        Check(res.Patterns.ContainsKey("mouth|k07_egao_op") == false && res.BonePos.ContainsKey("*_J_Mouth_L") == false, "vowel drops the mood's mouth lines");
        Check(Near(res.Patterns["eyes|e01_yorokobi_op"], 80f) && Near(res.Patterns["mouth|k00_def_op"], 100f), "vowel keeps eyes, adds its mouth");
        input.Vowel = null;
        input.Radius = 0f;
        input.Drags["BrowL"] = new[] { 0.5f, -1f };
        FaceMix.Mix(r, "female", input, res);
        Check(res.Patterns.Count == 0 && res.UsesEyes == false, "centre pad = no shapes");
        Check(Near(res.BonePos["*_J_Mayu_L"].X, -0.0015f) && Near(res.BoneRot["*_J_Mayu_L"].Z, -10f), "drag adds scaled axis offsets");
        float[] m = FaceMix.MirrorDrag(new[] { 0.5f, -1f });
        Check(m[0] == -0.5f && m[1] == -1f, "mirror flips x only");

        // extra (runtime) points, neutral check, clone / copy for undo
        input.Drags.Clear();
        Check(input.IsNeutral, "radius 0, no vowel, no drags = neutral");
        input.ExtraPoints.Add(new FacePoint { Name = "x:mod_bone", Bone = "mod_bone", X = new BoneLine { Value = new V3(0.004f, 0f, 0f) } });
        input.Drags["x:mod_bone"] = new[] { 0.5f, 0f };
        Check(input.IsNeutral == false, "a drag is not neutral");
        FaceMix.Mix(r, "female", input, res);
        Check(Near(res.BonePos["mod_bone"].X, 0.002f), "extra point drags its bone");
        FaceInput c = input.Clone();
        input.Drags["x:mod_bone"][0] = 1f;
        Check(c.Drags["x:mod_bone"][0] == 0.5f, "clone copies drag arrays");
        input.CopyFrom(c);
        Check(input.Drags["x:mod_bone"][0] == 0.5f && input.ExtraPoints.Count == 1, "CopyFrom restores values, keeps points");
    }

    private const string OpenCloseRecipe =
        "[neutral]\n" +
        "eyes pattern e00_def_op 100\n" +
        "mouth pattern k00_def_cl 100\n" +
        "mouth shape teeth t_defo 100\n" +
        "[closed]\n" +
        "eyes pattern e00_def_cl 100\n" +
        "[open]\n" +
        "mouth pattern k00_def_op 100\n" +
        "mouth shape teeth t_defo 30\n" +
        "mouth shape teeth t_open 70\n" +
        "[mood Joy 0]\n" +
        "eyes pattern e01_yorokobi_op 100\n" +
        "eyes pattern e07_egao 0\n" +
        "mouth pattern k41_kuchibue 100\n";

    private static void TestOpenClose()
    {
        FaceRecipes r = FaceRecipes.Parse(OpenCloseRecipe);
        Check(r.Errors.Count == 0 && r.Closed.Count == 1 && r.Opened.Count == 1, "closed / open entries parse");
        HashSet<string> known = new HashSet<string> { "eyes|e00_def_op", "eyes|e00_def_cl", "eyes|e01_yorokobi_op", "eyes|e01_yorokobi_cl", "mouth|k00_def_cl", "mouth|k00_def_op", "mouth|k41_kuchibue" };
        FaceResult res = new FaceResult();
        FaceInput input = new FaceInput { Angle = 0f, Radius = 1f, EyeOpen = 0.25f };
        FaceMix.Mix(r, "female", input, res, known);
        Check(Near(res.Patterns["eyes|e01_yorokobi_op"], 25f) && Near(res.Patterns["eyes|e01_yorokobi_cl"], 75f), "eye close crossfades to the _cl partner");
        input.EyeOpen = 1f;
        input.MouthOpen = 0.5f;
        FaceMix.Mix(r, "female", input, res, known);
        Check(Near(res.Patterns["mouth|k41_kuchibue"], 50f) && Near(res.Patterns["mouth|k00_def_op"], 50f), "unpaired mouth shape fades to the open entry");
        input.Radius = 0f;
        FaceMix.Mix(r, "female", input, res, known);
        Check(Near(res.Patterns["mouth|k00_def_cl"], 50f) && Near(res.Patterns["mouth|k00_def_op"], 50f), "no mood: the neutral mouth opens via its partner");
        Check(Near(res.Shapes["teeth|t_defo"], 65f) && Near(res.Shapes["teeth|t_open"], 35f), "exact teeth lines fade to the open entry (sum stays 100)");
        Check(res.UsesEyes == false, "mouth slider alone leaves the eyes to the game");
        Check(input.IsNeutral == false, "an open mouth is not neutral");

        // value equality (Timeline auto-key compares with Equals)
        FaceInput e1 = new FaceInput { Angle = 10f, Radius = 0.5f, Vowel = "A" };
        e1.Drags["BrowL"] = new[] { 0.2f, 0f };
        FaceInput e2 = e1.Clone();
        Check(e1.Equals(e2) && e2.Equals(e1), "a clone equals the original");
        e2.Drags["BrowL"][1] = 0.1f;
        Check(e1.Equals(e2) == false, "a moved point differs");
        e2 = e1.Clone();
        e2.Drags["LipUp"] = new[] { 0f, 0f };
        Check(e1.Equals(e2), "a zero drag equals no drag");
        FaceInput c1 = new FaceInput { Angle = 10f }, c2 = new FaceInput { Angle = 200f };
        Check(c1.Equals(c2), "at the centre the angle does not matter");
    }

    private static void TestPointShapeLines()
    {
        FaceRecipes r = FaceRecipes.Parse("[point Tongue]\nat 0.5 0.8\ny- pattern mouth k44_sitadasi_a 100\nx+ shape mouth tongue bs07_sita.k55_name_a_sita 80\n");
        Check(r.Errors.Count == 0, "point shape lines parse");
        FacePoint p = r.Points[0];
        Check(p.Bone == null && p.Shapes.Count == 2, "shape-only point");
        Check(p.Shapes[0].Axis == 1 && p.Shapes[0].Sign == -1 && p.Shapes[0].Line.Mesh == null && p.Shapes[0].Line.Name == "k44_sitadasi_a", "y- pattern line");
        Check(p.Shapes[1].Axis == 0 && p.Shapes[1].Sign == 1 && p.Shapes[1].Line.Mesh == "tongue" && p.Shapes[1].Line.Weight == 80f, "x+ shape line");

        FaceInput input = new FaceInput();
        input.Drags["Tongue"] = new[] { 0.5f, -1f };
        FaceResult res = new FaceResult();
        FaceMix.Mix(r, "female", input, res);
        float w;
        Check(res.AddPatterns.TryGetValue("mouth|k44_sitadasi_a", out w) && Math.Abs(w - 100f) < 0.01f, "drag down drives the pattern fully");
        Check(res.AddShapes.TryGetValue("tongue|bs07_sita.k55_name_a_sita", out w) && Math.Abs(w - 40f) < 0.01f, "half drag right drives the exact shape at half weight");
        Check(res.UsesMouth == false && res.Patterns.Count == 0, "point shapes add on top: they never take the mouth over");
        input.Drags["Tongue"] = new[] { -0.5f, 1f };
        res.Clear();
        FaceMix.Mix(r, "female", input, res);
        Check(res.AddPatterns.ContainsKey("mouth|k44_sitadasi_a") == false && res.AddShapes.ContainsKey("tongue|bs07_sita.k55_name_a_sita") == false, "opposite directions drive nothing");
    }

    // profile (z) axis, other-bone axis lines, "side", "twin X same", colour / oval
    private static void TestThreeAxisPoints()
    {
        FaceRecipes r = FaceRecipes.Parse(
            "[point MouthShift]\nbone *_J_MouthMove\nat 0.5 0.8\nside 0.17 0.80\nx pos -0.006 0 0\ny pos 0 0.004 0\nz pos 0 0 0.004 bone *_J_MouthBase_tr\n" +
            "[point EyeL]\nbone *_J_eye_rs_L\nat 0.64 0.4\ntwin EyeR same\ncolor 3DD68C\nx rot 0 -20 0\n" +
            "[point CornerL]\nbone *_J_Mouth_L\nat 0.6 0.72\nside 0.18 0.718 L\ntwin CornerR\nz pos 0 0 0.003\n" +
            "[point Tongue]\nat 0.5 0.73\nshape oval\nz+ pattern mouth k44_sitadasi_a 100\n");
        Check(r.Errors.Count == 0, "profile / twin / colour point lines parse");
        FacePoint ms = r.Points[0], eye = r.Points[1], corner = r.Points[2], tongue = r.Points[3];
        Check(ms.HasSide && Near(ms.SideX, 149.4f, 0.1f) && Near(ms.SideY, 804.9f, 0.1f) && ms.SideLabel == null, "older side line moved onto the new sketch");
        Check(ms.Z != null && ms.Z.Bone == "*_J_MouthBase_tr" && ms.X.Bone == "*_J_MouthMove", "z line on another bone");
        Check(eye.Twin == "EyeR" && eye.TwinSame && eye.Color == "#3DD68C", "twin same + colour");
        Check(corner.SideLabel == "L" && corner.TwinSame == false, "side label");
        Check(tongue.Oval && tongue.Shapes[0].Axis == 2 && tongue.Shapes[0].Sign == 1, "oval + z+ shape line");

        FaceInput input = new FaceInput();
        input.Drags["MouthShift"] = new[] { 0.5f, 0f, 1f };
        input.Drags["Tongue"] = new[] { 0f, 0f, 0.5f };
        input.Drags["CornerL"] = new[] { 0.2f, 0.3f }; // an older value: no z
        FaceResult res = new FaceResult();
        FaceMix.Mix(r, "female", input, res);
        Check(Near(res.BonePos["*_J_MouthMove"].X, -0.003f) && res.BonePos["*_J_MouthMove"].Z == 0f, "x moves the point's own bone");
        Check(Near(res.BonePos["*_J_MouthBase_tr"].Z, 0.004f), "z moves the bone its line names");
        Check(res.BonePos.ContainsKey("*_J_Mouth_L") == false, "two-value drag: no z offset");
        float w;
        Check(res.AddPatterns.TryGetValue("mouth|k44_sitadasi_a", out w) && Near(w, 50f), "z+ shape at half drag");
        float[] m = FaceMix.MirrorDrag(new[] { 0.5f, -1f, 0.25f });
        Check(m[0] == -0.5f && m[1] == -1f && m[2] == 0.25f, "mirror flips x only, keeps z");
        Check(FaceInput.Axis(new[] { 1f, 2f }, 2) == 0f && FaceInput.Full(new[] { 1f, 2f }).Length == 3, "old two-value drags read as z = 0");
        FaceInput a = new FaceInput(), b = new FaceInput();
        a.Drags["X"] = new[] { 0.1f, 0.2f };
        b.Drags["X"] = new[] { 0.1f, 0.2f, 0f };
        Check(a.Equals(b), "a two-value drag equals the same drag with z = 0");
        b.Drags["X"][2] = 0.5f;
        Check(a.Equals(b) == false && b.IsNeutral == false, "a z-only drag counts");
    }

    // sketch positions, colour names, tongue-only lines
    private static void TestSketchLines()
    {
        FacePoint reach = FaceRecipes.Parse("[point T]\nfront 1 2\nreach 1.5 1.5 2\n").Points[0];
        Check(reach.ReachX == 1.5f && reach.ReachY == 1.5f && reach.ReachZ == 2f, "reach line");
        Check(FaceRecipes.Parse("[point T]\nreach 0 1 1\n").Errors.Count == 1, "reach must be above 0");
        FaceRecipes r = FaceRecipes.Parse(
            "[point CheekL]\nbone *_J_CheekUp_L\nfront 1162 532\nprofile 315 396 L\ncolor blue\ny pos 0 0.003 0\n" +
            "[point Tongue]\nfront 850 702\ncolor purple\nshape oval\nz+ pattern mouth k44_sitadasi_a 100 only tongue\n" +
            "[point Old]\nbone b\nat 0.5 0.547\n");
        Check(r.Errors.Count == 0, "sketch point lines parse");
        FacePoint cheek = r.Points[0], tongue = r.Points[1], old = r.Points[2];
        Check(cheek.FrontX == 1162f && cheek.FrontY == 532f && cheek.SideX == 315f && cheek.SideY == 396f && cheek.SideLabel == "L", "front / profile in sketch pixels");
        Check(cheek.Color == "#5B8CFF" && tongue.Color == "#B062D8", "colour names");
        Check(Near(old.FrontX, 852f, 0.01f) && Near(old.FrontY, 508.5f, 0.01f), "an old 'at' lands on the new drawing (face centre)");
        Check(tongue.Shapes[0].Line.Only == "tongue" && tongue.Shapes[0].Line.Key == "tongue@mouth|k44_sitadasi_a", "only <mesh> key");
        FaceInput input = new FaceInput();
        input.Drags["Tongue"] = new[] { 0f, 0f, 1f };
        FaceResult res = new FaceResult();
        FaceMix.Mix(r, "female", input, res);
        float w;
        Check(res.AddPatterns.TryGetValue("tongue@mouth|k44_sitadasi_a", out w) && Near(w, 100f) && res.AddPatterns.ContainsKey("mouth|k44_sitadasi_a") == false, "tongue-only shape is keyed to the tongue mesh");
        Check(FaceRecipes.Parse("[point P]\ncolor bogus\n").Errors.Count == 1, "unknown colour name is an error");
    }

    // face_limits.csv
    private static void TestLimitsSheet()
    {
        string recipes =
            "[point BrowL]\nbone *_J_Mayu_L\nfront 1017 161\nx rot 0 0 -10\ny pos 0 0.004 0\n" +
            "[point MouthShift]\nbone *_J_MouthMove\nfront 851 840\nx pos -0.006 0 0\nz pos 0 0 0.004 bone *_J_MouthBase_tr\n" +
            "[point CheekR]\nbone *_J_CheekUp_R\nfront 545 535\nx- pattern mouth k39_fukure 100\n" +
            "[point Tongue]\nfront 850 702\nx- pattern mouth k47_sitadasi_d 100 only tongue\nx+ pattern mouth k48_sitadasi_e 100 only tongue\n";
        FaceRecipes a = FaceRecipes.Parse(recipes);
        string sheet = FaceLimits.Write(a);
        FaceRecipes b = FaceRecipes.Parse(recipes);
        FaceLimits.Apply(b, sheet);
        Check(b.Errors.Count == 0, "written sheet reads back without errors");
        Check(b.Points.TrueForAll(p => p.FromLimits), "every point came from the sheet");
        Random rnd = new Random(7);
        bool same = true;
        for (int i = 0; i < 200 && same; i++)
        {
            FaceInput input = new FaceInput();
            foreach (FacePoint p in a.Points)
                input.Drags[p.Name] = new[] { (float)(rnd.NextDouble() * 2 - 1), (float)(rnd.NextDouble() * 2 - 1), (float)(rnd.NextDouble() * 2 - 1) };
            FaceResult ra = new FaceResult(), rb = new FaceResult();
            FaceMix.Mix(a, "female", input, ra);
            FaceMix.Mix(b, "female", input, rb);
            same = SameResult(ra, rb);
        }
        Check(same, "sheet round trip mixes exactly like the recipe lines");
        Check(sheet.Contains("BrowL,right-left,*_J_Mayu_L turn z,10,-10,degrees") && sheet.Contains("Tongue,right-left,mouth shape k47_sitadasi_d on tongue,100,0,weight")
            && sheet.Contains("MouthShift,back-forward,*_J_MouthBase_tr move z,-0.004,0.004,units"), "sheet rows read as expected");

        // asymmetric limits, semicolons + decimal commas, quotes, comments, unknown point
        FaceRecipes c = FaceRecipes.Parse(recipes);
        FaceLimits.Apply(c, "\uFEFF# note; with; semicolons\nPoint;Drag;Changes;Min;Max;Unit\n" +
            "BrowL;down-up;*_J_Mayu_L move y;-0,001;0,006;units\n\"BrowL\";\"left-right\";\"*_J_Mayu_L turn z\";5;-20;degrees\n" +
            "Nobody;down-up;*_J_X move y;1;1;units\nTongue;back-forward;mouth shape k44_sitadasi_a on tongue;0;80;weight\n");
        Check(c.Errors.Count == 1 && c.Errors[0].Contains("Nobody"), "unknown point reported, the rest read");
        FaceInput up = new FaceInput(), down = new FaceInput();
        up.Drags["BrowL"] = new[] { 1f, 1f };
        down.Drags["BrowL"] = new[] { -1f, -1f };
        FaceResult ru = new FaceResult(), rd = new FaceResult();
        FaceMix.Mix(c, "female", up, ru);
        FaceMix.Mix(c, "female", down, rd);
        Check(Near(ru.BonePos["*_J_Mayu_L"].Y, 0.006f) && Near(rd.BonePos["*_J_Mayu_L"].Y, -0.001f), "Min / Max apply to their own direction");
        Check(Near(ru.BoneRot["*_J_Mayu_L"].Z, -20f) && Near(rd.BoneRot["*_J_Mayu_L"].Z, 5f), "turn limits per direction");
        FaceInput t = new FaceInput();
        t.Drags["Tongue"] = new[] { 1f, 0f, 0.5f };
        FaceResult rt = new FaceResult();
        FaceMix.Mix(c, "female", t, rt);
        float w;
        Check(rt.AddPatterns.TryGetValue("tongue@mouth|k44_sitadasi_a", out w) && Near(w, 40f) && rt.AddPatterns.Count == 1, "sheet replaces all of a point's lines");
        Check(c.Points[1].FromLimits == false && c.Points[1].Lines.Count == 2, "points the sheet doesn't list keep their recipe lines");
        Check(c.Points[0].Y != null && Near(c.Points[0].Y.Value.Y, 0.006f), "API axis line follows the sheet");

        FaceRecipes d = FaceRecipes.Parse(recipes);
        FaceLimits.Apply(d, "Point,Min,Max\nBrowL,1,2\n");
        Check(d.Errors.Count == 1 && d.Points[0].FromLimits == false, "a sheet without the columns is rejected");
    }

    // rows that add to the row above, corner rows, the shipped sheet
    private static void TestCornerSheet()
    {
        string recipes =
            "[point MouthShift]\nbone *_J_MouthMove\nfront 851 840\nx pos -0.006 0 0\n" +
            "[point Tongue]\nfront 850 702\nshape oval\nz+ pattern mouth k44_sitadasi_a 100 only tongue\n";
        FaceRecipes r = FaceRecipes.Parse(recipes);
        FaceLimits.Apply(r, "Point,Drag,HSPE Blend Shape Line,Changes,Min,Max,Unit,Notes,,\n" +
            "MouthShift,right-left,,*_J_MouthMove move x,0.003,-0.003,units,whole mouth,,\n" +
            ",,,*_J_MouthBase_s move x,0.002,-0.004,,,add this bone to point,\n" +
            "Tongue,\"(left, forward, up)\",47,mouth shape k48_sitadasi_e on tongue,,100,weight,,,\n" +
            "Tongue,(left),47,mouth shape k48_sitadasi_e on tongue,,50,weight,,,\n" +
            "Tongue,(left),52,k53_fera_a,,40,weight,,,\n" +
            "Tongue,\"(right, back, down)\",34,mouth shape k37_sakebi_cl on tongue,,100,weight,,,\n");
        Check(r.Errors.Count == 0, "corner sheet reads (" + string.Join("; ", r.Errors.ToArray()) + ")");
        FaceInput a = new FaceInput();
        a.Drags["MouthShift"] = new[] { 1f, 0f };
        FaceResult ra = new FaceResult();
        FaceMix.Mix(r, "female", a, ra);
        Check(Near(ra.BonePos["*_J_MouthMove"].X, -0.003f) && Near(ra.BonePos["*_J_MouthBase_s"].X, -0.004f), "a row with no point adds a bone to the row above");
        FacePoint t = r.Points[1];
        Check(t.Poses.Count == 3 && t.Shapes.Count == 0, "corner rows make corner shapes (and replace the recipe line)");
        Func<float, float, float, string, float> at = (x, y, z, key) =>
        {
            FaceInput i = new FaceInput();
            i.Drags["Tongue"] = new[] { x, y, z };
            FaceResult res = new FaceResult();
            FaceMix.Mix(r, "female", i, res);
            float w;
            return res.AddPatterns.TryGetValue(key, out w) ? w : 0f;
        };
        const string E = "tongue@mouth|k48_sitadasi_e", F = "mouth|k53_fera_a", S = "tongue@mouth|k37_sakebi_cl";
        Check(Near(at(1f, 1f, 1f, E), 100f) && Near(at(1f, 0f, 0f, E), 50f) && Near(at(0f, 0f, 0f, E), 0f), "corner weights at the corners (left = her left = +x)");
        Check(Near(at(1f, 1f, 0f, E), 0f), "a corner that doesn't list the shape is 0 there");
        Check(Near(at(0.5f, 0f, 0f, E), 25f) && Near(at(1f, 0.5f, 0.5f, E), 0.25f * 50f + 0.25f * 100f), "blends in between (trilinear)");
        Check(Near(at(1f, 0f, 0f, F), 40f) && Near(at(-1f, 0f, 0f, F), 0f), "a bare key = that mouth shape on every mesh");
        Check(Near(at(-1f, -1f, -1f, S), 100f) && Near(at(1f, 1f, 1f, S), 0f), "right / back / down = -x / -y / -z");

        // written sheet keeps the corners
        string sheet = FaceLimits.Write(r);
        FaceRecipes b = FaceRecipes.Parse(recipes);
        FaceLimits.Apply(b, sheet);
        Check(b.Errors.Count == 0 && Near(b.Points[1].Poses.Find(p => p.Line.Key == E).At[PoseShape.Node(1, 1, 1)], 100f), "corners survive writing the sheet");

        FaceRecipes bad = FaceRecipes.Parse(recipes);
        FaceLimits.Apply(bad, "Point,Drag,Changes,Min,Max\nTongue,(sideways),k53_fera_a,,10\n");
        Check(bad.Errors.Count == 1, "an unreadable corner is reported");
    }

    // the user's copy in their number format; the default sheet under it; decimal commas anywhere
    private static void TestLimitsLocale()
    {
        string recipes =
            "[point BrowL]\nbone *_J_Mayu_L\nfront 1017 161\n" +
            "[point BrowR]\nbone *_J_Mayu_R\nfront 682 161\n" +
            "[point Tongue]\nfront 850 702\n";
        string sheet = "# note one - no commas,,,,,\n# note two; with semicolons,,,,,\nPoint,Drag,Changes,Min,Max,Unit\n" +
            "BrowL,down-up,*_J_Mayu_L move y,-0.001,0.006,units\nBrowL,right-left,*_J_Mayu_L turn z,10,-10,degrees\n" +
            "BrowR,down-up,*_J_Mayu_R move y,-0.002,0.004,units\n" +
            "Tongue,\"(left, forward, up)\",mouth shape k48_sitadasi_e on tongue,,100,weight\n";
        string de = FaceLimits.ForLocale(sheet, new CultureInfo("de-DE"));
        Check(de.Contains("BrowL;down-up;*_J_Mayu_L move y;-0,001;0,006;units") && de.Contains("Tongue;(left, forward, up);mouth shape k48_sitadasi_e on tongue;;100;weight")
            && de.Contains("# note one - no commas;;;;;") && de.Contains("\n# note two, with semicolons;;;;;"), "German copy: ';' columns and decimal commas, text cells as they were");
        Check(FaceLimits.ForLocale(sheet, new CultureInfo("en-US")) == sheet, "English copy: unchanged");
        Check(FaceLimits.ForLocale(de, new CultureInfo("de-DE")) == de, "a semicolon sheet is not converted twice");

        FaceRecipes a = FaceRecipes.Parse(recipes), b = FaceRecipes.Parse(recipes);
        FaceLimits.Apply(a, sheet);
        FaceLimits.Apply(b, de);
        Check(a.Errors.Count == 0 && b.Errors.Count == 0, "both copies read (" + string.Join("; ", b.Errors.ToArray()) + ")");
        FaceInput input = new FaceInput();
        input.Drags["BrowL"] = new[] { 0.3f, 0.8f, 0f };
        input.Drags["BrowR"] = new[] { 0f, -0.5f, 0f };
        input.Drags["Tongue"] = new[] { 1f, 1f, 1f };
        FaceResult ra = new FaceResult(), rb = new FaceResult();
        FaceMix.Mix(a, "female", input, ra);
        FaceMix.Mix(b, "female", input, rb);
        Check(SameResult(ra, rb) && ra.AddPatterns.Count == 1, "the German copy moves the face exactly like the default");

        // Excel's "sep=" row, a quoted decimal comma in a comma sheet, a tab sheet with decimal commas
        FaceRecipes c = FaceRecipes.Parse(recipes);
        FaceLimits.Apply(c, "sep=,\nPoint,Drag,Changes,Min,Max\nBrowL,down-up,*_J_Mayu_L move y,\"-0,001\",\"0,006\"\n");
        FaceRecipes t = FaceRecipes.Parse(recipes);
        FaceLimits.Apply(t, "Point\tDrag\tChanges\tMin\tMax\nBrowL\tdown-up\t*_J_Mayu_L move y\t-0,001\t0,006\n");
        Check(c.Errors.Count == 0 && Near(c.Points[0].Lines[0].Pos.Y, 0.006f) && Near(c.Points[0].Lines[0].Neg.Y, -0.001f), "sep= row skipped, quoted decimal commas read");
        Check(t.Errors.Count == 0 && Near(t.Points[0].Lines[0].Pos.Y, 0.006f), "tab sheet with decimal commas reads");
        float f;
        Check(FaceRecipes.TryFloat("0,25", out f) && Near(f, 0.25f), "decimal comma accepted");
        Check(FaceRecipes.TryFloat("1,000.5", out f) == false && FaceRecipes.TryFloat("1,2,3", out f) == false, "ambiguous numbers rejected");

        // the user's copy over the default: a point it lists replaces the default's lines, the others stay
        FaceRecipes l = FaceRecipes.Parse(recipes);
        FaceLimits.Apply(l, sheet, "Plugins\\HSPE\\face_limits.csv");
        FaceLimits.Apply(l, "Point;Drag;Changes;Min;Max\nBrowL;down-up;*_J_Mayu_L move y;-0,01;0,02\nGone;down-up;*_J_X move y;1;1\n", "UserData\\HSPE\\Face\\face_limits.csv");
        FacePoint bl = l.Points[0], br = l.Points[1];
        Check(bl.Lines.Count == 1 && Near(bl.Lines[0].Pos.Y, 0.02f), "the user's rows replace the default's for that point (its turn row is gone too)");
        Check(br.Lines.Count == 1 && Near(br.Lines[0].Pos.Y, 0.004f) && l.Points[2].Poses.Count == 1, "points the user's copy doesn't list keep the default's");
        Check(l.Errors.Count == 1 && l.Errors[0].StartsWith("UserData\\HSPE\\Face\\face_limits.csv line 3") && l.Errors[0].Contains("update"), "errors name the file they are in");
    }

    /// <summary>The shipped face_recipes.txt + face_limits.csv read without errors (run from the project folder).</summary>
    private static void TestShippedFiles()
    {
        if (System.IO.File.Exists("Data/face_recipes.txt") == false || System.IO.File.Exists("Data/face_limits.csv") == false)
            return;
        FaceRecipes r = FaceRecipes.Parse(System.IO.File.ReadAllText("Data/face_recipes.txt"));
        FaceLimits.Apply(r, System.IO.File.ReadAllText("Data/face_limits.csv"));
        Check(r.Errors.Count == 0, "shipped recipes + limits read (" + string.Join("; ", r.Errors.ToArray()) + ")");
        FacePoint t = r.Points.Find(p => p.Name == "Tongue");
        Check(t != null && t.FromLimits && t.Poses.Count == 12 && t.ReachZ == 2f, "shipped tongue: 11 female shapes + the male one, twice the in-out travel");
        FacePoint m = r.Points.Find(p => p.Name == "MouthShift");
        Check(m.Lines.Count == 6, "shipped MouthShift moves two bones on each axis");
        // one source - the shipped recipes place the dots only, every point's moves come from the sheet
        FaceRecipes bare = FaceRecipes.Parse(System.IO.File.ReadAllText("Data/face_recipes.txt"));
        Check(bare.Points.TrueForAll(p => p.Lines.Count == 0 && p.Shapes.Count == 0 && p.Poses.Count == 0 && p.X == null && p.Y == null && p.Z == null), "shipped recipes have no move lines");
        Check(r.Points.TrueForAll(p => p.FromLimits), "the shipped sheet lists every shipped point");
    }

    private static bool SameResult(FaceResult a, FaceResult b)
    {
        if (a.BonePos.Count != b.BonePos.Count || a.BoneRot.Count != b.BoneRot.Count || a.AddPatterns.Count != b.AddPatterns.Count)
            return false;
        foreach (var p in a.BonePos)
        {
            V3 v;
            if (b.BonePos.TryGetValue(p.Key, out v) == false || Near(v.X, p.Value.X) == false || Near(v.Y, p.Value.Y) == false || Near(v.Z, p.Value.Z) == false)
                return false;
        }
        foreach (var p in a.BoneRot)
        {
            V3 v;
            if (b.BoneRot.TryGetValue(p.Key, out v) == false || Near(v.X, p.Value.X) == false || Near(v.Y, p.Value.Y) == false || Near(v.Z, p.Value.Z) == false)
                return false;
        }
        foreach (var p in a.AddPatterns)
        {
            float w;
            if (b.AddPatterns.TryGetValue(p.Key, out w) == false || Near(w, p.Value) == false)
                return false;
        }
        return true;
    }

    private static int Main(string[] args)
    {
        // tool: Tests.exe --write-limits <face_recipes.txt> <face_limits.csv> (the shipped sheet, from the recipe lines)
        if (args.Length == 3 && args[0] == "--write-limits")
        {
            FaceRecipes r = FaceRecipes.Parse(System.IO.File.ReadAllText(args[1]));
            // the recipes no longer carry the moves - rewrite the existing sheet (normalised) when there is one
            if (System.IO.File.Exists(args[2]))
                FaceLimits.Apply(r, System.IO.File.ReadAllText(args[2]));
            foreach (string e in r.Errors)
                Console.WriteLine("recipe error: " + e);
            System.IO.File.WriteAllText(args[2], FaceLimits.Write(r).Replace("\n", "\r\n"));
            FaceRecipes back = FaceRecipes.Parse(System.IO.File.ReadAllText(args[1]));
            FaceLimits.Apply(back, System.IO.File.ReadAllText(args[2]));
            Console.WriteLine("wrote " + args[2] + " (" + back.Errors.Count + " errors reading it back)");
            return r.Errors.Count + back.Errors.Count;
        }
        // tool: Tests.exe --check <face_recipes.txt> <face_limits.csv> (lists what the plugin would complain about)
        if (args.Length == 3 && args[0] == "--check")
        {
            FaceRecipes r = FaceRecipes.Parse(System.IO.File.ReadAllText(args[1]));
            FaceLimits.Apply(r, System.IO.File.ReadAllText(args[2]));
            foreach (string e in r.Errors)
                Console.WriteLine(e);
            foreach (FacePoint p in r.Points)
                if (p.FromLimits)
                    Console.WriteLine(p.Name + ": " + p.Lines.Count + " bone lines, " + p.Shapes.Count + " shapes, " + p.Poses.Count + " corner shapes");
            return r.Errors.Count;
        }
        TestSketchLines();
        TestLimitsSheet();
        TestCornerSheet();
        TestLimitsLocale();
        TestShippedFiles();
        TestPointShapeLines();
        TestThreeAxisPoints();
        TestPoseIsOptIn();
        TestCaptureKeepsOnlySelectedModules();
        TestCaptureWithoutBonesDropsSwitches();
        TestColliderLinksStripped();
        TestRoundTrip();
        TestApplyNodeFiltersModulesAndMeshes();
        TestCountEntries();
        TestRecipeParse();
        TestRecipeErrors();
        TestBoneMatches();
        TestPatternKeys();
        TestPadWeights();
        TestMix();
        TestOpenClose();
        DragVersionTests.Run(Check);
        FaceStateTests.Run(Check);
        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }
}
