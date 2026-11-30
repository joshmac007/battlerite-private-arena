// FieldTable resolver backed by the retail NetworkStructure.bin (DataHost.Net NetworkSchema / FieldDescriptor).
using System;
using Gameplay;

namespace DataHost.Exact
{
    public static class SchemaQuant
    {
        /// <summary>Install the NetworkSchema-backed resolver (loads NetworkStructure.bin once, retail loader).</summary>
        public static NetworkSchema Install(string gameRoot)
        {
            if (gameRoot != null) RetailPaths.GameRoot = gameRoot;
            var schema = NetworkSchema.Default;
            FieldTable.Install((typeId, name) => From(schema, typeId, name));
            return schema;
        }

        public static FieldQuant From(NetworkSchema schema, int typeId, string name)
        {
            var s = schema.ByTypeId(typeId); if (s == null) return null;
            var f = s.Field(name); if (f == null) return null;
            return From(f);
        }

        public static FieldQuant From(FieldDescriptor f)
        {
            var q = new FieldQuant { Name = f.Label, Precision = f.Precision, Known = true };
            if (f.ValueType == GameValueType.Float && f.Min.Type == GameValueType.Float && f.Max.Type == GameValueType.Float)
            {
                q.Min = (float)f.Min; q.Max = (float)f.Max; q.Ranged = q.Min != q.Max;
            }
            else if (f.ValueType == GameValueType.Vector2 && f.Min.Type == GameValueType.Vector2 && f.Max.Type == GameValueType.Vector2)
            {
                var lo = (MathCore.Vector2)f.Min; var hi = (MathCore.Vector2)f.Max;
                q.IsVector = true; q.Min = lo.X; q.Max = hi.X; q.MinY = lo.Y; q.MaxY = hi.Y; q.Ranged = !(lo.X == hi.X && lo.Y == hi.Y);
            }
            else q.Ranged = false;   // ints, bools, ids, unranged: exact on the wire
            return q;
        }
    }
}
