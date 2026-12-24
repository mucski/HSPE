using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using HSPE.AMModules;
using ToolBox.Extensions;
using UnityEngine;

namespace HSPE.Kit.Face
{
    /// <summary>
    /// Writes a FaceResult through HSPE's own Blend Shapes / Bones modules (so scene save, both HSPE windows and
    /// Timeline see ordinary entries) and remembers what it owns: shapes / bone coordinates it stops using are handed
    /// back. A part the mix drives gets every other key of its groups written 0 - the game's defaults sit at 100 and
    /// would otherwise stack under the mood. Only called when an input changed.
    /// Non-destructive, with a fixed base: the face's offsets start from the character's rest pose (shapes: 0),
    /// as in 2.18 - unless the user edits in the Face window while HSPE holds an edit (Blend Shapes / Bones page) on a
    /// shape or bone coordinate the face takes. Only then is that edit captured as the base (UserEdit applies); it is
    /// saved with the face (FaceState, data v3), put back when the face lets go, and kept for later takes. Applies
    /// from Timeline, a scene load or the API never capture: they use the saved base or the rest pose, so playback
    /// gives the same face wherever it starts, whatever other tracks wrote, and faces saved without a base (2.18)
    /// play exactly as before.
    /// </summary>
    internal sealed class FaceApplier
    {
        private struct Rest
        {
            public Vector3 Position; public Quaternion Rotation; // what the offsets start from
            public bool HeldPos, HeldRot;                        // Position / Rotation were HSPE edits: put them back on release
            public bool OwnPos, OwnRot; public Vector3 WrotePos; public Quaternion WroteRot;
        }

        private struct SavedBone { public bool HasPos, HasRot; public Vector3 Pos; public Quaternion Rot; }

        // the base: the HSPE weight a shape had when a window edit made the face take it (only shapes HSPE held;
        // the others start from 0 and go back to the game), and the HSPE bone edits likewise. Kept when the face lets
        // go (a later take - a Timeline key after a neutral one - starts from the same base); cleared by Forget / Bake.
        private readonly Dictionary<SkinnedMeshRenderer, Dictionary<int, float>> _prev = new Dictionary<SkinnedMeshRenderer, Dictionary<int, float>>();
        private readonly Dictionary<Transform, SavedBone> _boneBase = new Dictionary<Transform, SavedBone>();

        /// <summary>True only while an apply comes from the user editing in the Face window: the one time a base may be
        /// captured from what HSPE holds.</summary>
        public bool UserEdit;

        /// <summary>The face was saved by HSPE 2.18 (FaceInput.Plays218): what it lets go of goes back to the game the
        /// way 2.18 did it, so old scenes play the same.</summary>
        public bool Like218;

        /// <summary>
        /// 2.18's hand-back: every write also releases the coordinate the face doesn't use of each bone it already
        /// drove (a Face track that turns a brow drops a Bones-page move of it), and a released value goes back even when
        /// something else changed it since. Not for a window edit, nor once the face has a base: those keep the
        /// user's edits.
        /// </summary>
        private bool Releases218 { get { return Like218 && UserEdit == false && HasBase == false; } }

        /// <summary>A captured base exists (saved with the face even while it is neutral, so playback stays the same).</summary>
        public bool HasBase
        {
            get
            {
                if (_boneBase.Count != 0)
                    return true;
                foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _prev)
                    if (p.Key != null && p.Value.Count != 0)
                        return true;
                return false;
            }
        }

        private readonly Dictionary<SkinnedMeshRenderer, Dictionary<int, float>> _owned = new Dictionary<SkinnedMeshRenderer, Dictionary<int, float>>();
        private readonly Dictionary<SkinnedMeshRenderer, Dictionary<int, float>> _next = new Dictionary<SkinnedMeshRenderer, Dictionary<int, float>>();
        private readonly Dictionary<Transform, Rest> _bones = new Dictionary<Transform, Rest>();
        private readonly List<Transform> _scratch = new List<Transform>();
        private readonly List<SkinnedMeshRenderer> _scratchR = new List<SkinnedMeshRenderer>();
        private readonly List<int> _scratchI = new List<int>();

