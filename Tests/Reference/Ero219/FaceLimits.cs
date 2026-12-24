using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HSPE.Reference.Ero219
{
    /// <summary>
    /// 2.19.0: face_limits.csv - how far each drag point moves its bones / blend shapes, as a sheet that opens in Excel.
    /// The default ships in Plugins\HSPE (updates replace it); the user's copy is UserData\HSPE\Face\face_limits.csv,
    /// made from the default on first use in the PC's number format (FaceSessions.Reload reads the default first, then
    /// the user's copy over it: a point the user's sheet lists takes all its lines from there, points it doesn't list -
    /// e.g. new ones from an update - keep the default's). One row per bone axis or shape a drag direction changes:
    ///   Point, Drag, Changes, Min, Max, Unit, Notes
    ///   BrowL, right-left, *_J_Mayu_L turn z, 10, -10, degrees, ...
    /// Min = the value at a full drag to HER right / down / back, Max = to her left / up / forward (on the front view
    /// her left is the viewer's right). Rows with no Point add to the row above; corner rows "(left, forward, up)" set shapes per corner of the
    /// drag box (PoseShape, blended in between).
    /// "Changes" is "&lt;bone&gt; move x|y|z", "&lt;bone&gt; turn x|y|z", "&lt;part&gt; shape &lt;key&gt;" (every mesh of
    /// the part), "&lt;part&gt; shape &lt;key&gt; on &lt;mesh&gt;" (one mesh, e.g. the tongue) or "&lt;part&gt; exact &lt;mesh&gt;
    /// &lt;name&gt;". A point listed in the sheet takes ALL its lines from the sheet; face_recipes.txt only places the dots
    /// (its x / y / z lines are a fallback for points no sheet lists). Comma, semicolon (decimal commas) or tab
    /// separated, decimal point or comma; '#' rows and Excel's "sep=" row are skipped.
    /// </summary>
    internal static class FaceLimits
    {
        internal const string FileName = "face_limits.csv";

        private static readonly string[] AxisNames = { "right-left", "down-up", "back-forward" };
        private static readonly string[] Components = { "x", "y", "z" };

        /// <summary>Reads the sheet into the recipes' points; problems go to r.Errors ("face_limits.csv line n: ...").</summary>
        public static void Apply(FaceRecipes r, string text)
        {
            Apply(r, text, FileName);
        }

        /// <summary>As Apply; <paramref name="source"/> names the file in errors (default or the user's copy).</summary>
        public static void Apply(FaceRecipes r, string text, string source)
        {
            if (string.IsNullOrEmpty(text))
                return;
            if (text[0] == '﻿')
                text = text.Substring(1);
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            char sep = ',';
            int[] col = null; // point, drag, changes, min, max
            HashSet<FacePoint> started = new HashSet<FacePoint>();
            string lastPoint = null, lastDrag = "";
            for (int n = 0; n < lines.Length; n++)
            {
                string line = lines[n];
                if (line.Trim().Length == 0)
                    continue;
                string where = source + " line " + (n + 1) + ": ";
                if (col == null)
                {
                    string t = line.TrimStart();
                    if (t.StartsWith("#", StringComparison.Ordinal) || t.StartsWith("\"#", StringComparison.Ordinal) || t.StartsWith("sep=", StringComparison.OrdinalIgnoreCase))
                        continue;
                    sep = Separator(line);
                    col = Header(Split(line, sep));
                    if (col == null)
                    {
                        r.Errors.Add(where + "the first row must name the columns (Point, Drag, Changes, Min, Max)");
                        return;
                    }
                    continue;
                }
                List<string> cells = Split(line, sep);
                string pointName = Cell(cells, col[0]);
                string drag = Cell(cells, col[1]);
                string changes = Cell(cells, col[2]);
                if (pointName.StartsWith("#", StringComparison.Ordinal) || (pointName.Length == 0 && drag.Length == 0 && changes.Length == 0))
                    continue;
                if (pointName.Length == 0)
                {
                    // 2.19.0: a row with no point adds to the row above (same point; same drag when it names none)
                    if (changes.Length == 0 || lastPoint == null)
                        continue;
                    pointName = lastPoint;
                    if (drag.Length == 0)
                        drag = lastDrag;
                }
                lastPoint = pointName;
                lastDrag = drag;
                FacePoint p = r.Points.Find(x => x.Name == pointName);
                if (p == null)
                {
                    r.Errors.Add(where + "no drag point \"" + pointName + "\" in face_recipes.txt (renamed or removed by an update?)");
                    continue;
                }
                float min, max;
                if (TryNumber(Cell(cells, col[3]), sep, out min) == false || TryNumber(Cell(cells, col[4]), sep, out max) == false)
                {
                    r.Errors.Add(where + "Min / Max must be numbers");
                    continue;
                }
                string[] w = changes.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (started.Add(p))
                {
                    p.Lines.Clear();
                    p.Shapes.Clear();
                    p.Poses.Clear();
                    p.FromLimits = true;
                }
                // 2.19.0: "(left, forward, up)" = one corner of the drag box: Changes = the shape, Max (or Min) = its weight
                if (drag.StartsWith("(", StringComparison.Ordinal))
                {
                    int node = PoseNode(drag);
                    if (node < 0)
                        r.Errors.Add(where + "can't read the corner \"" + drag + "\" (use left / right / up / down / forward / back)");
                    else if (AddPose(p, node, w, Cell(cells, col[4]).Length != 0 ? max : min) == false)
                        r.Errors.Add(where + "can't read Changes \"" + changes + "\"");
                    continue;
                }
                int axis = DragAxis(drag);
                if (axis < 0)
                {
                    r.Errors.Add(where + "Drag must be right-left, down-up or back-forward (\"" + drag + "\")");
                    continue;
                }
                if (AddRow(p, axis, w, min, max) == false)
                    r.Errors.Add(where + "can't read Changes \"" + changes + "\"");
            }
            foreach (FacePoint p in started)
                AxesFromLines(p);
        }

        private static bool AddRow(FacePoint p, int axis, string[] w, float min, float max)
        {
            // <bone> move|turn x|y|z
            if (w.Length == 3 && (w[1] == "move" || w[1] == "turn"))
            {
                int c = Array.IndexOf(Components, w[2].ToLowerInvariant());
                if (c < 0)
                    return false;
                string bone = w[0] == p.Bone ? null : w[0];
                bool rot = w[1] == "turn";
                AxisLine line = p.Lines.Find(l => l.Axis == axis && l.Bone == bone && l.Rotation == rot);
                if (line == null)
                    p.Lines.Add(line = new AxisLine { Axis = axis, Bone = bone, Rotation = rot });
                Set(ref line.Neg, c, min);
                Set(ref line.Pos, c, max);
                return true;
            }
            // <part> shape <key> [on <mesh>] / <part> exact <mesh> <name>
            FacePart part;
            if (w.Length < 3 || FaceRecipes.TryPartName(w[0], out part) == false)
                return false;
            ShapeLine template;
            if (w[1] == "shape" && w.Length == 3)
                template = new ShapeLine { Part = part, Name = w[2] };
            else if (w[1] == "shape" && w.Length == 5 && w[3] == "on")
                template = new ShapeLine { Part = part, Name = w[2], Only = w[4] };
            else if (w[1] == "exact" && w.Length == 4)
                template = new ShapeLine { Part = part, Mesh = w[2], Name = w[3] };
            else
                return false;
            if (min != 0f)
                p.Shapes.Add(new PointShape { Axis = axis, Sign = -1, Line = new ShapeLine { Part = part, Mesh = template.Mesh, Name = template.Name, Only = template.Only, Weight = min } });
            if (max != 0f)
                p.Shapes.Add(new PointShape { Axis = axis, Sign = 1, Line = new ShapeLine { Part = part, Mesh = template.Mesh, Name = template.Name, Only = template.Only, Weight = max } });
            return true;
        }

        /// <summary>"(left, forward, up)" -> its node in PoseShape.At (left / right are HERS), -1 when unreadable.</summary>
        internal static int PoseNode(string drag)
        {
            int x = 0, y = 0, z = 0, words = 0;
            foreach (string t in drag.ToLowerInvariant().Split(new[] { '(', ')', ',', ' ', ';', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                switch (t)
                {
                    case "left": x = 1; break;
                    case "right": x = -1; break;
                    case "up": y = 1; break;
                    case "down": y = -1; break;
                    case "forward": case "front": case "out": z = 1; break;
                    case "back": case "backward": case "in": z = -1; break;
                    default: return -1;
                }
                words++;
            }
            return words == 0 ? -1 : PoseShape.Node(x, y, z);
        }

        private static string PoseName(int node)
        {
            int x = node / 9 - 1, y = node / 3 % 3 - 1, z = node % 3 - 1;
            List<string> w = new List<string>();
            if (x != 0) w.Add(x > 0 ? "left" : "right");
            if (z != 0) w.Add(z > 0 ? "forward" : "back");
            if (y != 0) w.Add(y > 0 ? "up" : "down");
            return "(" + string.Join(", ", w.ToArray()) + ")";
        }

        /// <summary>A corner row: "<key>" (a mouth / eyes key on every mesh of its part), "<part> shape <key> [on
        /// <mesh>]" or "<part> exact <mesh> <name>".</summary>
        private static bool AddPose(FacePoint p, int node, string[] w, float weight)
        {
            ShapeLine line;
            FacePart part;
            if (w.Length == 1)
                line = new ShapeLine { Part = w[0].StartsWith("e", StringComparison.Ordinal) ? FacePart.Eyes : FacePart.Mouth, Name = w[0] };
            else if (w.Length >= 3 && FaceRecipes.TryPartName(w[0], out part) && w[1] == "shape" && (w.Length == 3 || (w.Length == 5 && w[3] == "on")))
                line = new ShapeLine { Part = part, Name = w[2], Only = w.Length == 5 ? w[4] : null };
            else if (w.Length == 4 && FaceRecipes.TryPartName(w[0], out part) && w[1] == "exact")
                line = new ShapeLine { Part = part, Mesh = w[2], Name = w[3] };
            else
                return false;
            PoseShape s = p.Poses.Find(x => x.Line.Key == line.Key);
            if (s == null)
                p.Poses.Add(s = new PoseShape { Line = line });
            s.At[node] = weight;
            return true;
        }

        private static void Set(ref V3 v, int c, float value)
        {
            if (c == 0) v.X = value; else if (c == 1) v.Y = value; else v.Z = value;
        }

        private static float Get(V3 v, int c) { return c == 0 ? v.X : c == 1 ? v.Y : v.Z; }

        /// <summary>X / Y / Z (FaceApi.FullDrag) from the sheet's lines: each axis's first line, at a full positive drag.</summary>
        private static void AxesFromLines(FacePoint p)
        {
            p.X = p.Y = p.Z = null;
            foreach (AxisLine l in p.Lines)
            {
                BoneLine b = new BoneLine { Bone = l.Bone ?? p.Bone, Rotation = l.Rotation, Value = l.Pos };
                if (l.Axis == 0 && p.X == null) p.X = b;
                else if (l.Axis == 1 && p.Y == null) p.Y = b;
                else if (l.Axis == 2 && p.Z == null) p.Z = b;
            }
        }

        // ---------------------------------------------------------------- writing (the shipped sheet, "write limits")

        /// <summary>The sheet for these points (what they do now).</summary>
        public static string Write(FaceRecipes r)
        {
            StringBuilder sb = new StringBuilder();
            // (no commas in the notes: Excel would split them into cells)
            foreach (string note in HeaderNotes)
                sb.Append(note).Append('\n');
            sb.Append("Point,Drag,Changes,Min,Max,Unit,Notes\n");
            foreach (FacePoint p in r.Points)
            {
                if (p.Lines.Count == 0)
                    p.LinesFromAxes();
                for (int axis = 0; axis < 3; axis++)
                {
                    foreach (AxisLine l in p.Lines)
                    {
                        if (l.Axis != axis)
                            continue;
                        string bone = l.Bone ?? p.Bone;
                        for (int c = 0; c < 3; c++)
                        {
                            float neg = Get(l.Neg, c), pos = Get(l.Pos, c);
                            if (neg == 0f && pos == 0f)
                                continue;
                            Row(sb, p.Name, AxisNames[axis], bone + (l.Rotation ? " turn " : " move ") + Components[c], neg, pos, l.Rotation ? "degrees" : "units", Note(p.Name));
                        }
                    }
                    // shapes: one row per key, Min from the "-" line, Max from the "+" line
                    List<string> done = new List<string>();
                    foreach (PointShape s in p.Shapes)
                    {
                        if (s.Axis != axis || done.Contains(s.Line.Key))
                            continue;
                        done.Add(s.Line.Key);
                        float neg = 0f, pos = 0f;
                        foreach (PointShape t in p.Shapes)
                            if (t.Axis == axis && t.Line.Key == s.Line.Key)
                            {
                                if (t.Sign < 0) neg += t.Line.Weight; else pos += t.Line.Weight;
                            }
                        string part = FaceRecipes.PartName(s.Line.Part);
                        string what = s.Line.Mesh != null ? part + " exact " + s.Line.Mesh + " " + s.Line.Name
                            : part + " shape " + s.Line.Name + (s.Line.Only != null ? " on " + s.Line.Only : "");
                        Row(sb, p.Name, AxisNames[axis], what, neg, pos, "weight", Note(p.Name));
                    }
                }
                // corners: in the order the sheet lists them (her left first; forward, middle, back; up, middle, down)
                foreach (int x in new[] { 1, 0, -1 })
                    foreach (int z in new[] { 1, 0, -1 })
                        foreach (int y in new[] { 1, 0, -1 })
                        {
                            int node = PoseShape.Node(x, y, z);
                            foreach (PoseShape ps in p.Poses)
                                if (ps.At[node] != 0f)
                                    Row(sb, p.Name, PoseName(node), PoseChanges(ps.Line), 0f, ps.At[node], "weight", Note(p.Name), true);
                        }
            }
            return sb.ToString();
        }

        private static string Note(string point)
        {
            switch (point)
            {
                case "BrowL": case "BrowR": return "eyebrow";
                case "LidL": case "LidR": return "upper eyelid";
                case "EyeL": case "EyeR": return "eyeball direction (adds to Studio's eye look)";
                case "LidLowL": case "LidLowR": return "lower eyelid";
                case "CheekL": case "CheekR": return "upper cheek";
                case "CheekLowL": case "CheekLowR": return "lower cheek";
                case "LipUp": return "upper lip";
                case "CornerL": case "CornerR": return "mouth corner";
                case "Tongue": return "tongue (female: sitadasi a / d / e - male: tehepero)";
                case "LipLow": return "lower lip";
                case "MouthShift": return "whole mouth";
                case "Jaw": return "lower jaw";
                case "Chin": return "chin";
                default: return "";
            }
        }

        private static void Row(StringBuilder sb, string point, string drag, string changes, float min, float max, string unit, string note, bool corner = false)
        {
            sb.Append(point).Append(',').Append(drag.IndexOf(',') >= 0 ? "\"" + drag + "\"" : drag).Append(',').Append(changes).Append(',')
              .Append(corner ? "" : Num(min)).Append(',').Append(Num(max)).Append(',').Append(unit).Append(',').Append(note).Append('\n');
        }

        private static string PoseChanges(ShapeLine l)
        {
            string part = FaceRecipes.PartName(l.Part);
            return l.Mesh != null ? part + " exact " + l.Mesh + " " + l.Name : part + " shape " + l.Name + (l.Only != null ? " on " + l.Only : "");
        }

        /// <summary>The notes at the top of the sheet.</summary>
        internal static readonly string[] HeaderNotes =
        {
            "# HSPE Face window - drag point limits. Change Min and Max - save as CSV - then in the Face window: More (...) > Reload recipes + limits.",
            "# Left and right are HERS (the character's). On the front view her left is on your right. The profile view faces her right.",
            "# Min = the value at a full drag to her right / down / back.   Max = at a full drag to her left / up / forward.   0 = nothing that way.",
            "# Front view drags: right-left and down-up. Profile view drags: back-forward (dragging the profile dot right = back) and down-up.",
            "# move = bone position (the same numbers as HSPE's Bones page).   turn = degrees.   shape = blend shape weight 0-100.",
            "# A row with no Point adds another bone (or shape) to the row above.",
            "# Corner rows - Drag in brackets like (left forward up): the shapes with the dot fully that way (weight in Max). Shapes a corner",
            "#   doesn't list go back to 0 there; the middle is 0; in between the shapes blend. Changes = the shape: e.g. mouth shape k53_fera_a on tongue.",
            "# 'on tongue' = only the tongue mesh (lips and teeth stay put). Without it the shape moves every mouth mesh that has it.",
            "# This sheet is the only place the moves are set (face_recipes.txt only places the dots). Your copy is UserData\\HSPE\\Face\\face_limits.csv -",
            "#   updates bring a new default in Plugins\\HSPE - points your copy doesn't list (new ones) come from there. Delete your copy to start over.",
        };

        private static string Num(float f)
        {
            return f.ToString("0.#####", CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- CSV

        private static char Separator(string header)
        {
            int commas = 0, semis = 0, tabs = 0;
            foreach (char c in header)
            {
                if (c == ',') commas++;
                else if (c == ';') semis++;
                else if (c == '\t') tabs++;
            }
            if (tabs > commas && tabs > semis) return '\t';
            return semis > commas ? ';' : ',';
        }

        private static int[] Header(List<string> cells)
        {
            string[] names = { "point", "drag", "changes", "min", "max" };
            int[] col = new int[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                col[i] = cells.FindIndex(c => c.Trim().ToLowerInvariant() == names[i]);
                if (col[i] < 0)
                    return null;
            }
            return col;
        }

        private static string Cell(List<string> cells, int i)
        {
            return i < cells.Count ? cells[i].Trim() : "";
        }

        /// <summary>One CSV row (quoted cells, "" inside quotes).</summary>
        private static List<string> Split(string line, char sep)
        {
            List<string> cells = new List<string>();
            StringBuilder cur = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                        else quoted = false;
                    }
                    else
                        cur.Append(c);
                }
                else if (c == '"')
                    quoted = true;
                else if (c == sep)
                {
                    cells.Add(cur.ToString());
                    cur.Length = 0;
                }
                else
                    cur.Append(c);
            }
            cells.Add(cur.ToString());
            return cells;
        }

        private static bool TryNumber(string s, char sep, out float f)
        {
            if (s.Length == 0) { f = 0f; return true; }
            if (sep != ',')
                s = s.Replace(',', '.'); // semicolon / tab sheets come from decimal-comma Excel
            return FaceRecipes.TryFloat(s, out f); // also takes a quoted "0,5" in a comma sheet
        }

        // ---------------------------------------------------------------- the user's copy in their number format

        /// <summary>
        /// 2.19.0: the sheet as Excel on this PC expects it. Where the decimal mark is a comma (German, French, Russian
        /// ...) Excel splits CSV columns at ';' and reads "0.004" as text or a date, so the copy gets ';' columns and
        /// decimal commas. Elsewhere the text comes back unchanged. Notes and every other cell stay as they are.
        /// </summary>
        internal static string ForLocale(string text, CultureInfo culture)
        {
            if (string.IsNullOrEmpty(text) || culture == null || culture.NumberFormat.NumberDecimalSeparator != ",")
                return text;
            if (text[0] == '\uFEFF')
                text = text.Substring(1);
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            char from = ',';
            foreach (string l in lines)
            {
                string t = l.TrimStart();
                if (t.Length != 0 && t.StartsWith("#", StringComparison.Ordinal) == false && t.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) == false)
                {
                    from = Separator(l);
                    break;
                }
            }
            if (from != ',')
                return text; // already a semicolon / tab sheet
            StringBuilder sb = new StringBuilder(text.Length + 64);
            for (int n = 0; n < lines.Length; n++)
            {
                if (n == lines.Length - 1 && lines[n].Length == 0)
                    break;
                List<string> cells = Split(lines[n], from);
                // a note: it must stay the row's first character, so its own ';' become ',' (no quotes)
                if (cells.Count != 0 && cells[0].TrimStart().StartsWith("#", StringComparison.Ordinal))
                    cells[0] = cells[0].Replace(';', ',');
                for (int i = 0; i < cells.Count; i++)
                {
                    if (i != 0)
                        sb.Append(';');
                    string c = cells[i];
                    if (IsPlainNumber(c))
                        c = c.Replace('.', ',');
                    if ((c.IndexOf(';') >= 0 || c.IndexOf('"') >= 0) && (i != 0 || c.TrimStart().StartsWith("#", StringComparison.Ordinal) == false))
                        c = "\"" + c.Replace("\"", "\"\"") + "\"";
                    sb.Append(c);
                }
                sb.Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>"-0.004", "10", ".5" - digits with an optional sign and one decimal point.</summary>
        private static bool IsPlainNumber(string s)
        {
            s = s.Trim();
            int digits = 0, dots = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '0' && c <= '9') digits++;
                else if (c == '.') dots++;
                else if ((c == '-' || c == '+') && i == 0) { }
                else return false;
            }
            return digits > 0 && dots <= 1;
        }

        private static int DragAxis(string s)
        {
            s = s.ToLowerInvariant();
            if (s == "x" || s.Contains("left") || s.Contains("right")) return 0;
            if (s == "y" || s.Contains("up") || s.Contains("down")) return 1;
            if (s == "z" || s.Contains("forward") || s.Contains("back")) return 2;
            return -1;
        }
    }
}
