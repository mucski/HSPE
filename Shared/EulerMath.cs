using System;

namespace Timeline.Graphs
{
    /// <summary>
    /// Euler-angle helpers for per-axis rotation tracks, on float[3] arrays of degrees (x, y, z) in Unity's convention
    /// (Quaternion.Euler: z, then x, then y). Every rotation has two Euler forms - (x, y, z) and (180 - x, y + 180, z + 180) -
    /// each repeatable every 360 degrees per axis; Unity reads back whichever it likes, so values read from an object are
    /// brought to the form nearest the track's own values before use.
    /// </summary>
    internal static class EulerMath
    {
        private static readonly float[] _a = new float[3], _b = new float[3];

        /// <summary>In place: the other Euler form of the same rotation.</summary>
        public static void Flip(float[] e)
        {
            e[0] = 180f - e[0];
            e[1] = e[1] + 180f;
            e[2] = e[2] + 180f;
        }

        /// <summary>
        /// In place: replaces candidate by the equivalent (as-is or flipped, each axis shifted by whole turns toward
        /// reference) closest to reference over the axes where mask is true (null = all axes).
        /// </summary>
        public static void NearestEquivalent(float[] reference, float[] candidate, bool[] mask)
        {
            Array.Copy(candidate, _a, 3);
            Array.Copy(candidate, _b, 3);
            Flip(_b);
            float costA = 0f, costB = 0f;
            for (int i = 0; i < 3; i++)
            {
                _a[i] = Unwrap(reference[i], _a[i]);
                _b[i] = Unwrap(reference[i], _b[i]);
                if (mask == null || mask[i])
                {
                    costA += Math.Abs(_a[i] - reference[i]);
                    costB += Math.Abs(_b[i] - reference[i]);
                }
            }
            Array.Copy(costB < costA - 1e-4f ? _b : _a, candidate, 3);
        }

        private static readonly float[] _c = new float[3];

        /// <summary>
        /// In place: the Euler form of a value read back from a target, for rebuilding an axis cache. After the cache's own
        /// writes (written = true) the form nearest the last write wins - that is the moment the read value belongs to.
        /// Before any write, the form whose tracked axes match the tracks at the cursor (within tolerance degrees) is used,
        /// e.g. after a gizmo edit made at the cursor; otherwise the read value is kept as is (a value stored by Timeline
        /// itself, at another time, as after a scene load).
        /// </summary>
        public static void ChooseRebuildForm(float[] current, bool written, float[] lastWritten, float[] trackRef, bool[] trackMask, float tolerance)
        {
            if (written)
            {
                NearestEquivalent(lastWritten, current, null);
                return;
            }
            bool any = false;
            for (int i = 0; i < 3; i++)
                any |= trackMask[i];
            if (any == false)
                return;
            Array.Copy(current, _c, 3);
            NearestEquivalent(trackRef, _c, trackMask);
            for (int i = 0; i < 3; i++)
                if (trackMask[i] && Math.Abs(_c[i] - trackRef[i]) > tolerance)
                    return;
            Array.Copy(_c, current, 3);
        }

        /// <summary>True when chosen is the other Euler form of original (Y half a turn apart), not just whole turns away.</summary>
        public static bool IsFlipped(float[] original, float[] chosen)
        {
            float d = (chosen[1] - original[1]) % 360f;
            if (d < 0f) d += 360f;
            return Math.Abs(d - 180f) < 90f;
        }

        /// <summary>True when both triplets turn an object the same way (within the tolerance, in degrees).</summary>
        public static bool SameRotation(float[] a, float[] b, float toleranceDegrees)
        {
            double ax, ay, az, aw, bx, by, bz, bw;
            ToQuaternion(a, out ax, out ay, out az, out aw);
            ToQuaternion(b, out bx, out by, out bz, out bw);
            double dot = Math.Abs(ax * bx + ay * by + az * bz + aw * bw);
            if (dot > 1.0) dot = 1.0;
            double angle = 2.0 * Math.Acos(dot) * 180.0 / Math.PI;
            return angle <= toleranceDegrees;
        }

        /// <summary>The angle in degrees between the rotations two Euler triplets describe.</summary>
        public static float AngleBetween(float[] a, float[] b)
        {
            double ax, ay, az, aw, bx, by, bz, bw;
            ToQuaternion(a, out ax, out ay, out az, out aw);
            ToQuaternion(b, out bx, out by, out bz, out bw);
            double dot = Math.Abs(ax * bx + ay * by + az * bz + aw * bw);
            if (dot > 1.0) dot = 1.0;
            return (float)(2.0 * Math.Acos(dot) * 180.0 / Math.PI);
        }

        /// <summary>The equivalent of an angle nearest to the previous one (whole turns added or removed).</summary>
        private static float Unwrap(float previousDegrees, float degrees)
        {
            return degrees + 360f * (float)Math.Round((previousDegrees - degrees) / 360f);
        }

        /// <summary>In place: each key from the second on becomes the equivalent nearest the key before it.</summary>
        public static void MakeContinuous(float[][] keys)
        {
            for (int i = 1; i < keys.Length; i++)
                NearestEquivalent(keys[i - 1], keys[i], null);
        }

        // Unity's Quaternion.Euler: q = qY * qX * qZ
        private static void ToQuaternion(float[] e, out double x, out double y, out double z, out double w)
        {
            double hx = e[0] * Math.PI / 360.0, hy = e[1] * Math.PI / 360.0, hz = e[2] * Math.PI / 360.0;
            double sx = Math.Sin(hx), cx = Math.Cos(hx), sy = Math.Sin(hy), cy = Math.Cos(hy), sz = Math.Sin(hz), cz = Math.Cos(hz);
            // qY * qX
            double yxX = cy * sx, yxY = sy * cx, yxZ = -sy * sx, yxW = cy * cx;
            // (qY * qX) * qZ, qZ = (0, 0, sz, cz)
            x = yxX * cz + yxY * sz;
            y = yxY * cz - yxX * sz;
            z = yxZ * cz + yxW * sz;
            w = yxW * cz - yxZ * sz;
        }
    }
}
