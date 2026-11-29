using System;
using System.Collections.Generic;
internal static partial class NativeTrainingFrames {
    internal static byte[] AddBenchSeats(int tick,int millis,ArenaActor[] roster,int recipient) {
        var world=new Bits();
        world.Write(1,1);world.Write(tick,17);world.Write(millis,22);world.Write(0,6);world.Write(10,10);
        for(int i=4;i<6;i++) {
            var hero=roster[i];
            bool thorn=hero.WireType==8071;
            if(!thorn && hero.WireType!=2612)throw new ArgumentException("Only verified Thorn and Lucie schemas are present.");
            var user=new Bits();user.Write(1,1);EntityId(user,hero.Entity+1);user.Write(5820,14);
            Action<Bits> target=b=>EntityId(b,hero.Entity);
            StateTable(user,new[]{35},new[]{19,27,30},new Dictionary<int,Action<Bits>>{
                {1,b=>b.Write(hero.Team,7)},{9,target},{10,target},{11,target},{15,b=>b.Write(hero.WireType,14)}});
            AddEntry(world,user);
            var actor=new Bits();actor.Write(1,1);EntityId(actor,hero.Entity);actor.Write(hero.WireType,14);
            var states=new Dictionary<int,Action<Bits>>{
                {thorn?72:74,b=>b.Write(hero.Team,7)},
                {thorn?77:79,b=>{b.Write(i==recipient?0:i,6);b.Write(1,8);}},
                {89,b=>b.Write(thorn?3600:2900,15)}};
            ArenaChildLinks(states,thorn?28:31,thorn?29:32,thorn?30:33,i);
            ArenaWriteChildren(world,hero,i);
            StateTable(actor,thorn?new[]{44,47,72,80,82,103}:new[]{48,51,74,81,83,103},
                thorn?new[]{15,24,32,82,86,91}:new[]{18,27,35,83,86,91},states,true);
            ChampionTransform(actor,hero.Position); AddEntry(world,actor);
        }
        var packet=new Bits();packet.Write(65,8);packet.Write(world.Length,16);packet.Append(world.Bytes());return packet.Bytes();
    }
}
