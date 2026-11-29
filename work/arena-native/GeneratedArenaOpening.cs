using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

internal static partial class NativeTrainingFrames
{
    const int ArenaRoot=52, ArenaMode=1733162751, ArenaUser=1052418870, ArenaShardManager=551683878;
    const int ArenaStartingPhase=1007309409, ArenaSounds=416413488, ArenaHostData=774814908;
    static readonly int[] ArenaOpeningTypes={ArenaRoot,ArenaMode,ArenaUser,ArenaShardManager,ArenaStartingPhase,ArenaSounds};

    static PrivateArenaOpening.Packet OpeningPacket(Bits bits,float time){
        return new PrivateArenaOpening.Packet{Data=bits.Bytes(),Bits=bits.Length,Time=time};
    }
    static void OpeningString(Bits data,string value){
        var utf8=Encoding.UTF8.GetBytes(value);
        if(utf8.Length>=128)throw new ArgumentException("Opening label is too long.");
        data.Write(utf8.Length,8);data.Append(utf8);
    }
    static Bits OpeningMessage(int kind,Bits payload){
        var packet=new Bits();packet.Write(kind,6);
        if(kind==4)packet.Append(BitConverter.GetBytes(1UL<<32)); // connection-local user 0, generation 1
        packet.Append(BitConverter.GetBytes(payload.Length));packet.Append(payload.Bytes());
        return packet;
    }
    static Bits PrivateWelcome(Dictionary<int,int> wire,int[] roster){
        var body=new Bits();body.Write(0,1);EntityId(body,1);
        body.Write(wire[ArenaHostData],14);
        // v410 LiveHostData uses a default flag for every non-boolean value.
        // Keep the retail private match configuration and provide our own roster and region label.
        for(int slot=0;slot<16;slot++){
            bool custom=slot==0 || slot==3 || slot==4 || slot==14 || slot==15;
            body.Write(custom?0:1,1);
            if(slot==0)body.Append(BitConverter.GetBytes(roster.Length/2));
            if(slot==3)body.Append(BitConverter.GetBytes(3)); // Private
            if(slot==4)body.Append(BitConverter.GetBytes(1)); // RegionNameId
            if(slot==14){
                body.Write(roster.Length*2,8);
                foreach(int type in roster)body.Write(wire[type],14);
            }
            if(slot==15)body.Write(0,8); // scheduled events
        }
        for(int slot=16;slot<33;slot++)
            body.Write(slot==19 || slot==22 || slot==23 || slot==27 || slot==31?1:0,1);
        body.Write(16,8);body.Append(Guid.NewGuid().ToByteArray());
        body.Write(0,8); // asset variations
        body.Write(1,8);body.Append(BitConverter.GetBytes(1));OpeningString(body,"Private");
        return OpeningMessage(4,body);
    }
    static int OpeningUserEntity(int seat){return seat<4?1+seat:400+seat;}
    static Bits PrivateSeat(int seat){
        var body=new Bits();body.Write(5,8);body.Write(seat,6);body.Write(1,8);
        body.Append(BitConverter.GetBytes((ulong)(seat+1)));OpeningString(body,"Player "+(seat+1));
        body.Write(0,1);EntityId(body,OpeningUserEntity(seat));
        return OpeningMessage(3,body);
    }
    static byte[] MapBytes(string map){
        if(map.Length!=32)throw new ArgumentException("Expected a 16-byte map identifier.");
        return Enumerable.Range(0,16).Select(i=>Convert.ToByte(map.Substring(i*2,2),16)).ToArray();
    }
    static Bits LoadArenaMap(byte[] map,Dictionary<int,int> wire,int[] roster){
        var types=ArenaOpeningTypes.Concat(roster).Distinct().ToArray();
        var body=new Bits();body.Write(4,8);body.Append(map);body.Append(BitConverter.GetBytes(types.Length));
        foreach(int type in types)body.Write(wire[type],14);
        return OpeningMessage(3,body);
    }
    static byte[] ArenaBaseline(int tick,int ms,byte[] map,int[] roster,NativeArenaSchemas schemas,Dictionary<int,int> wire){
        var world=new Bits();world.Write(1,1);world.Write(tick,17);world.Write(ms,22);world.Write(0,6);
        world.Write(5+roster.Length,10);
        Action<int,int,Dictionary<string,Action<Bits>>> spawn=(id,type,values)=>{
            var entry=new Bits();entry.Write(1,1);EntityId(entry,id);entry.Write(wire[type],14);
            var row=schemas[type];
            StateTable(entry,row.Ends,row.Skip,values.ToDictionary(v=>row.Slot(v.Key),v=>v.Value),true);
            if(type==ArenaMode)entry.Write(0,1); // no Arena transform update
            AddEntry(world,entry);
        };
        spawn(0,ArenaRoot,new Dictionary<string,Action<Bits>>{{"GameMode",b=>EntityId(b,5)},{"Map",b=>b.Append(map)}});
        for(int seat=0;seat<roster.Length;seat++){
            int index=seat;
            spawn(OpeningUserEntity(seat),ArenaUser,new Dictionary<string,Action<Bits>>{
                {"Team",b=>b.Write(1+index%2,7)},{"Character",b=>b.Write(wire[roster[index]],14)},
                {"IsConnected",b=>b.Write(1,1)}});
        }
        spawn(5,ArenaMode,new Dictionary<string,Action<Bits>>{
            {"TeamSize",b=>b.Write(roster.Length/2,3)},{"RoundTime",b=>b.Write(90,10)},{"RoundsToWin",b=>b.Write(3,4)},
            {"CurrentPhase",b=>EntityId(b,17)},{"ArenaSounds",b=>EntityId(b,44)},{"ShardManager",b=>EntityId(b,6)},
            {"CenterCameraPostMatch",b=>b.Write(1,1)},{"KeepEverythingAtSpawn",b=>b.Write(1,1)}});
        spawn(6,ArenaShardManager,new Dictionary<string,Action<Bits>>{{"HealthShards",b=>b.Write(0,1)}});
        foreach(int type in new[]{ArenaStartingPhase,ArenaSounds})
            spawn(type==ArenaSounds?44:17,type,new Dictionary<string,Action<Bits>>{{"Arena",b=>EntityId(b,5)}});
        var packet=new Bits();packet.Write(65,8);packet.Write(world.Length,16);packet.Append(world.Bytes());return packet.Bytes();
    }
    internal static PrivateArenaOpening.Packet[] GenerateArenaOpening(string registry,string mapId,Dictionary<int,int> wire,int[] roster){
        var map=MapBytes(mapId);
        var schemas=NativeArenaSchemas.Load(registry,ArenaOpeningTypes);
        var frames=new List<PrivateArenaOpening.Packet>{OpeningPacket(PrivateWelcome(wire,roster),0),
            OpeningPacket(LoadArenaMap(map,wire,roster),.07f)};
        for(int i=0;i<roster.Length;i++)frames.Add(OpeningPacket(PrivateSeat(i),.1f));
        for(int tick=100;tick<=300;tick++){
            int ms=tick*1000/30;
            byte[] data=tick>=294?ArenaBaseline(tick,ms,map,roster,schemas,wire):World(tick,ms,0,null);
            frames.Add(new PrivateArenaOpening.Packet{Data=data,Bits=data.Length*8,Time=.11f+(tick-100)/30f});
        }
        return frames.ToArray();
    }
}
