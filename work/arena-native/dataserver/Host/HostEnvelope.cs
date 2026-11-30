// Legacy envelope parsing (header / removal section / raw entries) for feeding the World and comparing, and the
// splice framing used by the heroes / heroes+projectiles modes (World entries between verbatim legacy entries and
// the legacy removal bits). Entry encoding, removal writing and component flags are Runtime World features
// (World.EncodeEntry / EncodeEnvelope / WriteRemovals, Entity.ComponentFlag).
using System;
using System.Collections.Generic;
using System.Linq;
using Gameplay;
using StunNetwork;

namespace DataHost.Host
{
    sealed class EnvelopeParts
    {
        public int Tick,Ms;
        public byte[] World;public int WorldBits;           // world payload (after the 3-byte packet header)
        public int RemovalStart,RemovalEnd;                  // bit range of the removal section incl. its count
        public List<RemovalRecord> Removals=new List<RemovalRecord>();
        public List<byte[]> Entries=new List<byte[]>();public List<int> EntryBits=new List<int>();
        public List<int> EntryIndex=new List<int>();public List<bool> EntrySpawn=new List<bool>();
        public int TrailerStart;                             // bit after the last entry
    }

    // Net's RemovalDecoder is internal; the host builds that reference DataHost.Net.dll (sim mode) reach it by
    // reflection (requested: make it public).
    sealed class RemovalReader
    {
        static readonly Type T=typeof(NetworkSchema).Assembly.GetType("DataHost.RemovalDecoder",true);
        static readonly System.Reflection.MethodInfo M=T.GetMethod("Read",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
        readonly object dec;
        public RemovalReader(NetworkSchema s){dec=Activator.CreateInstance(T,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic,null,new object[]{s},null);}
        public NetBufferIn Read(NetBufferIn r,RemovalRecord rem)
        {
            var args=new object[]{r,rem};
            try{M.Invoke(dec,args);}catch(System.Reflection.TargetInvocationException ex){throw ex.InnerException;}
            return (NetBufferIn)args[0];
        }
    }

    static class HostEnvelope
    {
        // Parses a private-host packet: [65][uint16 payload bits][world]. Removal payloads are decoded with
        // the schema (typed tables need it); entries are kept as raw bytes.
        public static EnvelopeParts Parse(byte[] packet,int packetBits,NetworkSchema schema)
        {
            if(packet.Length<4 || packet[0]!=65)throw new FormatException("not a world packet");
            int payload=Math.Min(packet[1]|packet[2]<<8,packetBits-24);
            var p=new EnvelopeParts{World=new byte[(payload+7)/8],WorldBits=payload};
            Array.Copy(packet,3,p.World,0,Math.Min(p.World.Length,packet.Length-3));
            var r=new NetBufferIn(p.World,payload,0);
            if(!r.ReadBoolean())throw new FormatException("hasWorld=0");
            p.Tick=r.ReadRangedInteger(0,World.TickMax);p.Ms=r.ReadRangedInteger(0,World.MsMax);
            p.RemovalStart=r.Position;
            int removals=r.ReadRangedInteger(0,World.RemovalsMax);
            var dec=new RemovalReader(schema);
            for(int i=0;i<removals;i++){
                var rem=new RemovalRecord{Index=r.ReadRangedInteger(0,1023),Generation=r.ReadRangedInteger(0,255)};
                rem.HasPayload=r.ReadBoolean();
                if(rem.HasPayload)r=dec.Read(r,rem);
                p.Removals.Add(rem);
            }
            p.RemovalEnd=r.Position;
            int count=r.ReadRangedInteger(0,World.EntriesMax);
            for(int i=0;i<count;i++){
                int len=r.ReadRangedInteger(0,World.EntryBitsMax);
                var bytes=r.ReadBytes((len+7)/8);
                p.Entries.Add(bytes);p.EntryBits.Add(len);
                var b=new NetBufferIn(bytes,len,0);bool spawn;int idx,gen,wire;EntityCodec.PeekHeader(ref b,out spawn,out idx,out gen,out wire);
                p.EntryIndex.Add(idx);p.EntrySpawn.Add(spawn);
            }
            p.TrailerStart=r.Position;
            return p;
        }

        // Writes a packet: header, removal section (verbatim legacy bits, or World removals), entries.
        public static byte[] Packet(int tick,int ms,Action<BitWriter> removals,IList<byte[]> entries,IList<int> entryBits)
        {
            var w=new BitWriter(1024);
            w.WriteBool(true);w.WriteRanged(0,World.TickMax,tick);w.WriteRanged(0,World.MsMax,ms);
            removals(w);
            w.WriteRanged(0,World.EntriesMax,entries.Count);
            for(int i=0;i<entries.Count;i++){w.WriteRanged(0,World.EntryBitsMax,entryBits[i]);w.WriteBytes(entries[i],(entryBits[i]+7)/8);}
            return World.Packet(w.ToArray(),w.Length);
        }
        public static Action<BitWriter> VerbatimRemovals(EnvelopeParts p){return w=>w.WriteBits(Slice(p.World,p.RemovalStart,p.RemovalEnd),p.RemovalEnd-p.RemovalStart);}

        public static byte[] Slice(byte[] src,int from,int to)
        {
            var r=new byte[(to-from+7)/8+1];
            for(int i=from;i<to;i++)if(((src[i>>3]>>(i&7))&1)!=0)r[(i-from)>>3]|=(byte)(1<<((i-from)&7));
            return r;
        }
        public static int FirstDiff(byte[] a,int alen,byte[] b,int blen)
        {
            int n=Math.Min(alen,blen);
            for(int i=0;i<n;i++){int x=i>>3;if((((a[x]^b[x])>>(i&7))&1)!=0)return i;}
            return alen==blen?-1:n;
        }
    }
}
