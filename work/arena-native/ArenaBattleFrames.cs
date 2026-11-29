using System;
using System.Collections.Generic;
using Gameplay.GameObjects;

internal static partial class NativeTrainingFrames
{
    internal static byte[] BattleFrame(int tick,int ms,ArenaActor[] heroes,int[] types,ArenaVitals[] vitals,
        NativeArenaSchemas schemas,Dictionary<int,int> wire,ArenaHudFrame hud,IList<ArenaSwing> swings,
        IList<GameObjectId> expired,IList<ArenaProjectile> launched,IList<ArenaProjectileStop> stopped,
        int recipient,bool initialize,ArenaHudEntry ownerAbilities=null,IDictionary<GameObjectId,GameObjectId> replacements=null,bool generatedOpening=false,ISet<GameObjectId> fistContacts=null,IDictionary<GameObjectId,int> naturalExpiries=null,IDictionary<GameObjectId,GameObjectId> destroyedOrbs=null,IDictionary<GameObjectId,Dispel> dispels=null)
    {
        var removals=new List<GameObjectId>(expired);
        // The verified opening has four stock champions with five dependent
        // systems per champion, occupying contiguous slots 20 through 43.
        if(initialize && !generatedOpening) for(int id=20;id<=43;id++) removals.Add(new GameObjectId((uint)id,1));
        foreach(var d in hud.Destroyed) removals.Add(new GameObjectId((uint)d.Index,(byte)d.Generation));
        int extra=swings.Count+launched.Count+hud.Entries.Count+(initialize?heroes.Length*4:ownerAbilities==null?0:1);
        return ArenaControlFrame(tick,ms,1,recipient,heroes,false,true,
            world=>ArenaWriteCombatRemovals(world,removals,stopped,replacements,fistContacts,naturalExpiries,destroyedOrbs,dispels),
            (world,i)=>{
                bool ownerState=i==recipient && types[i]==(int)ArenaChampion.Ashka;
                if(!initialize) ArenaWriteVitalsEntry(world,schemas,heroes[i],vitals[i],ownerState);
                else {
                    var hero=heroes[i];var row=schemas[types[i]];
                    int user=LocalSlot(i,recipient);
                    var spawn=new Bits();
                    spawn.Write(1,1);EntityId(spawn,hero.Entity,hero.Generation);spawn.Write(hero.WireType,14);
                    var fields=new Dictionary<int,Action<Bits>>{
                        {row.Slot("Team"),b=>b.Write(hero.Team,7)},
                        {row.Slots[1064215840],b=>{b.Write(user,6);b.Write(1,8);}},
                        {row.Slot("Health"),b=>b.Write((int)((vitals[i].Health+100)*10),15)}
                    };
                    if(vitals[i].RecoveryCeiling.HasValue)
                        fields.Add(row.Slot("MaxRecoveryHealth"),b=>b.Write((int)Math.Round(vitals[i].RecoveryCeiling.Value*10),15));
                    ArenaChildLinks(fields,row.Slots[-919924659],row.Slots[-724346305],row.Slots[2134191275],i);
                    StateTable(spawn,row.Ends,ownerState?row.OwnerSkip:row.Skip,fields,true,ownerState);
                    ChampionTransform(spawn,hero.Position);AddEntry(world,spawn);
                }
                return true;
            },extra,world=>{
                if(initialize) for(int i=0;i<heroes.Length;i++) {
                    int user=LocalSlot(i,recipient);
                    var hero=heroes[i];
                    // The join configuration's local user is zero on each
                    // connection. Permute user rows, preserving one per hero.
                    var entry=new Bits();
                    if(user<4 || generatedOpening) {entry.Write(0,1);entry.Write(user<4?user+1:400+user,10);}
                    else {entry.Write(1,1);EntityId(entry,400+user);entry.Write(5820,14);}
                    Action<Bits> controlled=b=>EntityId(b,hero.Entity,hero.Generation);
                    var wardrobe=WardrobeFor(types[i]);
                    StateTable(entry,new[]{35},new[]{19,27,30},new Dictionary<int,Action<Bits>>{
                        {1,b=>b.Write(hero.Team,7)},{9,controlled},{10,controlled},{11,controlled},
                        {12,b=>b.Write(wire[wardrobe.Item1],14)}, {15,b=>b.Write(hero.WireType,14)},
                        {16,b=>b.Write(wire[wardrobe.Item2],14)}, {18,b=>b.Write(wire[wardrobe.Item3],14)}
                    });
                    AddEntry(world,entry);
                    ArenaWriteChildren(world,hero,i,i==recipient?ownerAbilities:null);
                }
                if(!initialize && ownerAbilities!=null){world.Write(ownerAbilities.Bits,14);world.Append(ownerAbilities.Data);}
                foreach(var h in hud.Entries){world.Write(h.Bits,14);world.Append(h.Data);}
                foreach(var swing in swings) {
                    var shout=swing as ArenaWarShout;
                    if(shout==null) ArenaWriteSwing(world,schemas,wire,swing);
                    else WriteWarShout(world,schemas,wire,shout);
                }
                foreach(var shot in launched) ArenaWriteProjectile(world,schemas,wire,shot);
            });
    }
    // Victory pose, weapon and outfit are independent fields on the retail user.
    // The privately rendered Illaoi uses the Alchemist base for native cosmetics.
    static Tuple<int,int,int> WardrobeFor(int champion)
    {
        if(champion==(int)ArenaChampion.Ashka)return Tuple.Create(920560928,1544503832,1196866572);
        if(champion==(int)ArenaChampion.Freya)return Tuple.Create(609485829,54167053,216546127);
        if(champion==(int)ArenaChampion.Raigon)return Tuple.Create(2047345507,19214707,1667537707);
        if(champion==(int)ArenaChampion.Poloma)return Tuple.Create(1541193640,1211799248,882639065);
        if(champion==(int)ArenaChampion.Zander)return Tuple.Create(60493172,13493115,1328129516);
        if(champion==(int)ArenaChampion.Sirius)return Tuple.Create(1935147242,647026752,1004532634);
        if(champion==(int)ArenaChampion.Ulric)return Tuple.Create(1944841617,266383872,1478858753);
        if(champion==StockThornRules.Champion) return Tuple.Create(1110814816,2119282532,819085993);
        if(champion==1422481252) return Tuple.Create(977755161,566003020,922018493);
        return Tuple.Create(1320356997,32484884,442342370);
    }
    static int LocalSlot(int seat,int recipient)
    {
        return seat==recipient?0:seat==0?recipient:seat;
    }
}
