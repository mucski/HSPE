using System.Xml;
using UnityEngine;

namespace HSPE.Kit.Face
{
    /// <summary>
    /// The Face window's settings inside HSPE's own per-character data: a &lt;face&gt; child next to the module nodes,
    /// written only while the character has a non-neutral face (other scenes stay byte-identical). Everything that
    /// saves HSPE through PoseController.SaveXml / LoadXml carries it: scenes, HSSceneStates, VNGE. Joan's HSPE and
    /// the modules read their own nodes by name and ignore it.
    /// </summary>
    internal static class FaceState
    {
        /// <summary>
        /// The face data version ("v" on &lt;face&gt;): 1 = no base saved (offsets on the rest pose); 2 and 3 = a base is
        /// saved with the face (3: captured only from window edits). A base is read from v2 and newer; v1 faces keep
        /// the rest pose. What the drags mean is separate and never follows from "v": the input's "dragVersion"
        /// (FaceInputData.Read), missing = the 2.18 moves. A 2.18 face saved again has v 3 and still no dragVersion.
        /// </summary>
        internal const int DataVersion = 3;

        public static void Save(PoseController pc, XmlTextWriter w)
        {
            FaceSession s = FaceSessions.Get(pc, false);
            // a neutral face with a captured base still saves the base: a Face track that passes this neutral moment
            // must play the same after a reload
            if (s == null || (s.Input.IsNeutral && s.Applier.HasBase == false))
                return;
            w.WriteStartElement("face");
            w.WriteAttributeString("v", DataVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            FaceTimeline.WriteInput(w, s.Input);
            s.Applier.WriteBase(w, pc.transform); // the base the window captured from HSPE edits
            w.WriteEndElement();
        }

        /// <summary>The "v" of a saved &lt;face&gt; node (missing = 1).</summary>
        internal static int VersionOf(XmlNode face)
        {
            XmlAttribute v = face.Attributes != null ? face.Attributes["v"] : null;
            int n;
            return v != null && int.TryParse(v.Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out n) && n > 0 ? n : 1;
        }

        /// <summary>
        /// After HSPE's modules loaded (they reset and restored every shape / bone): take the saved face as the
        /// window's state, or - when the data has none - forget the old one (its values are already gone).
        /// </summary>
        public static void Load(PoseController pc, XmlNode node)
        {
            FaceSessions.Prune(); // a scene load is when characters disappear
            XmlNode face = null;
            foreach (XmlNode child in node.ChildNodes)
                if (child.Name == "face")
                {
                    face = child;
                    break;
                }
            if (face == null)
            {
                FaceSession old = FaceSessions.Get(pc, false);
                if (old != null)
                    old.Forget();
                return;
            }
            FaceSession s = FaceSessions.Get(pc, true);
            if (s == null)
                return;
            s.Forget();
            s.Input.CopyFrom(FaceTimeline.ReadInput(face));
            if (VersionOf(face) >= 2)
                s.Applier.ReadBase(face, pc.transform); // v1 (2.18): no base - offsets on the rest pose, as it saved them
            s.Apply(); // not a window edit: never captures; writes the same values HSPE just loaded and owns them again
            s.Version++;
        }

        /// <summary>
        /// For state loaders (HSSceneStates, by reflection) whose state has no HSPE data at all: hand the Face
        /// window's face back to the game so the state's own Studio expression shows (only the face; other HSPE
        /// edits stay). Returns true when there was a face to release.
        /// </summary>
        public static bool ReleaseFor(Component character)
        {
            PoseController pc = character != null ? character.GetComponent<PoseController>() : null;
            FaceSession s = FaceSessions.Get(pc, false);
            if (s == null || (s.Input.IsNeutral && s.Applier.Owns == false))
                return false;
            s.Reset();
            s.Version++;
            return true;
        }
    }
}
