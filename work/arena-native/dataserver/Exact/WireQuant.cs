// Wire quantization intervals: turn any decoded replay value back into the set of server values that encode to it.
//
// Retail serializer semantics (Net/EntityCodec.cs WireExact, proven by the bit-identical round trip of 460,883 v410 entries):
//   ranged Float / Vector2 component with Min != Max:  q = (int)(v * 10^Precision)  (truncation toward zero, float32 product),
//   q clamped to [round(Min*10^p), round(Max*10^p)], decoded value = q / 10^p.
//   unranged floats (Min == Max) travel as raw float32: exact.
//   Int / Byte / Short / Bool / ids: exact.
// So a decoded value d = k/10^p came from
//   k > 0 : v in [d, d + 10^-p)        k < 0 : v in (d - 10^-p, d]        k == 0 : v in (-10^-p, 10^-p)
//   k == minQ : v <= Min (clamped; the interval keeps one quantum below Min)   k == maxQ : v >= Max (one quantum above Max)
// The product is evaluated in float32, so the interval edges move by about one ulp (FloatSlack widens both sides).
using System;
using System.Collections.Generic;

namespace DataHost.Exact
{
    /// <summary>Closed numeric interval of admissible server values for one decoded wire value.</summary>
    public struct QInterval
    {
        public double Lo, Hi, Decoded, Quantum;
        public bool Exact, ClampedLo, ClampedHi;
        public int Precision;
        public double Width { get { return Hi - Lo; } }
        public double Center { get { return 0.5 * (Lo + Hi); } }
        public bool Contains(double v) { return v >= Lo && v <= Hi; }
        public static QInterval Point(double v) { return new QInterval { Lo = v, Hi = v, Decoded = v, Exact = true, Precision = -1 }; }
        /// <summary>Symmetric interval (used for values the server rounds rather than truncates, or for explicit tolerances).</summary>
        public static QInterval Around(double v, double halfWidth) { return new QInterval { Lo = v - halfWidth, Hi = v + halfWidth, Decoded = v, Quantum = 2 * halfWidth, Precision = -1 }; }
        public override string ToString() { return Exact ? Decoded.ToString("R") : "[" + Lo.ToString("0.#####") + "," + Hi.ToString("0.#####") + "]"; }
    }

    /// <summary>Field quantization description (from a NetworkStructure FieldDescriptor or a fallback table).</summary>
    public sealed class FieldQuant
    {
        public string Name; public int Precision; public double Min, Max, MinY, MaxY; public bool IsVector, Ranged, Known;
        public override string ToString() { return Name + (Ranged ? " p" + Precision + " [" + Min + "," + Max + "]" : " exact"); }
    }

    public static class WireQuant
    {
        /// <summary>Widening for the float32 product (int)(v*10^p): relative 2^-22 plus an absolute 1e-7.</summary>
        public static double FloatSlack(double v) { return Math.Abs(v) * 2.4e-7 + 1e-7; }

        /// <summary>Interval of a ranged float decoded as <paramref name="decoded"/> (precision p, range [min,max]).</summary>
        public static QInterval Float(double decoded, int precision, double min, double max)
        {
            if (min == max || precision < 0) return QInterval.Point(decoded);
            double s = Math.Pow(10, precision), q = 1 / s;
            long k = (long)Math.Round(decoded * s), minQ = (long)Math.Round(min * s), maxQ = (long)Math.Round(max * s);
            var r = new QInterval { Decoded = decoded, Quantum = q, Precision = precision };
            double d = k / s;
            if (k > 0) { r.Lo = d; r.Hi = d + q; }
            else if (k < 0) { r.Lo = d - q; r.Hi = d; }
            else { r.Lo = -q; r.Hi = q; }
            if (k <= minQ) { r.ClampedLo = true; r.Lo = Math.Min(r.Lo, min - q); }
            if (k >= maxQ) { r.ClampedHi = true; r.Hi = Math.Max(r.Hi, max + q); }
            double e = FloatSlack(d);
            r.Lo -= e; r.Hi += e;
            return r;
        }

        /// <summary>What the retail writer sends for a server value v (the encode side of <see cref="Float"/>).</summary>
        public static double Encode(double v, int precision, double min, double max)
        {
            if (min == max || precision < 0) return (float)v;
            double s = Math.Pow(10, precision);
            long minQ = (long)Math.Round(min * s), maxQ = (long)Math.Round(max * s);
            long k = (long)(float)((float)v * (float)s);           // float32 product, truncation toward zero
            if (k < minQ) k = minQ; if (k > maxQ) k = maxQ;
            return k / s;
        }

        public static QInterval Of(FieldQuant f, double decoded, int component = 0)
        {
            if (f == null || !f.Ranged) return QInterval.Point(decoded);
            return component == 1 && f.IsVector ? Float(decoded, f.Precision, f.MinY, f.MaxY) : Float(decoded, f.Precision, f.Min, f.Max);
        }
        public static double EncodeAs(FieldQuant f, double v, int component = 0)
        {
            if (f == null || !f.Ranged) return v;
            return component == 1 && f.IsVector ? Encode(v, f.Precision, f.MinY, f.MaxY) : Encode(v, f.Precision, f.Min, f.Max);
        }

        /// <summary>True when the server value v would be sent as exactly <paramref name="decoded"/>.</summary>
        public static bool Reproduces(FieldQuant f, double v, double decoded, int component = 0)
        {
            return Math.Abs(EncodeAs(f, v, component) - decoded) < 0.5 * Math.Pow(10, -(f == null ? 6 : Math.Max(0, f.Precision)));
        }

