using System;
using System.Collections.Generic;
internal static partial class NativeTrainingFrames {
    // These indices are free in the verified v410 Arena opening and are disjoint from
    // champions (200..218), swing objects (500..899) and the round's HUD (90..92).
    static int ArenaChildId(int seat,int kind) {
        if(seat<0 || seat>=6 || kind<0 || kind>=3)throw new ArgumentOutOfRangeException();
        return 300+3*seat+kind;
    }
    // Attach the same three object references present on the four original champions.
    static void ArenaChildLinks(Dictionary<int,Action<Bits>> states,int abilitySlot,int itemSlot,int riteSlot,int seat) {
        states.Add(abilitySlot,b=>EntityId(b,ArenaChildId(seat,0)));
        states.Add(itemSlot,b=>EntityId(b,ArenaChildId(seat,1)));
        states.Add(riteSlot,b=>EntityId(b,ArenaChildId(seat,2)));
    }
    static void ArenaWriteChildren(Bits world,ArenaActor hero,int seat,ArenaHudEntry localAbility=null) {
        var owner=new Dictionary<int,Action<Bits>>{{0,b=>EntityId(b,hero.Entity,hero.Generation)}};
        for(int i=0;i<3;i++) {
            if(i==0 && localAbility!=null){world.Write(localAbility.Bits,14);world.Append(localAbility.Data);continue;}
            var child=new Bits();child.Write(1,1);EntityId(child,ArenaChildId(seat,i));
            if(i==0) {
                child.Write(4628,14); // stock AbilityStateSystem
                StateTable(child,new[]{4,5},new[]{1,2,3,4},owner);
            } else if(i==1) {
                child.Write(7042,14); // ArenaItemSystem
                StateTable(child,new[]{8},new int[0],owner);
            } else {
                child.Write(8222,14); // BattleriteStateSystem
                var riteFields=new Dictionary<int,Action<Bits>>(owner);
                if(hero.EquippedRiteWires!=null)riteFields.Add(1,b=>{
                    b.Write(hero.EquippedRiteWires.Length*2,8);
                    foreach(int rite in hero.EquippedRiteWires)b.Write(rite,14);
                });
                StateTable(child,new[]{2},new int[0],riteFields);
            }
            AddEntry(world,child);
        }
    }
}

