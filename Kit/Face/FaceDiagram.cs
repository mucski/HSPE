using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace HSPE.Kit.Face
{
    using HSUIKit;


    /// <summary>
    /// The Face window's left side: the face sketch (EroGraphy's drawing, front view on the right, profile
    /// on the left) with one dot per recipe drag point (plus pinned extra bones). Front: drag = right / up; profile:
    /// left-right = forward / back (the point's z), up-down = the same value as in the front view. Shift = the twin
    /// follows (mirrored, or the same way for "twin X same"), Ctrl = fine; right-click = reset the point; double-click
    /// empty space = reset every drag. Values live in FaceSession.Input (Get / Set, -1..1 per axis: x, y, z).
    /// the drawing is sized to the largest that keeps every dot inside the panel at a full drag.
    /// </summary>
    internal sealed class FaceDiagram : MonoBehaviour
    {
        // the sketch's pixels: dots are placed in these ("front x y" / "profile x y" recipe lines)
        internal const float SketchW = 1255f, SketchH = 1043f;
        private const float Reach = 75f; // a full drag moves the dot this far (sketch pixels)

        internal delegate bool BeginHandler(); // false = don't start (the window asked before overwriting)

        private sealed class Handle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
        {
            public FaceDiagram owner;
            public FacePoint point;
            public bool pinned, side;
            public Vector2 at; // sketch pixels, from the top-left
            public RectTransform rect;
            public Image dot, ring;
            public Text label;
            public bool hover, dragging, allowed;
            public Vector2 last;

            public void OnPointerEnter(PointerEventData e) { hover = true; owner.Paint(this); }
            public void OnPointerExit(PointerEventData e) { hover = false; owner.Paint(this); }
            public void OnBeginDrag(PointerEventData e) { owner.BeginDrag(this, e); }
            public void OnDrag(PointerEventData e) { owner.Drag(this, e); }
            public void OnEndDrag(PointerEventData e) { owner.EndDrag(this); }

            public void OnPointerClick(PointerEventData e)
            {
                if (e.button == PointerEventData.InputButton.Right && e.dragging == false)
                    owner.ResetPoint(this);
            }
        }

        private sealed class Background : MonoBehaviour, IPointerClickHandler
        {
            public FaceDiagram owner;
            public void OnPointerClick(PointerEventData e) { owner.BackgroundClick(e); }
        }

        public BeginHandler OnBegin;   // before a change: the window pushes undo (and may refuse)
        public VoidHandler OnChanged;  // the input changed: mix + write
        public VoidHandler OnEnd;      // a gesture ended
        public VoidHandler OnResetPoints, OnApply; // the two buttons at the top

        private const string Hint = "Drag points · Shift mirrors · Ctrl fine · right-click resets · profile: left / right = forward / back";

        private RectTransform _areaHost, _area;
        private Text _hint;
        private FaceSession _session;
        private readonly List<Handle> _handles = new List<Handle>();
        private string _pinBone; // waiting for a click to place this extra bone
        private float _scale = 0.3f; // UI pixels per sketch pixel
        private float _dot = 14f;    // dot diameter (UI pixels)

        public static FaceDiagram Create(RectTransform parent)
        {
            RectTransform host = Kit.Rect(parent, "FaceDiagram");
            Kit.Fill(host);
            Image bg = host.gameObject.AddComponent<Image>();
            Kit.SetSprite(bg, Sprites.Rounded(Theme.RadiusSmall));
            bg.color = Kit.Shade(Theme.Surface, -0.12f);
            bg.raycastTarget = false;
            FaceDiagram d = host.gameObject.AddComponent<FaceDiagram>();

            // the drawing: between the button row and the hint strip; Layout() sizes and centres it
            d._areaHost = Kit.Rect(host, "AreaHost");
            Kit.Fill(d._areaHost, 8f, 34f, 8f, 44f);
            Image hit = d._areaHost.gameObject.AddComponent<Image>();
            hit.color = Color.clear; // clicks on empty space (double-click resets, pinning extra bones)
            d._areaHost.gameObject.AddComponent<Background>().owner = d;
            d._area = Kit.Rect(d._areaHost, "Area");
            d._area.anchorMin = d._area.anchorMax = new Vector2(0.5f, 0.5f);
            d._area.pivot = new Vector2(0f, 1f);
            Image face = Kit.Image(d._area, "Face", SketchSprite, Kit.Alpha(Theme.TextDim, 0.9f), false);
            Kit.Fill(face.rectTransform);
            face.raycastTarget = false;

            // Reset points / Apply to character, one row at the top, above the drawing
            KitButton reset = KitButton.Create(host, "Reset points", ButtonStyle.Secondary, () => { if (d.OnResetPoints != null) d.OnResetPoints(); });
            Kit.Anchor(reset.Rect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(10f, -8f), new Vector2(132f, 28f));
            KitTooltip.Attach(reset.gameObject, "Every drag point back to the middle (the mood stays). Edits made on the Blend Shapes / Bones pages come back");
            KitButton apply = KitButton.Create(host, "Apply to character", ButtonStyle.Secondary, () => { if (d.OnApply != null) d.OnApply(); });
            Kit.Anchor(apply.Rect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(150f, -8f), new Vector2(150f, 28f));
            KitTooltip.Attach(apply.gameObject, "Keep this face as ordinary HSPE edits (Blend Shapes / Bones pages) and start the Face window from neutral");

            d._hint = Kit.MakeText(host, "Hint", Hint, Theme.SmallSize, Theme.TextDim, TextAnchor.LowerCenter);
            d._hint.horizontalOverflow = HorizontalWrapMode.Wrap;
            d._hint.rectTransform.anchorMin = new Vector2(0f, 0f);
            d._hint.rectTransform.anchorMax = new Vector2(1f, 0f);
            d._hint.rectTransform.offsetMin = new Vector2(8f, 3f);
            d._hint.rectTransform.offsetMax = new Vector2(-8f, 32f);
            d._hint.alignment = TextAnchor.MiddleCenter;
            return d;
        }

        // ---------------------------------------------------------------- binding

        public void Bind(FaceSession session)
        {
            _session = session;
            _pinBone = null;
            Rebuild();
        }

        /// <summary>Shown when its bone exists on this head - or, for a shapes-only point (tongue), one of its shapes.</summary>
        private bool Usable(FacePoint p)
        {
            if (p.Bone != null)
                return _session.Rig.FindBone(p.Bone) != null;
            foreach (PointShape s in p.Shapes)
                if (Has(s.Line))
                    return true;
            foreach (PoseShape s in p.Poses) // corner shapes (the tongue)
                if (Has(s.Line))
                    return true;
            foreach (AxisLine l in p.Lines)
                if (l.Bone != null && _session.Rig.FindBone(l.Bone) != null)
                    return true;
            return false;
        }

        /// <summary>This head has the shape (on the named mesh, for "on tongue" lines).</summary>
        private bool Has(ShapeLine line)
        {
            if (line.Mesh == null)
            {
                string key = FaceRecipes.PartName(line.Part) + "|" + line.Name;
                foreach (FaceRig.Group g in _session.Rig.Groups)
                    if ((line.Only == null || g.Mesh == line.Only) && System.Array.IndexOf(g.FullKeys, key) >= 0)
                        return true;
                return false;
            }
            SkinnedMeshRenderer r;
            int index;
            return _session.Rig.FindShape(line.Key, out r, out index);
        }

        public void Rebuild()
        {
            foreach (Handle h in _handles)
                Destroy(h.gameObject);
            _handles.Clear();
            if (_session == null)
                return;
            foreach (FacePoint p in FaceSessions.Recipes.Points)
            {
                if (Usable(p) == false)
                    continue;
                AddHandle(p, new Vector2(p.FrontX, p.FrontY), false, false);
                if (p.HasSide)
                    AddHandle(p, new Vector2(p.SideX, p.SideY), false, true);
            }
            foreach (FacePoint p in _session.Input.ExtraPoints)
            {
                Vector2 at;
                if (FacePins.TryGet(p.Bone, out at))
                    AddHandle(p, new Vector2(at.x * SketchW, at.y * SketchH), true, false);
            }
            // oval dots (the tongue) go behind every other dot (index 0 is the drawing)
            foreach (Handle h in _handles)
                if (h.point.Oval)
                    h.rect.SetSiblingIndex(1);
            _laidOut = Vector2.zero; // sizes depend on the dots
            LayOut();
        }

        private void AddHandle(FacePoint p, Vector2 at, bool pinned, bool side)
        {
            RectTransform rt = Kit.Rect(_area, (side ? "Side " : "Point ") + p.Name);
            rt.anchorMin = rt.anchorMax = new Vector2(at.x / SketchW, 1f - at.y / SketchH);
            Handle h = rt.gameObject.AddComponent<Handle>();
            h.owner = this;
            h.point = p;
            h.pinned = pinned;
            h.side = side;
            h.at = at;
            h.rect = rt;
            Image hit = rt.gameObject.AddComponent<Image>();
            hit.color = Color.clear; // raycast target for the handle
            h.ring = Kit.Image(rt, "Ring", Sprites.Ring, Theme.Warning);
            h.dot = Kit.Image(rt, "Dot", Sprites.Circle, DotColor(p, pinned));
            // L / R on both views (cheeks, lower cheeks, mouth corners)
            if (p.SideLabel != null && pinned == false)
            {
                h.label = Kit.MakeText(h.dot.rectTransform, "Label", p.SideLabel, 10, Color.white, TextAnchor.MiddleCenter);
                h.label.fontStyle = FontStyle.Bold;
                h.label.raycastTarget = false;
                Kit.Fill(h.label.rectTransform);
            }
            Size(h);
            string what = (pinned ? "Extra bone " : "") + Nice(p.Name) + (p.Bone != null ? "  ·  " + p.Bone.Replace("*_", "") : "");
            KitTooltip.Attach(rt.gameObject, side
                ? what + " (profile)\nLeft / right = forward / back · up / down · Shift: twin too · right-click resets"
                : what + "\nDrag · Shift " + (p.TwinSame ? "moves both" : "mirrors") + " · Ctrl fine · right-click resets");
            _handles.Add(h);
        }

        /// <summary>Dot / ring / hit sizes for the current dot size (they grow with the drawing).</summary>
        private void Size(Handle h)
        {
            Vector2 size = h.point.Oval ? new Vector2(_dot * 1.6f, _dot * 0.9f) : new Vector2(_dot, _dot);
            h.rect.sizeDelta = size + new Vector2(6f, 6f); // hit area
            Kit.Anchor(h.ring.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size + new Vector2(8f, 8f));
            Kit.Anchor(h.dot.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size);
            if (h.label != null)
                h.label.fontSize = Mathf.Clamp(Mathf.RoundToInt(_dot * 0.72f), 8, 15);
        }

        private static string Nice(string name)
        {
            return name.StartsWith("x:") ? name.Substring(2) : name;
        }

        private static readonly Color Blue = new Color32(0x5B, 0x8C, 0xFF, 0xFF);
        private static readonly Color Grey = new Color32(0x97, 0x9D, 0xAB, 0xFF);

        private static Color DotColor(FacePoint p, bool pinned)
        {
            if (pinned)
                return Grey;
            Color c;
            if (p.Color != null && ColorUtility.TryParseHtmlString(p.Color, out c))
                return c;
            return Blue; // every point names its colour ("color blue / pink / orange / green / purple")
        }

        // ---------------------------------------------------------------- layout

        private Vector2 _laidOut;

        /// <summary>
        /// The largest drawing that keeps the whole sketch and every dot - at a full drag in any direction, with its
        /// ring - inside the panel; centred on what it holds.
        /// </summary>
        private void LayOut()
        {
            Rect r = _areaHost.rect;
            if (r.width <= 1f || r.height <= 1f)
                return;
            _laidOut = r.size;
            float xmin = 0f, xmax = SketchW, ymin = 0f, ymax = SketchH;
            foreach (Handle h in _handles)
            {
                Vector2 reach = ReachOf(h);
                xmin = Mathf.Min(xmin, h.at.x - reach.x);
                xmax = Mathf.Max(xmax, h.at.x + reach.x);
                ymin = Mathf.Min(ymin, h.at.y - reach.y);
                ymax = Mathf.Max(ymax, h.at.y + reach.y);
            }
            float s = 0.3f;
            float dot = 14f;
            for (int pass = 0; pass < 2; pass++) // the dots' size depends on the scale, the margin on the dots
            {
                float pad = dot * 0.85f + 5f; // half an oval dot + its ring
                s = Mathf.Max(0.05f, Mathf.Min((r.width - 2f * pad) / (xmax - xmin), (r.height - 2f * pad) / (ymax - ymin)));
                dot = Mathf.Clamp(40f * s, 12f, 22f);
            }
            _scale = s;
            _dot = dot;
            _area.sizeDelta = new Vector2(SketchW * s, SketchH * s);
            _area.anchoredPosition = new Vector2(-(xmin + xmax) * 0.5f * s, (ymin + ymax) * 0.5f * s);
            foreach (Handle h in _handles)
                Size(h);
            Refresh();
        }

        /// <summary>How far this dot travels at a full drag (sketch pixels): horizontal = x (front) or z
        /// (profile), vertical = y - times the point's "reach" line.</summary>
        private static Vector2 ReachOf(Handle h)
        {
            return new Vector2(Reach * (h.side ? h.point.ReachZ : h.point.ReachX), Reach * h.point.ReachY);
        }

        private void LateUpdate()
        {
            // re-fit when the window is resized
            if (Vector2.SqrMagnitude(_areaHost.rect.size - _laidOut) > 0.25f)
                LayOut();
        }

        /// <summary>Moves every point to its current drag value (after undo, paste, reset...).</summary>
        public void Refresh()
        {
            foreach (Handle h in _handles)
                Place(h);
        }

        private void Place(Handle h)
        {
            // profile faces left: forward (+z) is to the left
            Vector2 v = new Vector2(h.side ? -Value(h, 2) : Value(h, 0), Value(h, 1));
            h.rect.anchoredPosition = Vector2.Scale(v, ReachOf(h)) * _scale;
            Paint(h);
        }

        private float Value(Handle h, int axis)
        {
            return _session != null ? _session.Input.Get(h.point.Name, axis) : 0f;
        }

        private void Paint(Handle h)
        {
            h.ring.enabled = Value(h, 0) != 0f || Value(h, 1) != 0f || Value(h, 2) != 0f;
            h.dot.rectTransform.localScale = Vector3.one * (h.hover || h.dragging ? 1.3f : 1f);
        }

        // ---------------------------------------------------------------- dragging

        private void BeginDrag(Handle h, PointerEventData e)
        {
            h.allowed = e.button == PointerEventData.InputButton.Left && _session != null && (OnBegin == null || OnBegin());
            if (h.allowed == false)
                return;
            h.dragging = true;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_area, e.position, null, out h.last);
        }

        private void Drag(Handle h, PointerEventData e)
        {
            if (h.allowed == false)
                return;
            Vector2 local;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_area, e.position, null, out local);
            Vector2 delta = local - h.last;
            h.last = local;
            Vector2 reach = ReachOf(h) * _scale;
            Vector2 scale = new Vector2(1f / Mathf.Max(1f, reach.x), 1f / Mathf.Max(1f, reach.y));
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                scale *= 0.25f;
            FaceInput input = _session.Input;
            float[] d = { Value(h, 0), Value(h, 1), Value(h, 2) };
            if (h.side)
                d[2] = Mathf.Clamp(d[2] - delta.x * scale.x, -1f, 1f); // left = forward
            else
                d[0] = Mathf.Clamp(d[0] + delta.x * scale.x, -1f, 1f);
            d[1] = Mathf.Clamp(d[1] + delta.y * scale.y, -1f, 1f);
            if (h.side)
                input.Set(h.point.Name, 2, d[2]);
            else
                input.Set(h.point.Name, 0, d[0]);
            input.Set(h.point.Name, 1, d[1]);
            if (h.point.Twin != null && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
            {
                float[] m = h.point.TwinSame ? d : FaceMix.MirrorDrag(d);
                for (int i = 0; i < 3; i++)
                    input.Set(h.point.Twin, i, m[i]);
            }
            Refresh();
            if (OnChanged != null)
                OnChanged();
        }

        private void EndDrag(Handle h)
        {
            if (h.allowed == false)
                return;
            h.dragging = false;
            h.allowed = false;
            Paint(h);
            if (OnEnd != null)
                OnEnd();
        }

        private void ResetPoint(Handle h)
        {
            if (_session == null || (_session.Input.Drags.ContainsKey(h.point.Name) == false && _session.Input.OtherDrags.ContainsKey(h.point.Name) == false) || (OnBegin != null && OnBegin() == false))
                return;
            _session.Input.ResetPoint(h.point.Name);
            Refresh();
            if (OnChanged != null)
                OnChanged();
            if (OnEnd != null)
                OnEnd();
        }

        private void BackgroundClick(PointerEventData e)
        {
            if (_session == null || e.button != PointerEventData.InputButton.Left)
                return;
            if (_pinBone != null)
            {
                Vector2 local;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_area, e.position, null, out local);
                Rect r = _area.rect;
                FacePins.Set(_pinBone, new Vector2((local.x - r.xMin) / r.width, 1f - (local.y - r.yMin) / r.height));
                _pinBone = null;
                _hint.text = Hint;
                Rebuild();
                return;
            }
            if (e.clickCount >= 2 && _session.Input.HasDrags && (OnBegin == null || OnBegin()))
            {
                _session.Input.ClearDrags();
                Refresh();
                if (OnChanged != null)
                    OnChanged();
                if (OnEnd != null)
                    OnEnd();
            }
        }

        /// <summary>The next click on the face places this extra bone's point.</summary>
        public void BeginPin(string bone)
        {
            _pinBone = bone;
            _hint.text = "Click on the face where " + bone + " should go";
        }

        public void Unpin(string bone)
        {
            FacePins.Remove(bone);
            Rebuild();
        }

        // ---------------------------------------------------------------- drawing

        private static Sprite _sketch;

        /// <summary>The line drawing (white lines on transparent, 1255 x 1043, embedded in the DLL), mipmapped
        /// so it stays smooth at the small sizes the window shows it.</summary>
        internal static Sprite SketchSprite
        {
            get
            {
                if (_sketch == null)
                {
                    Texture2D t = EmbeddedTexture("HSPE.Face.Sketch.png", true);
                    if (t == null)
                        t = Texture2D.whiteTexture;
                    _sketch = Sprite.Create(t, new Rect(0f, 0f, t.width, t.height), new Vector2(0.5f, 0.5f), 100f);
                    _sketch.name = "HSPE face sketch";
                }
                return _sketch;
            }
        }

        /// <summary>A PNG embedded in this assembly (null + log when missing).</summary>
        internal static Texture2D EmbeddedTexture(string name, bool mipmaps)
        {
            try
            {
                using (Stream s = typeof(FaceDiagram).Assembly.GetManifestResourceStream(name))
                {
                    if (s == null)
                    {
                        Log.Write("face: missing embedded image " + name);
                        return null;
                    }
                    byte[] bytes = new byte[s.Length];
                    int read = 0;
                    while (read < bytes.Length)
                    {
                        int n = s.Read(bytes, read, bytes.Length - read);
                        if (n <= 0)
                            break;
                        read += n;
                    }
                    Texture2D png = new Texture2D(2, 2, TextureFormat.ARGB32, false);
                    png.LoadImage(bytes);
                    Texture2D t = png;
                    if (mipmaps)
                    {
                        t = new Texture2D(png.width, png.height, TextureFormat.ARGB32, true);
                        t.SetPixels32(png.GetPixels32());
                        t.Apply(true, true);
                        Destroy(png);
                        t.filterMode = FilterMode.Trilinear;
                    }
                    else
                        t.filterMode = FilterMode.Bilinear;
                    t.wrapMode = TextureWrapMode.Clamp;
                    t.name = name;
                    t.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    return t;
                }
            }
            catch (System.Exception e)
            {
                Log.Write("face: can't load " + name + ": " + e.Message);
                return null;
            }
        }
    }

    /// <summary>Where extra bones were pinned on the diagram: UserData\HSPE\Face\face_pins.txt ("bone x y").</summary>
    internal static class FacePins
    {
        private static Dictionary<string, Vector2> _pins;

        private static string FilePath { get { return Path.Combine(Application.dataPath, "../UserData/HSPE/Face/face_pins.txt"); } }

        private static void Load()
        {
            if (_pins != null)
                return;
            _pins = new Dictionary<string, Vector2>();
            try
            {
                if (File.Exists(FilePath) == false)
                    return;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    string[] w = line.Trim().Split(' ');
                    float x, y;
                    if (w.Length == 3 && float.TryParse(w[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)
                        && float.TryParse(w[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y))
                        _pins[w[0]] = new Vector2(x, y);
                }
            }
            catch (System.Exception e)
            {
                Log.Write("face pins: " + e.Message);
            }
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, Vector2> p in _pins)
                    lines.Add(p.Key + " " + p.Value.x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " " + p.Value.y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                File.WriteAllLines(FilePath, lines.ToArray());
            }
            catch (System.Exception e)
            {
                Log.Write("face pins: " + e.Message);
            }
        }

        public static bool TryGet(string bone, out Vector2 at)
        {
            Load();
            return _pins.TryGetValue(bone, out at);
        }

        public static bool Has(string bone)
        {
            Vector2 at;
            return TryGet(bone, out at);
        }

        public static void Set(string bone, Vector2 at)
        {
            Load();
            _pins[bone] = new Vector2(Mathf.Clamp01(at.x), Mathf.Clamp01(at.y));
            Save();
        }

        public static void Remove(string bone)
        {
            Load();
            if (_pins.Remove(bone))
                Save();
        }
    }
}
