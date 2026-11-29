using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

static class VerifyArenaHud
{
    const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static void Need(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    static object Get(object o, string type)
    {
        return o.GetType().GetFields(Any).Single(f => f.Name == "#a" && f.FieldType.FullName == type).GetValue(o);
    }

    static void VerifyMap(Assembly stock, string map, int index, float x, float y)
    {
        object[] read = { map, null };
        stock.GetType("#0ic.#knc").GetMethod("Load", Any).Invoke(null, read);
        object[] convert = { read[1], null };
        stock.GetType("#0ic.#mnc").GetMethod("#lnc", Any).Invoke(null, convert);
        Array records = (Array)Get(convert[1], "#0ic.#nnc[]");
        object fog = records.GetValue(index);
        Need(Get(fog, "Gameplay.GameObjects.GameObjectTypeId").ToString() == "{1124727148}" &&
             (string)Get(fog, "System.String") == "SuddenDeath", "Wrong fog map object.");
        var position = Get(fog, "MathCore.Vector2");
        Need(Math.Abs((float)position.GetType().GetField("X").GetValue(position) - x) < .000001f &&
             Math.Abs((float)position.GetType().GetField("Y").GetValue(position) - y) < .000001f, "Vortex position changed.");
    }

    sealed class Reader
    {
        readonly byte[] data;
        public int Position;
        public Reader(byte[] data) { this.data = data; }
        public int Take(int n)
        {
            int value = 0;
            for (int i = 0; i < n; i++, Position++)
                if ((data[Position >> 3] & (1 << (Position & 7))) != 0) value |= 1 << i;
            return value;
        }
        public byte[] Bytes(int length)
        {
            var bytes = new byte[(length + 7) / 8];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)Take(8);
            return bytes;
        }
    }

    static Dictionary<int, ArenaHudEntry> ReferenceEntries(string path)
    {
        var entries = new Dictionary<int, ArenaHudEntry>();
        using (var file = new BinaryReader(File.OpenRead(path)))
        {
            file.BaseStream.Seek((file.ReadInt32() + 7) / 8, SeekOrigin.Current);
            while (file.BaseStream.Position < file.BaseStream.Length && entries.Count < 4)
            {
                byte kind = file.ReadByte(); file.ReadSingle(); file.ReadSingle();
                int bits = file.ReadInt32();
                var data = file.ReadBytes((bits + 7) / 8);
                if (kind != 2 || data[0] != 65) continue;
                var envelope = new Reader(data); envelope.Take(8);
                var world = new Reader(envelope.Bytes(envelope.Take(16)));
                if (world.Take(1) == 0) continue;
                int tick = world.Take(17);
                if (tick != 2654 && tick != 6032 && tick != 6360 && tick != 18019) continue;
                world.Take(22);
                int dead = world.Take(6);
                for (int i = 0; i < dead; i++)
                {
                    world.Take(18);
                    Need(world.Take(1) == 0, "Unexpected destroy payload in reference frame.");
                }
                int count = world.Take(10);
                for (int i = 0; i < count; i++)
                {
                    int n = world.Take(14);
                    var entry = new ArenaHudEntry(n, world.Bytes(n));
                    var head = new Reader(entry.Data);
                    if (head.Take(1) == 0)
                    {
                        if (tick == 6032 && head.Take(10) == 5) entries.Add(9525, entry);
                        continue;
                    }
                    head.Take(18);
                    int type = head.Take(14);
                    if (type == 8760 || type == 7019 || type == 6237) entries.Add(type, entry);
                }
            }
        }
        Need(entries.Count == 4, "Missing original score, phase or vortex in version 410 recording.");
        return entries;
    }

    static Dictionary<int, int> ScoreFields(ArenaHudEntry entry)
    {
        var r = new Reader(entry.Data);
        Need(r.Take(1) == 0 && r.Take(10) == 5 && r.Take(1) == 1 && r.Take(1) == 0, "Expected native Arena score update.");
        var result = new Dictionary<int, int>();
        int[] widths = { 2, 4, 4, 4, 3, 10, 4, 4, 4, 4 };
        for (int i = 0; i < widths.Length; ++i)
            if (r.Take(1) != 0) result[i] = r.Take(widths[i]);
        return result;
    }

