using System;
using System.Collections.Generic;
internal static partial class NativeTrainingFrames {
    internal static byte[] OwnedArenaWorld(int tick,int millis,int recipient,ArenaActor[] roster,bool assign,bool poses,NativeVesperPlayers players) {
        return ArenaControlFrame(tick,millis,1,recipient,roster,assign,assign||poses,null,(world,i)=>{
            var hero=roster[i];bool lucie=hero.WireType==2612,ashka=hero.WireType==1;
            int[] ends=lucie?new[]{48,51,74,81,83,103}:ashka?new[]{46,49,73,81,83,103}:new[]{44,47,72,80,82,103};
            int[] skip=lucie?new[]{18,27,35,83,86,91}:ashka?new[]{17,26,34,83,86,91}:new[]{15,24,32,82,86,91};
            var fields=new Dictionary<int,Action<Bits>>();
            int controller=i==recipient?0:i==0?recipient:i;
            if(assign)fields.Add(lucie?79:ashka?78:77,b=>{b.Write(controller,6);b.Write(1,8);});
            if(i==recipient)fields.Add(lucie?14:ashka?13:11,b=>b.AlignedFloat(players.CommandTimeForPeer(i)));
            var update=new Bits();update.Write(0,1);update.Write(hero.Entity,10);
            StateTable(update,ends,skip,fields,true);
            ChampionTransform(update,hero.Position);AddEntry(world,update);
            return true;
        },0,null);
    }
}
