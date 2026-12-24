using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml;

namespace HSPE.Kit.Face
{
    /// <summary>
    /// A face input as XML attributes (scenes, face presets, Face track keys, HSSceneStates all use these) and the
    /// blend of two Face track keys. Unity-free, unit-tested.
    /// </summary>
    internal static class FaceInputData
    {
        /// <summary>
        /// The blended drags of two keys into <paramref name="o"/> (FaceTimeline.Interpolate). Keys whose drags mean
        /// different things (dragVersion) each keep their meaning and cross-fade: the nearer key's meaning goes to
        /// Drags, the other's to OtherDrags.
        /// </summary>
        internal static void Blend(FaceInput o, FaceInput l, FaceInput r, float factor)
        {
            int lv = Effective(l), rv = Effective(r);
            if (lv < 0)
                lv = rv < 0 ? l.DragVersion : rv;
            if (rv < 0)
                rv = Effective(l) < 0 ? r.DragVersion : lv;
            Zero(o.Drags);
            Zero(o.OtherDrags);
            o.DragVersion = lv == rv ? lv : factor < 0.5f ? lv : rv;
            BlendDrags(o, l, 1f - factor);
            BlendDrags(o, r, factor);
        }

        /// <summary>A key's drag meaning; -1 for a key without drags (it takes the other key's).</summary>
        private static int Effective(FaceInput k)
        {
            return FaceInput.NoDrags(k.Drags) && FaceInput.NoDrags(k.OtherDrags) ? -1 : k.DragVersion;
        }

        /// <summary>A key's drags, weighted, into the dictionary of <paramref name="o"/> with the same meaning.</summary>
        private static void BlendDrags(FaceInput o, FaceInput from, float w)
        {
            bool same = from.DragVersion == o.DragVersion;
            BlendDrags(same ? o.Drags : o.OtherDrags, from.Drags, w);
            BlendDrags(same ? o.OtherDrags : o.Drags, from.OtherDrags, w);
        }

        private static void Zero(Dictionary<string, float[]> drags)
        {
            foreach (KeyValuePair<string, float[]> d in drags)
                for (int i = 0; i < d.Value.Length; i++)
                    d.Value[i] = 0f;
        }

        private static void BlendDrags(Dictionary<string, float[]> into, Dictionary<string, float[]> from, float w)
        {
            if (w == 0f)
                return;
            foreach (KeyValuePair<string, float[]> d in from)
            {
                float[] v;
                if (into.TryGetValue(d.Key, out v) == false || v == null || v.Length < 3)
                    into[d.Key] = v = FaceInput.Full(v);
                for (int i = 0; i < 3; i++)
                    v[i] += FaceInput.Axis(d.Value, i) * w;
            }
        }

        // ---------------------------------------------------------------- xml (attributes only, like HSPE's other tracks)

        internal static void Write(XmlTextWriter w, FaceInput v)
        {
            w.WriteAttributeString("angle", v.Angle.ToString("R", CultureInfo.InvariantCulture));
            w.WriteAttributeString("radius", v.Radius.ToString("R", CultureInfo.InvariantCulture));
            if (v.Vowel != null)
                w.WriteAttributeString("vowel", v.Vowel);
            w.WriteAttributeString("eyeOpen", v.EyeOpen.ToString("R", CultureInfo.InvariantCulture));
            w.WriteAttributeString("mouthOpen", v.MouthOpen.ToString("R", CultureInfo.InvariantCulture));
            // what the drags mean: no mark = HSPE 2.18's points. 2.18 itself ignores the mark and otherDrags: it shows
            // the drags it knows with its own moves
            if (v.DragVersion != FaceInput.Legacy)
                w.WriteAttributeString("dragVersion", v.DragVersion.ToString(CultureInfo.InvariantCulture));
            string drags = Drags(v.Drags);
            if (drags.Length != 0)
                w.WriteAttributeString("drags", drags);
            drags = Drags(v.OtherDrags);
            if (drags.Length != 0)
                w.WriteAttributeString("otherDrags", drags);
        }

        private static string Drags(Dictionary<string, float[]> drags)
        {
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, float[]> d in drags)
            {
                if (d.Value == null || FaceInput.IsZero(d.Value))
                    continue;
                if (sb.Length != 0)
                    sb.Append(';');
                sb.Append(d.Key).Append('=').Append(FaceInput.Axis(d.Value, 0).ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(FaceInput.Axis(d.Value, 1).ToString("R", CultureInfo.InvariantCulture));
                // a third value only when the point moved forward / back: 2.18 reads exactly two values and skips a
                // point that has three
                if (FaceInput.Axis(d.Value, 2) != 0f)
                    sb.Append(',').Append(FaceInput.Axis(d.Value, 2).ToString("R", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        internal static FaceInput Read(XmlNode node)
        {
            FaceInput v = new FaceInput
            {
                Angle = F(node, "angle", 0f),
                Radius = F(node, "radius", 0f),
                EyeOpen = F(node, "eyeOpen", 1f),
                MouthOpen = F(node, "mouthOpen", 0f),
            };
            XmlAttribute vowel = node.Attributes["vowel"];
            v.Vowel = vowel != null && vowel.Value.Length != 0 ? vowel.Value : null;
            XmlAttribute version = node.Attributes["dragVersion"];
            int n;
            v.DragVersion = version != null && int.TryParse(version.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= FaceInput.Current
                ? FaceInput.Current // a newer mark than this build knows: the closest it has
                : FaceInput.Legacy; // no mark: saved by HSPE 2.18 or older
            ReadDrags(node.Attributes["drags"], v.Drags);
            ReadDrags(node.Attributes["otherDrags"], v.OtherDrags);
            return v;
        }

        private static void ReadDrags(XmlAttribute drags, Dictionary<string, float[]> into)
        {
            if (drags != null)
                foreach (string item in drags.Value.Split(';'))
                {
                    int eq = item.LastIndexOf('=');
                    if (eq <= 0)
                        continue;
                    string[] xy = item.Substring(eq + 1).Split(',');
                    float x, y, z = 0f;
                    if ((xy.Length == 2 || xy.Length == 3) && float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) && float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)
                        && (xy.Length == 2 || float.TryParse(xy[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z)))
                        into[item.Substring(0, eq)] = new[] { x, y, z };
                }
        }

        private static float F(XmlNode node, string name, float fallback)
        {
            XmlAttribute a = node.Attributes[name];
            float f;
            return a != null && float.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : fallback;
        }
    }
}