    static void CompareBody(ArenaHudEntry actual, ArenaHudEntry stock)
    {
        Need(actual.Bits == stock.Bits, "Phase or fog entry size differs from stock. Actual " + actual.Bits + ", stock " + stock.Bits);
        var left = new Reader(actual.Data); var right = new Reader(stock.Data);
        Need(left.Take(1) == 1 && right.Take(1) == 1, "Expected a real spawn.");
        left.Take(18); right.Take(18); // Different reserved entity ID and generation.
        while (left.Position < actual.Bits)
        {
            int bit = left.Position;
            Need(left.Take(1) == right.Take(1), "Native phase or fog body differs at bit " + bit);
        }
    }

    sealed class World : IArenaRoundWorld
    {
        public bool KillBlue;
        public void ResetRound(int r) { KillBlue = false; }
        public bool IsAlive(int s) { return s >= 2 || !KillBlue; }
        public float DistanceSquaredFromVortexCenter(int s) { return 0; }
        public void ApplyVortexDamage(int s, int amount) {}
    }

    public static void Run(string game)
    {
        string data = Path.Combine(game, "Battlerite");
        var stock = Assembly.LoadFrom(Path.Combine(game, @"Battlerite_Data\Managed\MergedUnity.dll"));
        VerifyMap(stock, Path.Combine(data, "Maps/37bc7bd5353c26b4e93cb844b3c67c12.smo"), 67, .0414238f, .03016353f);
        VerifyMap(stock, Path.Combine(data, "Maps/0f4882342aed82c4aa7da471c1990591.smo"), 34, 0, 0);
        var original = ReferenceEntries(Path.Combine(data, "ClientReplays/261124-055058.clientreplay"));
        var pick = new Reader(original[7019].Data);
        pick.Take(33);
        Need(pick.Take(1) == 1 && pick.Take(1) == 0 && pick.Take(1) == 1 && pick.Take(32) == ArenaRules.PickSeconds,
            "Picking duration in actual private round differs from the host.");
        var w = new World();
        var m = new ArenaMatch(new[] { 1, 1, 2, 2 }, 0, w);
        var hud = new ArenaHudProjection(5, 1, 17, 1, 2, 67);
        for (int tick = 0; tick <= 3400; tick++)
        {
            m.Advance(tick, t => w.KillBlue = t == 3001);
            // At the two sampled frames use the measured creation clock from that sample.
            int ms = tick < 3000 ? 79998 + tick * 1000 / 30 : 606236 + (tick - 3000) * 1000 / 30;
            var frame = hud.Advance(m, ms);
            if (tick == 0)
                Need(frame.Destroyed.Count == 1 && frame.Destroyed[0].Index == 17 && frame.Entries.Count == 2, "Initial handoff.");
            if (tick == 300) CompareBody(frame.Entries[0], original[8760]);
            if (tick == 3000) CompareBody(frame.Entries[1], original[6237]);
            if (tick == 3001)
                Need(frame.Destroyed.Count == 0 && frame.Entries.Count == 2, "Final damage tick preserves round and fog.");
            if (tick == 3031)
            {
                Need(frame.Destroyed.Count == 2 && frame.Destroyed.Any(id => id.Index == 92), "Intermission removes active fog.");
                var sourceScore = ScoreFields(original[9525]);
                var emitted = ScoreFields(frame.Entries[1]);
                Need(sourceScore[0] == 2 && sourceScore[8] == 1 && emitted[0] == sourceScore[0] &&
                     emitted[8] == sourceScore[8] && emitted[2] == 0, "Native score/Winner fields differ from first stock round.");
            }
            if (tick == 3361)
                Need(frame.Entries.Count == 2 && frame.Destroyed.Count == 1 && m.Round == 2, "Picking resets into round two.");
            Need(Object.ReferenceEquals(frame, hud.Advance(m, ms)), "Identical frame for all recipients and retries.");
        }
        Console.WriteLine("PASS both map-specific fog placements, original private 20s picking override, captured RoundPhase and SuddenDeathFog bodies, native 0-1 first-round score and winner, handoff/cleanup.");
    }
}
