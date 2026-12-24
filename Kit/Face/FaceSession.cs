using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace HSPE.Kit.Face
{
    using HSUIKit;

    /// <summary>One character's face: its rig, what the Face window set (input), what got written (applier), undo.</summary>
    internal sealed class FaceSession
    {
        public readonly PoseController Target;
        public FaceRig Rig;
        public readonly FaceApplier Applier = new FaceApplier();
        public readonly FaceInput Input = new FaceInput();
        public readonly FaceUndo Undo = new FaceUndo();
        public int Version; // bumped when something other than the window changes the input (the Timeline track)
        private readonly FaceResult _result = new FaceResult();

        public FaceSession(PoseController target)
        {
            Target = target;
            Rebind();
        }

        public void Rebind()
        {
            Rig = FaceRig.Bind(Target, FaceSessions.Recipes);
            Input.ExtraPoints = ExtraPoints(Rig);
        }

        /// <summary>Every extra bone gets a runtime point "x:&lt;bone&gt;": x / y = 4 mm local position at full drag.</summary>
        private static List<FacePoint> ExtraPoints(FaceRig rig)
        {
            List<FacePoint> list = new List<FacePoint>();
            foreach (Transform t in rig.ExtraBones)
            {
                if (t == null)
                    continue;
                list.Add(new FacePoint
                {
                    Name = "x:" + t.name,
                    Bone = t.name,
                    X = new BoneLine { Bone = t.name, Value = new V3(0.004f, 0f, 0f) },
                    Y = new BoneLine { Bone = t.name, Value = new V3(0f, 0.004f, 0f) },
                });
            }
            return list;
        }

        public bool Valid { get { return Target != null && Rig != null && Rig.Valid; } }

        /// <summary>
        /// Mix the input and write it (or hand everything back when the input is neutral). An error no longer
        /// leaves the face dead until a scene reload - it is logged, the rig is rebuilt and the write tried once more.
        /// </summary>
        public void Apply()
        {
            try
            {
                ApplyOnce();
                _warned = false;
            }
            catch (System.Exception e)
            {
                // a Timeline face track applies every frame: warn once per failure run, not every frame
                if (_warned == false)
                    UnityEngine.Debug.LogWarning("[HSPE] Face window: write failed on " + (Target != null ? Target.name : "?") + ", rebinding: " + e);
                try
                {
                    Applier.Prune();
                    Rebind();
                    ApplyOnce();
                    _warned = false;
                }
                catch (System.Exception e2)
                {
                    if (_warned == false)
                        UnityEngine.Debug.LogWarning("[HSPE] Face window: write failed again: " + e2);
                    _warned = true;
                }
            }
        }

        private bool _warned;

        /// <summary>
        /// An apply the user made in the Face window (dragging, sliders, mood, vowels, undo, paste, presets, resets):
        /// the only kind that may capture an HSPE edit as the face's base. Timeline, scene loads and the API use Apply.
        /// </summary>
        public void ApplyFromWindow()
        {
            Applier.UserEdit = true;
            try { Apply(); }
            finally { Applier.UserEdit = false; }
        }

        private void ApplyOnce()
        {
            if (Valid == false)
            {
                Applier.Prune();
                Rebind();
            }
            Applier.Like218 = Input.Plays218;
            if (Input.IsNeutral)
            {
                Applier.Release(Rig);
                return;
            }
            FaceMix.Mix(FaceSessions.Recipes, Rig.Sex, Input, _result, Rig.Known);
            Applier.Apply(Rig, FaceSessions.Recipes, _result);
        }

        /// <summary>Whether the last write drove this part (the game's own eye / mouth controls can't show then).</summary>
        public bool Drives(FacePart part)
        {
            return Input.IsNeutral == false && Applier.Owns && _result.Uses(part);
        }

        /// <summary>Drops the face WITHOUT touching HSPE (a load already reset those values): neutral input, nothing owned.</summary>
        public void Forget()
        {
            Input.Radius = 0f;
            Input.Vowel = null;
            Input.EyeOpen = 1f;
            Input.MouthOpen = 0f;
            Input.ClearDrags();
            Applier.Forget();
            Version++;
        }

        public void Reset()
        {
            Input.Radius = 0f;
            Input.Vowel = null;
            Input.EyeOpen = 1f;
            Input.MouthOpen = 0f;
            Input.ClearDrags();
            Applier.Like218 = false;
            Applier.Release(Rig);
        }

        /// <summary>"Reset mood": mood, vowel and the eye / mouth sliders back to neutral; drag points stay.</summary>
        public void ResetMood()
        {
            Input.Radius = 0f;
            Input.Vowel = null;
            Input.EyeOpen = 1f;
            Input.MouthOpen = 0f;
            ApplyFromWindow();
        }

        /// <summary>"Reset points": every drag point back to the middle; the mood stays.</summary>
        public void ResetPoints()
        {
            Input.ClearDrags();
            ApplyFromWindow();
        }

        /// <summary>
        /// "Apply to character": the face's current values stay as ordinary HSPE Blend Shapes / Bones edits
        /// and the window starts from neutral again (its undo steps are dropped: they would re-apply on top).
        /// </summary>
        public void Bake()
        {
            Input.Radius = 0f;
            Input.Vowel = null;
            Input.EyeOpen = 1f;
            Input.MouthOpen = 0f;
            Input.ClearDrags();
            Applier.Bake();
            Undo.Clear();
            Version++;
        }
    }

    /// <summary>Undo / redo of the face input (30 steps; a snapshot is pushed BEFORE each change).</summary>
    internal sealed class FaceUndo
    {
        private const int Max = 30;
        private readonly List<FaceInput> _undo = new List<FaceInput>();
        private readonly List<FaceInput> _redo = new List<FaceInput>();

        public bool CanUndo { get { return _undo.Count != 0; } }
        public bool CanRedo { get { return _redo.Count != 0; } }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
        }

        public void Push(FaceInput before)
        {
            _undo.Add(before.Clone());
            if (_undo.Count > Max)
                _undo.RemoveAt(0);
            _redo.Clear();
        }

        public bool Undo(FaceInput current)
        {
            if (_undo.Count == 0)
                return false;
            _redo.Add(current.Clone());
            current.CopyFrom(_undo[_undo.Count - 1]);
            _undo.RemoveAt(_undo.Count - 1);
            return true;
        }

        public bool Redo(FaceInput current)
        {
            if (_redo.Count == 0)
                return false;
            _undo.Add(current.Clone());
            current.CopyFrom(_redo[_redo.Count - 1]);
            _redo.RemoveAt(_redo.Count - 1);
            return true;
        }
    }

    /// <summary>Shared recipes + one session per character (kept while the character exists).</summary>
    internal static class FaceSessions
    {
        private static FaceRecipes _recipes;
        private static readonly Dictionary<PoseController, FaceSession> _sessions = new Dictionary<PoseController, FaceSession>();
        private static readonly List<PoseController> _dead = new List<PoseController>();

        internal static string RecipePath { get { return Path.Combine(Application.dataPath, "../Plugins/HSPE/face_recipes.txt"); } }
        /// <summary>The default drag point limits sheet, next to the recipes (updates replace it).</summary>
        internal static string DefaultLimitsPath { get { return Path.Combine(Application.dataPath, "../Plugins/HSPE/" + FaceLimits.FileName); } }
        /// <summary>The user's copy (updates never touch UserData), made from the default when the user picks "Edit drag point limits".</summary>
        internal static string LimitsPath { get { return Path.Combine(Application.dataPath, "../UserData/HSPE/Face/" + FaceLimits.FileName); } }
        private const string DefaultLimitsName = "Plugins\\HSPE\\" + FaceLimits.FileName, LimitsName = "UserData\\HSPE\\Face\\" + FaceLimits.FileName;

        /// <summary>
        /// Makes the user's copy of the limits sheet from the default when it doesn't exist yet: in this PC's number
        /// format (FaceLimits.ForLocale), UTF-8 with a BOM so Excel reads it right. False when there is none and
        /// none could be made.
        /// </summary>
        internal static bool EnsureUserLimits()
        {
            string user = LimitsPath;
            if (File.Exists(user))
                return true;
            if (File.Exists(DefaultLimitsPath) == false)
                return false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(user));
                string text = FaceLimits.ForLocale(ReadShared(DefaultLimitsPath), System.Globalization.CultureInfo.CurrentCulture);
                File.WriteAllText(user, text, new System.Text.UTF8Encoding(true));
                Log.Write("face recipes: made your drag point limits sheet " + LimitsName + " from " + DefaultLimitsName);
                return true;
            }
            catch (System.Exception e)
            {
                Log.Write("face recipes: can't make " + user + ": " + e.Message);
                return false;
            }
        }

        internal static FaceRecipes Recipes
        {
            get
            {
                if (_recipes == null)
                    Reload(false);
                return _recipes;
            }
        }

        /// <summary>Reads a file Excel may still have open (it locks it for writing, not reading).</summary>
        private static string ReadShared(string path)
        {
            using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (StreamReader r = new StreamReader(f, System.Text.Encoding.UTF8, true))
                return r.ReadToEnd();
        }

        /// <summary>Re-reads face_recipes.txt; on errors the valid lines still load (bad ones logged + toast).</summary>
        internal static void Reload(bool rebindAll)
        {
            string text = File.Exists(RecipePath) ? File.ReadAllText(RecipePath) : "";
            FaceRecipes r = FaceRecipes.Parse(text);
            // the default sheet, then the user's copy over it (a point it lists takes all its lines from it)
            bool any = false;
            try
            {
                if (File.Exists(DefaultLimitsPath))
                {
                    FaceLimits.Apply(r, ReadShared(DefaultLimitsPath), DefaultLimitsName);
                    any = true;
                }
            }
            catch (System.Exception e)
            {
                r.Errors.Add(DefaultLimitsName + ": " + e.Message);
            }
            try
            {
                if (File.Exists(LimitsPath)) // only once "Edit drag point limits" made it
                {
                    FaceLimits.Apply(r, ReadShared(LimitsPath), LimitsName);
                    any = true;
                }
            }
            catch (System.Exception e)
            {
                r.Errors.Add(LimitsName + ": " + e.Message);
            }
            if (any == false)
                Log.Write("face recipes: no " + FaceLimits.FileName + " in Plugins\\HSPE or UserData\\HSPE\\Face - the drag points don't move");
            foreach (string e in r.Errors)
                Log.Write("face recipes: " + e);
            if (text.Length == 0)
                Log.Write("face recipes: " + RecipePath + " missing or empty");
            _recipes = r;
            if (r.Errors.Count != 0 && global::HSPE.HSPE._kitAvailable)
                ToastRecipeErrors(r.Errors.Count);
            if (rebindAll)
                foreach (KeyValuePair<PoseController, FaceSession> p in _sessions)
                    if (p.Key != null)
                    {
                        p.Value.Rebind();
                        p.Value.Apply();
                    }
        }

        // own method: KitToast (HSUIKit) is only resolved when HSUIKit passed the version check
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ToastRecipeErrors(int count)
        {
            KitToast.Show("Face recipes", count + " bad line(s) skipped - see the log", ToastKind.Warning, 4f);
        }

        /// <summary>The character's session, or null for non-characters / missing HSPE modules.</summary>
        internal static FaceSession Get(PoseController target, bool create)
        {
            if (target == null || !(target is CharaPoseController) || target._blendShapesEditor == null || target._bonesEditor == null)
                return null;
            FaceSession s;
            if (_sessions.TryGetValue(target, out s))
                return s;
            if (create == false)
                return null;
            Prune();
            s = new FaceSession(target);
            _sessions.Add(target, s);
            return s;
        }

        /// <summary>Drops sessions of deleted characters (scene loads / deletes) - they pinned rigs, caches and undo.</summary>
        internal static void Prune()
        {
            _dead.Clear();
            foreach (KeyValuePair<PoseController, FaceSession> p in _sessions)
                if (p.Key == null)
                    _dead.Add(p.Key);
            foreach (PoseController k in _dead)
                _sessions.Remove(k);
            if (_dead.Count != 0)
                FaceTimeline.Forget();
        }
    }
}