        public bool Owns
        {
            get
            {
                if (_bones.Count != 0)
                    return true;
                foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _owned)
                    if (p.Value.Count != 0)
                        return true;
                return false;
            }
        }

        public void Apply(FaceRig rig, FaceRecipes recipes, FaceResult result)
        {
            BlendShapesEditor bs = rig.Target._blendShapesEditor;
            BonesEditor bones = rig.Target._bonesEditor;
            if (bs == null || bones == null)
                return;

            // ---- shapes: build the full target set, write it, release what fell out
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _next)
                p.Value.Clear();
            foreach (FaceRig.Group g in rig.Groups)
            {
                if (result.Uses(g.Part) == false)
                    continue;
                // a group none of the mix's keys exist in (male teeth: k00_open etc., the mouth uses k00_smile1...)
                // stays with the game - holding it all at 0 left the teeth clenched
                bool any = false;
                for (int i = 0; i < g.FullKeys.Length && any == false; i++)
                {
                    float w;
                    any = result.Patterns.TryGetValue(g.FullKeys[i], out w) && w > 0f;
                }
                if (any == false)
                    continue;
                Dictionary<int, float> next = Next(g.Renderer);
                for (int i = 0; i < g.Keys.Length; i++)
                {
                    if (recipes.Ignores.Contains(g.Keys[i]))
                        continue;
                    float w;
                    result.Patterns.TryGetValue(g.FullKeys[i], out w);
                    next[g.Indices[i]] = Mathf.Clamp(w, 0f, 100f);
                }
            }
            // meshes the recipe sets exactly ("shape teeth" lines, male heads) are the recipe's, never followers
            _exact.Clear();
            foreach (KeyValuePair<string, float> p in result.Shapes)
            {
                SkinnedMeshRenderer r;
                int index;
                if (rig.FindShape(p.Key, out r, out index))
                    _exact.Add(r);
            }
            Follow(rig, result);
            foreach (KeyValuePair<string, float> p in result.Shapes)
            {
                SkinnedMeshRenderer r;
                int index;
                if (rig.FindShape(p.Key, out r, out index))
                    Next(r)[index] = Mathf.Clamp(p.Value, 0f, 100f);
            }
            AddOnTop(rig, bs, result);
            // a window edit taking a shape: what HSPE holds there becomes its base (put back when the face lets go)
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _next)
                foreach (KeyValuePair<int, float> s in p.Value)
                    Capture(bs, p.Key, s.Key);
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _next)
                foreach (KeyValuePair<int, float> s in p.Value)
                    bs.KitFaceSetWeight(p.Key, s.Key, s.Value);
            // release owned shapes not in the new set
            _scratchR.Clear();
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _owned)
                _scratchR.Add(p.Key);
            foreach (SkinnedMeshRenderer r in _scratchR)
            {
                Dictionary<int, float> now;
                _next.TryGetValue(r, out now);
                _scratchI.Clear();
                foreach (KeyValuePair<int, float> s in _owned[r])
                    if (now == null || now.ContainsKey(s.Key) == false)
                        _scratchI.Add(s.Key);
                foreach (int i in _scratchI)
                    ReleaseShape(bs, r, i);
            }
            // _owned = _next, reusing the dictionaries (Timeline playback applies every frame: no garbage)
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _owned)
                p.Value.Clear();
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _next)
            {
                if (p.Value.Count == 0)
                    continue;
                Dictionary<int, float> owned;
                if (_owned.TryGetValue(p.Key, out owned) == false)
                    _owned.Add(p.Key, owned = new Dictionary<int, float>());
                foreach (KeyValuePair<int, float> s in p.Value)
                    owned[s.Key] = s.Value;
            }

            // ---- bones
            bool all = Releases218;
            _scratch.Clear();
            foreach (KeyValuePair<Transform, Rest> p in _bones)
                _scratch.Add(p.Key);
            _wasPos.Clear();
            _wasRot.Clear();
            foreach (Transform t in _scratch) // start from "nothing owned this time", re-own below
            {
                Rest rest = _bones[t];
                if (rest.OwnPos) _wasPos.Add(t);
                if (rest.OwnRot) _wasRot.Add(t);
                rest.OwnPos = rest.OwnRot = false;
                _bones[t] = rest;
            }
            foreach (KeyValuePair<string, V3> p in result.BonePos)
                if (p.Value.IsZero == false)
                    SetBone(rig, bones, p.Key, p.Value, false);
            foreach (KeyValuePair<string, V3> p in result.BoneRot)
                if (p.Value.IsZero == false)
                    SetBone(rig, bones, p.Key, p.Value, true);
            foreach (Transform t in _scratch)
            {
                Rest rest = _bones[t];
                if (t == null)
                {
                    _bones.Remove(t);
                    continue;
                }
                // only a coordinate the face owned until now goes back (the OTHER coordinate of a bone the face only
                // rotates keeps its Bones-page edit, except on a face saved by 2.18)
                if (rest.OwnPos == false && (all || _wasPos.Contains(t)))
                    ReleaseBone(bones, t, false, rest);
                if (rest.OwnRot == false && (all || _wasRot.Contains(t)))
                    ReleaseBone(bones, t, true, rest);
                if (rest.OwnPos == false && rest.OwnRot == false)
                    _bones.Remove(t);
            }
        }

        private readonly HashSet<Transform> _wasPos = new HashSet<Transform>(), _wasRot = new HashSet<Transform>();

        // ---------------------------------------------------------------- non-destructive

        private bool Owned(SkinnedMeshRenderer r, int index)
        {
            Dictionary<int, float> o;
            return _owned.TryGetValue(r, out o) && o.ContainsKey(index);
        }

        private bool TryPrev(SkinnedMeshRenderer r, int index, out float w)
        {
            Dictionary<int, float> d;
            w = 0f;
            return _prev.TryGetValue(r, out d) && d.TryGetValue(index, out w);
        }

        /// <summary>
        /// A window edit takes a shape the face didn't own: HSPE's value there (if it holds one) is its base from now on;
        /// none = start from 0. Other applies (Timeline, load, API) never capture.
        /// </summary>
        private void Capture(BlendShapesEditor bs, SkinnedMeshRenderer r, int index)
        {
            if (r == null || UserEdit == false || Owned(r, index))
                return;
            float w;
            Dictionary<int, float> d;
            if (bs.KitFaceHolds(r, index, out w))
            {
                if (_prev.TryGetValue(r, out d) == false)
                    _prev.Add(r, d = new Dictionary<int, float>());
                d[index] = w;
            }
            else if (_prev.TryGetValue(r, out d))
                d.Remove(index);
        }

        /// <summary>What a shape shows without the face: its base; else, for a window edit taking it, HSPE's value
        /// (captured right after); else 0 (rest).</summary>
        private float Under(BlendShapesEditor bs, SkinnedMeshRenderer r, int index)
        {
            float w;
            if (Owned(r, index) == false && UserEdit)
                return bs.KitFaceHolds(r, index, out w) ? w : 0f;
            return TryPrev(r, index, out w) ? w : 0f;
        }

        /// <summary>
        /// Drag-point shapes (cheek puff, tongue) add to what the shape shows: the mood's value when the face drives
        /// that part, else what was there before the face. They never zero the rest of the part.
        /// </summary>
        private void AddOnTop(FaceRig rig, BlendShapesEditor bs, FaceResult result)
        {
            foreach (KeyValuePair<string, float> p in result.AddPatterns)
            {
                if (p.Value == 0f)
                    continue;
                // "tongue@mouth|k44_sitadasi_a" = that key on the tongue mesh only (split once and cached:
                // a Face track runs this every frame and must not allocate)
                string key = p.Key, only = null;
                if (key.IndexOf('@') > 0)
                {
                    string[] split;
                    if (_onlySplit.TryGetValue(key, out split) == false)
                    {
                        int at = key.IndexOf('@');
                        _onlySplit.Add(key, split = new[] { key.Substring(0, at), key.Substring(at + 1) });
                    }
                    only = split[0];
                    key = split[1];
                }
                foreach (FaceRig.Group g in rig.Groups)
                {
                    if (only != null && g.Mesh != only)
                        continue;
                    for (int i = 0; i < g.FullKeys.Length; i++)
                        if (g.FullKeys[i] == key)
                            AddOne(bs, g.Renderer, g.Indices[i], p.Value);
                }
            }
            foreach (KeyValuePair<string, float> p in result.AddShapes)
            {
                SkinnedMeshRenderer r;
                int index;
                if (p.Value != 0f && rig.FindShape(p.Key, out r, out index))
                    AddOne(bs, r, index, p.Value);
            }
        }

        private static readonly Dictionary<string, string[]> _onlySplit = new Dictionary<string, string[]>(); // "mesh@part|key" -> {mesh, part|key}

        private void AddOne(BlendShapesEditor bs, SkinnedMeshRenderer r, int index, float add)
        {
            if (r == null)
                return;
            Dictionary<int, float> next = Next(r);
            float under;
            if (next.TryGetValue(index, out under) == false)
                under = Under(bs, r, index);
            next[index] = Mathf.Clamp(under + add, 0f, 100f);
        }

        /// <summary>A shape the face lets go of: back to its base (kept for the next take), else to the game.</summary>
        private void ReleaseShape(BlendShapesEditor bs, SkinnedMeshRenderer r, int index)
        {
            float w;
            bool had = TryPrev(r, index, out w);
            if (r == null)
                return;
            if (Releases218)
            {
                bs.KitFaceRelease(r, index);
                return;
            }
            // changed elsewhere since the face wrote it (Blend Shapes page, preset, Timeline): that edit stays
            Dictionary<int, float> o;
            float wrote, held;
            if (_owned.TryGetValue(r, out o) && o.TryGetValue(index, out wrote) && (bs.KitFaceHolds(r, index, out held) == false || Mathf.Abs(held - wrote) > 0.01f))
                return;
            if (had)
                bs.KitFaceSetWeight(r, index, w);
            else
                bs.KitFaceRelease(r, index);
        }

        private void ReleaseBone(BonesEditor bones, Transform t, bool rotation, Rest rest)
        {
            if (t == null)
                return;
            if (Releases218)
            {
                bones.KitFaceRelease(t, rotation);
                return;
            }
            // changed elsewhere since the face wrote it (Bones page, preset, Timeline): that edit stays
            Vector3 pos;
            Quaternion rot;
            bool holds = bones.KitFaceHolds(t, rotation, out pos, out rot);
            if (rotation ? holds == false || 1f - Mathf.Abs(Quaternion.Dot(rot, rest.WroteRot)) > 1e-6f
                         : holds == false || (pos - rest.WrotePos).sqrMagnitude > 1e-10f)
                return;
            if (rotation)
            {
                if (rest.HeldRot) bones.KitFaceSetRotation(t, rest.Rotation);
                else bones.KitFaceRelease(t, true);
            }
            else
            {
                if (rest.HeldPos) bones.KitFaceSetPosition(t, rest.Position);
                else bones.KitFaceRelease(t, false);
            }
        }

        private readonly HashSet<SkinnedMeshRenderer> _exact = new HashSet<SkinnedMeshRenderer>();
        private readonly HashSet<SkinnedMeshRenderer> _named = new HashSet<SkinnedMeshRenderer>();
        private readonly HashSet<int> _seen = new HashSet<int>();
        private readonly List<int> _keysScratch = new List<int>();

        /// <summary>
        /// A teeth / tongue / lashes / tears mesh whose shape names matched nothing this time (some heads
        /// name them differently, so the teeth stayed shut while the mouth opened) follows the head the way the game
        /// moves it: through the game's pattern table, head shape -> this mesh's shape. Every shape the table uses on
        /// that mesh is written (0 when unused), like the name groups, so the game's own expression can't stack under it.
        /// </summary>
        private void Follow(FaceRig rig, FaceResult result)
        {
            if (rig.Links.Count == 0)
                return;
            _named.Clear(); // meshes the name groups wrote: their own names matched, those win
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _next)
                if (p.Value.Count != 0)
                    _named.Add(p.Key);
            foreach (FaceRig.Link l in rig.Links)
            {
                if (result.Uses(l.Part) == false || l.Follower == null || l.Source == null || _exact.Contains(l.Follower) || _named.Contains(l.Follower))
                    continue;
                Dictionary<int, float> src;
                if (_next.TryGetValue(l.Source, out src) == false || src.Count == 0)
                    continue;
                int count = l.Follower.sharedMesh != null ? l.Follower.sharedMesh.blendShapeCount : 0;
                int n = Mathf.Min(l.SourcePtn.Length, l.FollowerPtn.Length);
                // anything to follow? (a mood that leaves this part alone wrote nothing on the head's shapes for it)
                bool any = false;
                for (int i = 0; i < n && any == false; i++)
                {
                    FBSTargetInfo.CloseOpen s = l.SourcePtn[i];
                    float w;
                    if (s != null)
                        any = (src.TryGetValue(s.Close, out w) && w > 0f) || (src.TryGetValue(s.Open, out w) && w > 0f);
                }
                if (any == false || count == 0)
                    continue;
                Dictionary<int, float> next = Next(l.Follower);
                foreach (FBSTargetInfo.CloseOpen f in l.FollowerPtn)
                {
                    if (f == null)
                        continue;
                    if (f.Close >= 0 && f.Close < count && next.ContainsKey(f.Close) == false) next[f.Close] = 0f;
                    if (f.Open >= 0 && f.Open < count && next.ContainsKey(f.Open) == false) next[f.Open] = 0f;
                }
                // each head shape counts once (patterns share shapes: eye pattern 7 reuses pattern 1's closed eyes)
                _seen.Clear();
                for (int i = 0; i < n; i++)
                {
                    FBSTargetInfo.CloseOpen s = l.SourcePtn[i], f = l.FollowerPtn[i];
                    if (s == null || f == null)
                        continue;
                    if (s.Close == s.Open)
                    {
                        // a one-shape pattern on the head (pout, tongue out): its weight goes to the follower's open shape
                        AddFollow(src, s.Close, f.Open >= 0 ? f.Open : f.Close, next, count);
                        continue;
                    }
                    AddFollow(src, s.Close, f.Close, next, count);
                    AddFollow(src, s.Open, f.Open, next, count);
                }
                _keysScratch.Clear();
                foreach (KeyValuePair<int, float> p in next)
                    _keysScratch.Add(p.Key);
                foreach (int k in _keysScratch)
                    next[k] = Mathf.Clamp(next[k], 0f, 100f);
            }
        }

        private void AddFollow(Dictionary<int, float> src, int from, int to, Dictionary<int, float> next, int count)
        {
            if (from < 0 || to < 0 || to >= count || _seen.Add(from) == false)
                return;
            float w;
            if (src.TryGetValue(from, out w) == false || w == 0f)
                return;
            float old;
            next.TryGetValue(to, out old);
            next[to] = old + w;
        }

        /// <summary>Forgets renderers / bones that were destroyed (a head swap), so nothing touches them again.</summary>
        public void Prune()
        {
            _scratchR.Clear();
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _owned)
                if (p.Key == null)
                    _scratchR.Add(p.Key);
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _next)
                if (p.Key == null && _scratchR.Contains(p.Key) == false)
                    _scratchR.Add(p.Key);
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _prev)
                if (p.Key == null && _scratchR.Contains(p.Key) == false)
                    _scratchR.Add(p.Key);
            foreach (SkinnedMeshRenderer r in _scratchR)
            {
                _owned.Remove(r);
                _next.Remove(r);
                _prev.Remove(r);
            }
            _scratch.Clear();
            foreach (KeyValuePair<Transform, Rest> p in _bones)
                if (p.Key == null)
                    _scratch.Add(p.Key);
            foreach (Transform t in _scratch)
                _bones.Remove(t);
            _scratch.Clear();
            foreach (KeyValuePair<Transform, SavedBone> p in _boneBase)
                if (p.Key == null)
                    _scratch.Add(p.Key);
            foreach (Transform t in _scratch)
                _boneBase.Remove(t);
        }

        private Dictionary<int, float> Next(SkinnedMeshRenderer r)
        {
            Dictionary<int, float> d;
            if (_next.TryGetValue(r, out d) == false)
                _next.Add(r, d = new Dictionary<int, float>());
            return d;
        }

        private void SetBone(FaceRig rig, BonesEditor bones, string pattern, V3 v, bool rotation)
        {
            Transform t = rig.FindBone(pattern);
            if (t == null)
                return;
            Rest rest;
            if (_bones.TryGetValue(t, out rest) == false)
                rest = CaptureRest(bones, t, rotation == false, rotation);
            else if (rotation ? (rest.OwnRot || _wasRot.Contains(t)) == false : (rest.OwnPos || _wasPos.Contains(t)) == false)
            {
                // the face takes the bone's OTHER coordinate for the first time: its own base
                Rest now = CaptureRest(bones, t, rotation == false, rotation);
                if (rotation) { rest.Rotation = now.Rotation; rest.HeldRot = now.HeldRot; }
                else { rest.Position = now.Position; rest.HeldPos = now.HeldPos; }
            }
            if (rotation)
            {
                rest.WroteRot = rest.Rotation * Quaternion.Euler(v.X, v.Y, v.Z);
                bones.KitFaceSetRotation(t, rest.WroteRot);
                rest.OwnRot = true;
            }
            else
            {
                rest.WrotePos = rest.Position + new Vector3(v.X, v.Y, v.Z);
                bones.KitFaceSetPosition(t, rest.WrotePos);
                rest.OwnPos = true;
            }
            _bones[t] = rest;
        }

        /// <summary>
        /// The pose the face's offsets start from for the coordinate(s) being taken: the game's rest pose, or the
        /// bone's base. A window edit taking it (UserEdit) first captures HSPE's edit there as the base (none = rest);
        /// nothing else ever re-captures, so Timeline playback can't pick up what another track wrote that frame.
        /// </summary>
        private Rest CaptureRest(BonesEditor bones, Transform t, bool position, bool rotation)
        {
            Rest rest = new Rest();
            bones.KitFaceRest(t, out rest.Position, out rest.Rotation); // the game's pose
            SavedBone b;
            _boneBase.TryGetValue(t, out b);
            if (UserEdit)
            {
                Vector3 p;
                Quaternion q;
                if (position)
                {
                    b.HasPos = bones.KitFaceHolds(t, false, out p, out q);
                    b.Pos = p;
                }
                if (rotation)
                {
                    b.HasRot = bones.KitFaceHolds(t, true, out p, out q);
                    b.Rot = q;
                }
                if (b.HasPos || b.HasRot)
                    _boneBase[t] = b;
                else
                    _boneBase.Remove(t);
            }
            if (b.HasPos) { rest.Position = b.Pos; rest.HeldPos = true; }
            if (b.HasRot) { rest.Rotation = b.Rot; rest.HeldRot = true; }
            return rest;
        }

        /// <summary>
        /// True when something else (Blend Shapes / Bones page, a paste, Timeline) changed or dropped a value this
        /// applier wrote. Iterates without allocating; the window asks about once a second.
        /// </summary>
        public bool Tampered(FaceRig rig)
        {
            string what;
            return Tampered(rig, out what);
        }

        /// <summary>Also says what changed (for output_log.txt), e.g. "cf_O_head shape 34 (face 0, HSPE 100)".</summary>
        public bool Tampered(FaceRig rig, out string what)
        {
            what = null;
            if (rig == null || rig.Target == null)
                return false;
            BlendShapesEditor bs = rig.Target._blendShapesEditor;
            BonesEditor bones = rig.Target._bonesEditor;
            if (bs != null)
                foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _owned)
                {
                    if (p.Key == null)
                        continue;
                    foreach (KeyValuePair<int, float> s in p.Value)
                    {
                        float held;
                        bool holds = bs.KitFaceHolds(p.Key, s.Key, out held);
                        if (holds == false || Mathf.Abs(held - s.Value) > 0.01f)
                        {
                            what = p.Key.name + " shape " + s.Key + " " + ShapeName(p.Key, s.Key) + " (face " + s.Value.ToString("0.##") + ", HSPE " + (holds ? held.ToString("0.##") : "none") + ")";
                            return true;
                        }
                    }
                }
            if (bones != null)
                foreach (KeyValuePair<Transform, Rest> p in _bones)
                {
                    if (p.Key == null)
                        continue;
                    Vector3 pos;
                    Quaternion rot;
                    if (p.Value.OwnPos && (bones.KitFaceHolds(p.Key, false, out pos, out rot) == false || (pos - p.Value.WrotePos).sqrMagnitude > 1e-10f))
                    {
                        what = p.Key.name + " position (face " + p.Value.WrotePos.ToString("F4") + ", HSPE " + pos.ToString("F4") + ")";
                        return true;
                    }
                    // not Quaternion.Angle: it reports ~0.02-0.04 degrees for IDENTICAL rotations (acos precision) - that
                    // was a false "changed elsewhere" on every rotated face point
                    if (p.Value.OwnRot && (bones.KitFaceHolds(p.Key, true, out pos, out rot) == false || 1f - Mathf.Abs(Quaternion.Dot(rot, p.Value.WroteRot)) > 1e-6f))
                    {
                        what = p.Key.name + " rotation (face " + p.Value.WroteRot.eulerAngles.ToString("F2") + ", HSPE " + rot.eulerAngles.ToString("F2") + ")";
                        return true;
                    }
                }
            return false;
        }

        private static string ShapeName(SkinnedMeshRenderer r, int index)
        {
            try { return r.sharedMesh != null && index < r.sharedMesh.blendShapeCount ? r.sharedMesh.GetBlendShapeName(index) : ""; }
            catch { return ""; }
        }

        /// <summary>Stops owning anything without writing (HSPE's own load already reset / replaced the values); the
        /// base goes too.</summary>
        public void Forget()
        {
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _owned)
                p.Value.Clear();
            _bones.Clear();
            _prev.Clear();
            _boneBase.Clear();
        }

        /// <summary>Hands everything back to the base values (or the game). The base itself is kept: the next take - a
        /// Timeline key after a neutral one - starts from the same place.</summary>
        public void Release(FaceRig rig)
        {
            if (rig == null || rig.Target == null)
                return;
            BlendShapesEditor bs = rig.Target._blendShapesEditor;
            BonesEditor bones = rig.Target._bonesEditor;
            if (bs != null)
                foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _owned)
                    if (p.Key != null)
                    {
                        _scratchI.Clear();
                        foreach (KeyValuePair<int, float> s in p.Value)
                            _scratchI.Add(s.Key);
                        foreach (int i in _scratchI)
                            ReleaseShape(bs, p.Key, i);
                    }
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _owned)
                p.Value.Clear();
            if (bones != null)
                foreach (KeyValuePair<Transform, Rest> p in _bones)
                    if (p.Key != null)
                    {
                        if (p.Value.OwnPos) ReleaseBone(bones, p.Key, false, p.Value);
                        if (p.Value.OwnRot) ReleaseBone(bones, p.Key, true, p.Value);
                    }
            _owned.Clear();
            _bones.Clear();
        }

        // ---------------------------------------------------------------- scene data

        /// <summary>
        /// The base, inside the scene's &lt;face&gt; node: &lt;prev m="mesh path" i="index" w="weight"/&gt; and
        /// &lt;prevbone b="bone path" p="x,y,z" r="x,y,z,w"/&gt;. Paths are relative to the character, like HSPE's.
        /// </summary>
        public void WriteBase(XmlTextWriter w, Transform root)
        {
            foreach (KeyValuePair<SkinnedMeshRenderer, Dictionary<int, float>> p in _prev)
            {
                if (p.Key == null)
                    continue;
                string path = p.Key.transform.GetPathFrom(root);
                foreach (KeyValuePair<int, float> s in p.Value)
                {
                    w.WriteStartElement("prev");
                    w.WriteAttributeString("m", path);
                    w.WriteAttributeString("i", s.Key.ToString(CultureInfo.InvariantCulture));
                    w.WriteAttributeString("w", s.Value.ToString("R", CultureInfo.InvariantCulture));
                    w.WriteEndElement();
                }
            }
            foreach (KeyValuePair<Transform, SavedBone> p in _boneBase)
            {
                if (p.Key == null || (p.Value.HasPos == false && p.Value.HasRot == false))
                    continue;
                w.WriteStartElement("prevbone");
                w.WriteAttributeString("b", p.Key.GetPathFrom(root));
                if (p.Value.HasPos)
                    w.WriteAttributeString("p", Floats(p.Value.Pos.x, p.Value.Pos.y, p.Value.Pos.z));
                if (p.Value.HasRot)
                    w.WriteAttributeString("r", Floats(p.Value.Rot.x, p.Value.Rot.y, p.Value.Rot.z, p.Value.Rot.w));
                w.WriteEndElement();
            }
        }

        /// <summary>
        /// The saved base (a scene load, face data v2 / v3). Faces saved without one (v1, HSPE 2.18) keep the rest pose:
        /// FaceState doesn't call this for them.
        /// </summary>
        public void ReadBase(XmlNode face, Transform root)
        {
            _prev.Clear();
            _boneBase.Clear();
            foreach (XmlNode n in face.ChildNodes)
            {
                if (n.Attributes == null)
                    continue;
                if (n.Name == "prev")
                {
                    XmlAttribute m = n.Attributes["m"], i = n.Attributes["i"], wt = n.Attributes["w"];
                    int index;
                    float weight;
                    if (m == null || i == null || wt == null || int.TryParse(i.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out index) == false
                        || float.TryParse(wt.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out weight) == false)
                        continue;
                    Transform t = root.Find(m.Value);
                    SkinnedMeshRenderer r = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                    if (r == null)
                        continue;
                    Dictionary<int, float> d;
                    if (_prev.TryGetValue(r, out d) == false)
                        _prev.Add(r, d = new Dictionary<int, float>());
                    d[index] = weight;
                }
                else if (n.Name == "prevbone")
                {
                    XmlAttribute b = n.Attributes["b"], pa = n.Attributes["p"], ra = n.Attributes["r"];
                    Transform t = b != null ? root.Find(b.Value) : null;
                    if (t == null)
                        continue;
                    SavedBone sb = new SavedBone();
                    float[] v;
                    if (pa != null && (v = ParseFloats(pa.Value, 3)) != null) { sb.HasPos = true; sb.Pos = new Vector3(v[0], v[1], v[2]); }
                    if (ra != null && (v = ParseFloats(ra.Value, 4)) != null) { sb.HasRot = true; sb.Rot = new Quaternion(v[0], v[1], v[2], v[3]); }
                    if (sb.HasPos || sb.HasRot)
                        _boneBase[t] = sb;
                }
            }
        }

        private static string Floats(params float[] f)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < f.Length; i++)
            {
                if (i != 0)
                    sb.Append(',');
                sb.Append(f[i].ToString("R", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static float[] ParseFloats(string s, int n)
        {
            string[] w = s.Split(',');
            if (w.Length != n)
                return null;
            float[] f = new float[n];
            for (int i = 0; i < n; i++)
                if (float.TryParse(w[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i]) == false)
                    return null;
            return f;
        }

        /// <summary>
        /// "Apply to character": the face's values stay in HSPE as ordinary Blend Shapes / Bones edits and the face
        /// stops owning them (nothing is written or put back).
        /// </summary>
        public void Bake()
        {
            Forget();
        }
    }
}