        /// <summary>Admissible angles (radians, Lo &lt;= Hi, may exceed pi) of a unit vector whose components lie in the box
        /// [x.Lo,x.Hi] x [y.Lo,y.Hi]. Returns false when the box does not touch the unit circle (the vector was not unit).</summary>
        public static bool UnitArc(QInterval x, QInterval y, out double lo, out double hi)
        {
            double c = Math.Atan2(y.Decoded, x.Decoded);
            var cand = new List<double>();
            Action<double, double> add = (px, py) =>
            {
                if (px < x.Lo - 1e-12 || px > x.Hi + 1e-12 || py < y.Lo - 1e-12 || py > y.Hi + 1e-12) return;
                double a = Math.Atan2(py, px);
                while (a - c > Math.PI) a -= 2 * Math.PI; while (c - a > Math.PI) a += 2 * Math.PI;
                cand.Add(a);
            };
            foreach (var xv in new[] { x.Lo, x.Hi }) if (Math.Abs(xv) <= 1) { double yy = Math.Sqrt(1 - xv * xv); add(xv, yy); add(xv, -yy); }
            foreach (var yv in new[] { y.Lo, y.Hi }) if (Math.Abs(yv) <= 1) { double xx = Math.Sqrt(1 - yv * yv); add(xx, yv); add(-xx, yv); }
            if (cand.Count == 0) { lo = hi = c; return false; }
            lo = double.MaxValue; hi = double.MinValue;
            foreach (var a in cand) { lo = Math.Min(lo, a); hi = Math.Max(hi, a); }
            // the decoded direction itself may sit outside the arc (decoded vectors are not unit); keep the arc as is
            return true;
        }
    }

    /// <summary>Field precision lookup. Filled from the retail NetworkStructure.bin through DataHost.Net (FieldDescriptor
    /// Precision/Min/Max); <see cref="Fallback"/> holds documented precisions for fields the schema lookup cannot resolve.</summary>
    public static class FieldTable
    {
        static readonly Dictionary<string, FieldQuant> cache = new Dictionary<string, FieldQuant>();
        static Func<int, string, FieldQuant> resolver;
        public static readonly List<string> Log = new List<string>();
        /// <summary>Documented fallbacks (specs: positions/directions 0.01, durations 0.01, health 0.1, energy 0).</summary>
        public static readonly Dictionary<string, FieldQuant> Fallback = new Dictionary<string, FieldQuant>(StringComparer.Ordinal)
        {
            { "StartPosition", new FieldQuant { Name = "StartPosition", Precision = 2, Min = -100, Max = 100, MinY = -100, MaxY = 100, IsVector = true, Ranged = true } },
            { "TargetPosition", new FieldQuant { Name = "TargetPosition", Precision = 2, Min = -100, Max = 100, MinY = -100, MaxY = 100, IsVector = true, Ranged = true } },
            { "Position", new FieldQuant { Name = "Position", Precision = 2, Min = -100, Max = 100, MinY = -100, MaxY = 100, IsVector = true, Ranged = true } },
            { "Direction", new FieldQuant { Name = "Direction", Precision = 2, Min = -1, Max = 1, MinY = -1, MaxY = 1, IsVector = true, Ranged = true } },
            { "AimDirection", new FieldQuant { Name = "AimDirection", Precision = 2, Min = -1, Max = 1, MinY = -1, MaxY = 1, IsVector = true, Ranged = true } },
            { "AimDirectionOffset", new FieldQuant { Name = "AimDirectionOffset", Precision = 2, Min = -1, Max = 1, MinY = -1, MaxY = 1, IsVector = true, Ranged = true } },
            { "Range", new FieldQuant { Name = "Range", Precision = 2, Min = 0, Max = 100, Ranged = true } },
            { "Duration", new FieldQuant { Name = "Duration", Precision = 2, Min = 0, Max = 100, Ranged = true } },
            { "LifeTime", new FieldQuant { Name = "LifeTime", Precision = 2, Min = 0, Max = 100, Ranged = true } },
            { "ReflectTime", new FieldQuant { Name = "ReflectTime", Precision = 2, Min = 0, Max = 100, Ranged = true } },
            { "Radius", new FieldQuant { Name = "Radius", Precision = 2, Min = 0, Max = 100, Ranged = true } },
            { "Health", new FieldQuant { Name = "Health", Precision = 1, Min = -1000, Max = 1000, Ranged = true } },
            { "Shield", new FieldQuant { Name = "Shield", Precision = 1, Min = 0, Max = 1000, Ranged = true } },
            { "Energy", new FieldQuant { Name = "Energy", Precision = 0, Min = 0, Max = 100, Ranged = true } },
        };

        /// <summary>Install the resolver (typeId, field name) -> quantization (null when the type/field is unknown).</summary>
        public static void Install(Func<int, string, FieldQuant> r) { resolver = r; cache.Clear(); }

        public static FieldQuant Get(int typeId, string field)
        {
            string key = typeId + "/" + field;
            FieldQuant f;
            if (cache.TryGetValue(key, out f)) return f;
            if (resolver != null) { try { f = resolver(typeId, field); } catch (Exception ex) { Log.Add("resolver " + key + ": " + ex.GetBaseException().Message); } }
            if (f == null && Fallback.TryGetValue(field, out f)) Log.Add("fallback " + key + " -> " + f);
            cache[key] = f;
            return f;
        }

        public static QInterval Interval(int typeId, string field, double decoded, int component = 0) { return WireQuant.Of(Get(typeId, field), decoded, component); }
        public static IEnumerable<KeyValuePair<string, FieldQuant>> Resolved { get { return cache; } }
    }
}
