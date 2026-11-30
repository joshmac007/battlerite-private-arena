// Raw client-replay records for the feel audit (specs/feel.md).
//
// A .clientreplay body is a sequence of records written by StunNetwork.ClientReplayRecorder.#oHb:
//   byte kind (ClientReplayEventType: 0 Connected, 1 Disconnected, 2 DataReceived, 3 InputData, 4 ReplaySnapshot)
//   float32 time (client clock, s), float32 time - recorderStart, int32 bits, bytes
// Kind 2 = a received server message (world envelopes start with byte 65). Kind 3 = one local input frame, written by
// Gameplay.GameClient.#OTb(ClientInputData, #vNb.#E7b/#oc, actor):
//   float32 #oc.StartTime (client s) | ranged(-1, ticks) #oc.Ack (newest world tick the client holds) | int32 #oc.#b (0) |
//   float32 #oc.Duration (frame dt) | #Xd sample (retail Deserialize, delta vs default) | bool | 2 x ranged-float(0..200, 12 bit)
// (the optional debug prefix #O0b/#R2b/#LYb/#QTb is written only when GameClient.#v is set; not seen in any recording here).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using StunNetwork;

namespace DataHost.Feel
{
    public struct RawRecord { public int Index; public byte Kind; public float Time, Rel; public int Bits; public byte[] Data; }

    public sealed class InputFrame
    {
        public int Record; public float RecTime;
        public float Start, Duration; public int Ack, IntB;
        public MathCore.Vector2 Move;           // Xd Vector2 field
        public Gameplay.InputFlags Flags;
        public float[] Floats = new float[0]; public bool[] Bools = new bool[0]; public int[] Ints = new int[0];
        public float TailA = float.NaN, TailB = float.NaN; public bool TailFlag;
        public bool Ok; public string Error;
        public float End { get { return Start + Duration; } }
    }

    public static class FeelRecords
    {
        public static List<RawRecord> Read(string path)
        {
            var f = File.ReadAllBytes(path); var list = new List<RawRecord>();
            if (f.Length < 4) return list;
            int hb = BitConverter.ToInt32(f, 0), off = 4 + (hb + 7) / 8, idx = 0;
            while (off + 13 <= f.Length)
            {
                var r = new RawRecord { Index = idx++, Kind = f[off], Time = BitConverter.ToSingle(f, off + 1), Rel = BitConverter.ToSingle(f, off + 5), Bits = BitConverter.ToInt32(f, off + 9) };
                off += 13; int n = (r.Bits + 7) / 8; if (r.Bits < 0 || off + n > f.Length) break;
                r.Data = new byte[n]; Array.Copy(f, off, r.Data, 0, n); off += n; list.Add(r);
            }
            return list;
        }

        static Type sampleType; static MethodInfo sampleRead; static FieldInfo[] sampleFields;
        static void InitSample()
        {
            if (sampleType != null) return;
            Retail.Init();
            sampleType = typeof(Gameplay.GameClient).Assembly.GetType("#vNb.#E7b+#Xd", true);
            sampleRead = sampleType.GetMethod("Deserialize", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            sampleFields = sampleType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }

        public static InputFrame DecodeInput(RawRecord r, int ackMax = 108000)
        {
            InitSample();
            var fr = new InputFrame { Record = r.Index, RecTime = r.Time };
            try
            {
                var b = new NetBufferIn(r.Data, r.Bits, 0);
                fr.Start = b.ReadFloat();
                fr.Ack = b.ReadRangedInteger(-1, ackMax);
                fr.IntB = b.ReadInt32();
                fr.Duration = b.ReadFloat();
                object state = Activator.CreateInstance(sampleType);
                object[] a = { b, state, true };
                state = sampleRead.Invoke(null, a); b = (NetBufferIn)a[0];
                var fl = new List<float>(); var bl = new List<bool>(); var il = new List<int>();
                foreach (var f in sampleFields)
                {
                    var v = f.GetValue(state);
                    if (v is MathCore.Vector2) fr.Move = (MathCore.Vector2)v;
                    else if (v is Gameplay.InputFlags) fr.Flags = (Gameplay.InputFlags)v;
                    else if (v is float) fl.Add((float)v);
                    else if (v is bool) bl.Add((bool)v);
                    else if (v is int) il.Add((int)v);
                }
                fr.Floats = fl.ToArray(); fr.Bools = bl.ToArray(); fr.Ints = il.ToArray();
                if (b.LengthBits - b.Position >= 1) fr.TailFlag = b.ReadBoolean();
                if (fr.TailFlag && b.LengthBits - b.Position >= 24)
                {
                    fr.TailA = b.ReadRangedInteger(0, 4095) * 200f / 4095f;
                    fr.TailB = b.ReadRangedInteger(0, 4095) * 200f / 4095f;
                }
                fr.Ok = true;
            }
            catch (Exception ex) { fr.Error = ex.GetBaseException().Message; }
            return fr;
        }
    }
}
