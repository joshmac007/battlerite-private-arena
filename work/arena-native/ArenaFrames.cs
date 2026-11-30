using System;
using System.Collections.Generic;
using System.IO;
using MathCore;

// For champions already instantiated by the retail Arena client. The User
// update is addressed separately to each local connection.
internal static partial class NativeTrainingFrames
{
    internal sealed class ArenaActor
    {
        public int[] EquippedRiteWires;
        public int Entity,Generation,WireType,Team;
        public Vector2 Position;
    }

    internal static Dictionary<int,int> ArenaWireTypes(string networkStructure)
    {
        var ids=new List<int>();
        using(var r=new BinaryReader(File.OpenRead(networkStructure))) {
            if(r.ReadInt32()!=1) throw new InvalidDataException("Unknown network structure version.");
            int count=r.ReadInt32();
            if(count<=0 || count>=16384) throw new InvalidDataException("Invalid type count.");
            for(int i=0;i<count;i++) {
                int bits=r.ReadInt32();
                if(bits<32) throw new InvalidDataException("Invalid type record.");
                ids.Add(r.ReadInt32());
                long extra=(bits+7L)/8-4;
                if(extra>r.BaseStream.Length-r.BaseStream.Position) throw new EndOfStreamException();
                r.BaseStream.Position+=extra;
            }
            int records=r.ReadInt32();
            if(records<0 || r.BaseStream.Length-r.BaseStream.Position!=records*16L)
                throw new InvalidDataException("Invalid network structure record table.");
        }
        // The private registry appends its custom IDs after the retail IDs.
        ids.Sort((a,b)=>{
            bool addedA=a>=1937802501 && a<=1937802531;
            bool addedB=b>=1937802501 && b<=1937802531;
            return addedA==addedB?a.CompareTo(b):addedA.CompareTo(addedB);
        });
        var result=new Dictionary<int,int>();
        for(int i=0;i<ids.Count;i++) result.Add(ids[i],i+1);
        return result;
    }

    internal static byte[] ArenaControlFrame(int tick,int millis,int localUserEntity,int recipient,
                                             ArenaActor[] roster,bool assign,bool updatePoses)
    {
        return ArenaControlFrame(tick,millis,localUserEntity,recipient,roster,assign,updatePoses,
            null,null,0,null);
    }

    static byte[] ArenaControlFrame(int tick,int millis,int localUserEntity,int recipient,
        ArenaActor[] roster,bool assign,bool updatePoses,Action<Bits> removals,
        Func<Bits,int,bool> replacePose,int extraCount,Action<Bits> append)
    {
        if(roster==null || (roster.Length!=2 && roster.Length!=4 && roster.Length!=6) || recipient<0 || recipient>=roster.Length)
            throw new ArgumentException("A complete Arena roster and a recipient seat are required.");
        var world=new Bits();
        world.Write(1,1);world.Write(tick,17);world.Write(millis,22);
        if(removals==null) world.Write(0,6); else removals(world);
        world.Write((assign?1:0)+(updatePoses?roster.Length:0)+extraCount,10);
        if(assign) {
            var hero=roster[recipient];
            var user=new Bits();
            user.Write(0,1);user.Write(localUserEntity,10);
            Action<Bits> target=b=>EntityId(b,hero.Entity,hero.Generation);
            StateTable(user,new[]{35},new[]{19,27,30},new Dictionary<int,Action<Bits>>{
                {1,b=>b.Write(hero.Team,7)},{9,target},{10,target},{11,target},
                {15,b=>b.Write(hero.WireType,14)}
            });
            AddEntry(world,user);
        }
        if(updatePoses) for(int i=0;i<roster.Length;i++) {
            if(replacePose!=null && replacePose(world,i)) continue;
            var hero=roster[i];
            var entry=new Bits();
            entry.Write(0,1);entry.Write(hero.Entity,10);
            entry.Write(0,1);entry.Write(1,1);
            ChampionTransform(entry,hero.Position);
            AddEntry(world,entry);
        }
        if(append!=null) append(world);
        var packet=new Bits();
        packet.Write(65,8);packet.Write(world.Length,16);packet.Append(world.Bytes());
        return packet.Bytes();
    }
}
