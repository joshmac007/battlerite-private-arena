using System;
using System.Collections.Generic;
using Gameplay.GameObjects;
using MathCore;

internal static partial class NativeTrainingFrames
{
    internal const int StockWarAxe=1640974659, StockWarAxeSecond=194082649;
    internal const int StockWarAbility=713928362, StockWarSecondAbility=1029450594;
    internal const int StockBloodAxe=143096614, StockBloodAbility=375275413;

    internal sealed class ArenaVitals
    {
        public int Type;
        public double Health;
        public double? RecoveryCeiling;
        public double? Shield;
        public int Energy;
        public int? Charges;
        public float? CommandTime;
        public double? MovementSpeed;
        public double? VisionRange;
        public bool? SearingFlight;
        public bool? Travelling,MovementControlled,MovementImpaired;
        public bool? OtherSide;
        public Vector2? Aim;
        public ArenaCastState Cast;
        public GameObjectId? Channel;
        public double ChannelPercent;
        public ArenaDeathState Life;
    }
    internal sealed class ArenaCastState
    {
        public int Index=-1, AbilityWire;
        public bool Post;
        public double Elapsed;
        public int? CastCount,ClientCastCounter;
    }
    internal class ArenaSwing
    {
        public GameObjectId Object,Owner;
        public int Team;
        public bool Alternate;
        public GameObjectId[] Targets=new GameObjectId[0];
    }
    internal sealed class ArenaGroundArea : ArenaSwing
    {
        public int Type,Ability;
        public Vector2 Origin,Endpoint;
        public bool FlightTime;
        public double? Radius;
        public double Duration,ServerSeconds;
    }
    internal sealed class DeadRootLine : ArenaSwing {
        internal int Type,Ability;
        internal bool Create;
        internal Vector2 Start,Tip,Heading;
        internal double Seconds;
    }
    internal sealed class ArenaProjectile
    {
        public GameObjectId Object,Owner;
        public int Team,Charges,ProjectileType,AbilityType;
        public bool DireThorns;
        public bool Barrage;
        public bool Redirect;
        public bool TargetsOnly;
        public GameObjectId[] Pierced;
        public double ReflectSeconds;
        public Vector2 Start,Heading;
        public double Range,ServerSeconds;
    }
    internal sealed class ArenaProjectileStop
    {
        public GameObjectId Object;
        public GameObjectId? Target;
        public GameObjectId? BlockedByTrail;
        public float FlightSeconds;
        public bool GuideContact;
        public int PierceCount;
        public Vector2? WallContact;
        public Vector2? WallNormal;
        public bool TargetOnly;
    }
    static void ArenaWriteDirection(Bits bits,Vector2 direction)
    {
        bits.Write((int)Math.Round((Math.Max(-1f,Math.Min(1f,direction.X))+1)*100),8);
        bits.Write((int)Math.Round((Math.Max(-1f,Math.Min(1f,direction.Y))+1)*100),8);
    }
    static void ArenaWriteVitalsEntry(Bits world,NativeArenaSchemas schemas,ArenaActor hero,ArenaVitals values,bool local=false)
    {
        var row=schemas[values.Type];
        var entry=new Bits();
        entry.Write(0,1);entry.Write(hero.Entity,10);
        var fields=new Dictionary<int,Action<Bits>> {
            {row.Slot("Health"),b=>b.Write((int)Math.Round((values.Health+100)*10),15)},
            {row.Slot("Energy"),b=>b.Write(values.Energy,7)}
        };
        ArenaWriteDeathFields(fields,row,values.Life);
        if(values.RecoveryCeiling.HasValue)fields.Add(row.Slot("MaxRecoveryHealth"),b=>b.Write((int)Math.Round(values.RecoveryCeiling.Value*10),15));
        if(values.Shield.HasValue)fields.Add(row.Slot("Shield"),b=>b.Write((int)Math.Round(values.Shield.Value*10),13));
        if(values.MovementControlled.HasValue)
            fields.Add(row.Slot("IsMovementControlled"),b=>b.Write(values.MovementControlled.Value?1:0,1));
        if(values.MovementImpaired.HasValue)
            fields.Add(row.Slot("IsMovementImpaired"),b=>b.Write(values.MovementImpaired.Value?1:0,1));
        if(values.Travelling.HasValue || values.SearingFlight.HasValue)
            fields.Add(row.Slot("IsTravelling"),b=>b.Write((values.Travelling??values.SearingFlight.Value)?1:0,1));
        if(values.OtherSide.HasValue || values.SearingFlight.HasValue){
            bool phased=values.SearingFlight==true || values.OtherSide==true;
            foreach(string name in new[]{"IsImmaterial","IsUnHitable"})
                fields.Add(row.Slot(name),b=>b.Write(phased?1:0,1));
        }
        if(values.MovementSpeed.HasValue)
            fields.Add(row.Slot("MovementSpeed"),b=>b.Write((int)Math.Round(values.MovementSpeed.Value*100),10));
        if(values.VisionRange.HasValue)
            fields.Add(row.Slot("VisionRange"),b=>b.Write((int)Math.Round(values.VisionRange.Value*10),11));
        if(values.Channel.HasValue){
            var channel=values.Channel.Value;
            fields.Add(row.Slot("ChannelObject"),b=>EntityId(b,(int)channel.Index,(int)channel.Generation));
            fields.Add(row.Slot("ChannelPercent"),b=>b.Write((int)Math.Round(Math.Min(1,values.ChannelPercent)*100),7));
        }
        if(values.Charges.HasValue)fields.Add(row.Slot("Rage"),b=>b.Write(values.Charges.Value,4));
        if(values.CommandTime.HasValue)
            fields.Add(row.Slot("LastCommandTime"),b=>b.AlignedFloat(values.CommandTime.Value));
        if(values.Aim.HasValue)fields.Add(row.Slot("AimDirectionOffset"),b=>ArenaWriteDirection(b,values.Aim.Value));
        if(values.Cast!=null) {
            var c=values.Cast;
            bool active=c.Index>=0;
            bool windup=active && !c.Post;
            bool post=active && c.Post;
            int elapsed=(int)Math.Round(Math.Max(0,Math.Min(10,c.Elapsed))*100);
            fields.Add(row.Slot("CastingAbilityIndex"),b=>b.Write(c.Index+1,7));
            fields.Add(row.Slot("CastingAbilityType"),b=>b.Write(active?c.AbilityWire:0,14));
            fields.Add(row.Slot("IsCasting"),b=>b.Write(active?1:0,1));
            fields.Add(row.Slot("CastingAbilityIsCasting"),b=>b.Write(windup?1:0,1));
            fields.Add(row.Slot("IsPostCasting"),b=>b.Write(post?1:0,1));
            fields.Add(row.Slot("CastingAbilityIsPostCasting"),b=>b.Write(post?1:0,1));
            fields.Add(row.Slot("CastingAbilityCastTime"),b=>b.Write(windup?elapsed:0,10));
            fields.Add(row.Slot("CastingAbilityPostCastTime"),b=>b.Write(post?elapsed:0,10));
            if(local && c.ClientCastCounter.HasValue)fields.Add(row.Slot("LastClientCastCounter"),b=>b.Write(c.ClientCastCounter.Value,11));
            if(c.CastCount.HasValue)fields.Add(row.Slot("AbilityCastCount"),b=>b.Write(c.CastCount.Value,11));
        }
        StateTable(entry,row.Ends,local?row.OwnerSkip:row.Skip,fields,true,local);
        ChampionTransform(entry,hero.Position);
        AddEntry(world,entry);
    }
    internal sealed class ArenaRune : ArenaSwing {
        public int Type;
        public int? MapIndex;
        public bool Create,Travelling;
        public double ServerSeconds,Health;
        public Vector2 Position;
    }
    static void ArenaWriteSwing(Bits world,NativeArenaSchemas schemas,Dictionary<int,int> wire,ArenaSwing swing)
    {
        var rune=swing as ArenaRune;
        if(rune!=null){
            var schema=schemas[rune.Type];var bits=new Bits();
            bits.Write(rune.Create?1:0,1);
            if(rune.Create){EntityId(bits,(int)rune.Object.Index,(int)rune.Object.Generation);bits.Write(wire[rune.Type],14);}
            else bits.Write((int)rune.Object.Index,10);
            var runeFields=new Dictionary<int,Action<Bits>>();
            if(rune.Create)runeFields.Add(schema.Slot("ServerCreateTime"),b=>b.Write((int)Math.Floor(rune.ServerSeconds*100),19));
            if(rune.MapIndex.HasValue)runeFields.Add(schema.Slot("MapObjectId"),b=>b.Write(rune.MapIndex.Value+1,12));
            else{
                runeFields.Add(schema.Slot("Health"),b=>b.Write((int)Math.Round((rune.Health+100)*10),15));
                runeFields.Add(schema.Slot("Position"),b=>WriteDummyPosition(b,rune.Position));
                runeFields.Add(schema.Slot("LastPosition"),b=>WriteDummyPosition(b,rune.Position));
                foreach(string flag in new[]{"IsTravelling","IsMovementControlled"})
                    runeFields.Add(schema.Slot(flag),b=>b.Write(rune.Travelling?1:0,1));
            }
            StateTable(bits,schema.Ends,schema.Skip,runeFields,!rune.MapIndex.HasValue);AddEntry(world,bits);return;
        }
        var line=swing as DeadRootLine;
        if(line!=null){
            var lineRow=schemas[line.Type];var lineEntry=new Bits();
            lineEntry.Write(line.Create?1:0,1);
            var lineFields=new Dictionary<int,Action<Bits>>();
            if(line.Create){
                EntityId(lineEntry,(int)line.Object.Index,(int)line.Object.Generation);lineEntry.Write(wire[line.Type],14);
                lineFields.Add(lineRow.Slot("StartPosition"),b=>WriteDummyPosition(b,line.Start));
                lineFields.Add(lineRow.Slot("Direction"),b=>ArenaWriteDirection(b,line.Heading));
                lineFields.Add(lineRow.Slot("Owner"),b=>EntityId(b,(int)line.Owner.Index,(int)line.Owner.Generation));
                lineFields.Add(lineRow.Slot("Team"),b=>b.Write(line.Team,7));
                lineFields.Add(lineRow.Slot("AbilityType"),b=>b.Write(wire[line.Ability],14));
                lineFields.Add(lineRow.Slot("ServerCreateTime"),b=>b.Write((int)Math.Round(line.Seconds*100),19));
            }else lineEntry.Write((int)line.Object.Index,10);
            lineFields.Add(lineRow.Slot("Position"),b=>WriteDummyPosition(b,line.Tip));
            StateTable(lineEntry,lineRow.Ends,lineRow.Skip,lineFields,line.Create);AddEntry(world,lineEntry);return;
        }
        var area=swing as ArenaGroundArea;
        if(area!=null){
            var schema=schemas[area.Type];var bits=new Bits();
            bits.Write(1,1);EntityId(bits,(int)area.Object.Index,(int)area.Object.Generation);bits.Write(wire[area.Type],14);
            var fieldsArea=new Dictionary<int,Action<Bits>>{
                {schema.Slot("Team"),b=>b.Write(area.Team,7)},
                {schema.Slot("ServerCreateTime"),b=>b.Write((int)Math.Round(area.ServerSeconds*100),19)},
                {schema.Slot("Owner"),b=>EntityId(b,(int)area.Owner.Index,(int)area.Owner.Generation)},
                {schema.Slot("AbilityType"),b=>b.Write(wire[area.Ability],14)}};
            if(area.Radius.HasValue){
                int radius=(int)((float)area.Radius.Value*100.0);
                fieldsArea.Add(schema.Slot("Radius"),b=>b.Write(radius,11));
                fieldsArea.Add(schema.Slot("InnerRadius"),b=>b.Write(radius,11));
                fieldsArea.Add(schema.Slot("Position"),b=>WriteDummyPosition(b,area.Endpoint));
            }else{
                fieldsArea.Add(schema.Slot(area.FlightTime?"LifeTime":"Duration"),b=>b.Write((int)Math.Round(area.Duration*100),12));
                fieldsArea.Add(schema.Slot("StartPosition"),b=>WriteDummyPosition(b,area.Origin));
                fieldsArea.Add(schema.Slot("TargetPosition"),b=>WriteDummyPosition(b,area.Endpoint));
            }
            StateTable(bits,schema.Ends,schema.Skip,fieldsArea,true);
            AddEntry(world,bits);return;
        }
        var portal=swing as ArenaPortal;
        if(portal!=null){WritePortal(world,schemas,wire,portal);return;}
        var mirror=swing as ArenaMirror;
        if(mirror!=null){ArenaWriteMirror(world,schemas,wire,mirror);return;}
        var defense=swing as ArenaBakkoStatus;
        if(defense!=null){ArenaWriteBakkoStatus(world,schemas,wire,defense);return;}
        var status=swing as ArenaThornStatus;
        if(status!=null){ArenaWriteThornStatus(world,schemas,wire,status);return;}
        var melee=swing as ArenaMeleeSwing;
        if(melee!=null){ArenaWriteMeleeSwing(world,schemas,wire,melee);return;}
        int type=swing.Alternate?StockWarAxeSecond:StockWarAxe;
        int ability=swing.Alternate?StockWarSecondAbility:StockWarAbility;
        var row=schemas[type];
        var entry=new Bits();
        entry.Write(1,1);
        EntityId(entry,(int)swing.Object.Index,(int)swing.Object.Generation);
        entry.Write(wire[type],14);
        var fields=new Dictionary<int,Action<Bits>> {
            {row.Slot("Team"),b=>b.Write(swing.Team,7)},
            {row.Slot("Owner"),b=>EntityId(b,(int)swing.Owner.Index,(int)swing.Owner.Generation)},
            {row.Slot("AbilityType"),b=>b.Write(wire[ability],14)}
        };
        if(swing.Targets.Length!=0)fields.Add(row.Slot("TargetsHit"),b=>{
            // ReadVariableInt32 uses zigzag; arenas have at most three opponents.
            if(swing.Targets.Length>6)throw new ArgumentOutOfRangeException("Targets");
            b.Write(swing.Targets.Length*2,8);
            foreach(var target in swing.Targets) EntityId(b,(int)target.Index,(int)target.Generation);
        });
        StateTable(entry,row.Ends,row.Skip,fields);
        AddEntry(world,entry);
    }
    static void ArenaWriteRemovals(Bits world,IList<GameObjectId> removed)
    {
        ArenaWriteCombatRemovals(world,removed,null);
    }
    static void ArenaWriteProjectile(Bits world,NativeArenaSchemas schemas,Dictionary<int,int> wire,ArenaProjectile cast)
    {
        int type=cast.ProjectileType!=0?cast.ProjectileType:cast.Barrage?BarrageProjectile:cast.DireThorns?ThornProjectile:StockBloodAxe;
        int ability=cast.AbilityType!=0?cast.AbilityType:cast.Barrage?BarrageAbility:cast.DireThorns?ThornVolleyAbility:StockBloodAbility;
        var row=schemas[type];
        var entry=new Bits();
        Action<Bits> writeTargets=b=>{
            b.Write(cast.Pierced.Length*2,8);
            foreach(var target in cast.Pierced)EntityId(b,(int)target.Index,(int)target.Generation);
        };
        if(cast.TargetsOnly){
            entry.Write(0,1);entry.Write((int)cast.Object.Index,10);
            StateTable(entry,row.Ends,row.Skip,new Dictionary<int,Action<Bits>>{{row.Slot("Targets"),writeTargets}});
            AddEntry(world,entry);return;
        }
        if(cast.Redirect) {
            entry.Write(0,1);entry.Write((int)cast.Object.Index,10);
            var updates=new Dictionary<int,Action<Bits>>{
                {row.Slot("ReflectTime"),b=>b.Write((int)Math.Round(cast.ReflectSeconds*100),11)},
                {row.Slot("Team"),b=>b.Write(cast.Team,7)},
                {row.Slot("Owner"),b=>EntityId(b,(int)cast.Owner.Index,(int)cast.Owner.Generation)},
                {row.Slot("StartPosition"),b=>WriteDummyPosition(b,cast.Start)},
                {row.Slot("Direction"),b=>ArenaWriteDirection(b,cast.Heading)}
            };
            if(cast.Pierced!=null)updates.Add(row.Slot("Targets"),writeTargets);
            StateTable(entry,row.Ends,row.Skip,updates);AddEntry(world,entry);return;
        }
        entry.Write(1,1);
        EntityId(entry,(int)cast.Object.Index,(int)cast.Object.Generation);
        entry.Write(wire[type],14);
        Action<Bits> owner=b=>EntityId(b,(int)cast.Owner.Index,(int)cast.Owner.Generation);
        var fields=new Dictionary<int,Action<Bits>>{

            {row.Slot("Range"),b=>b.Write((int)Math.Round(cast.Range*10),9)},
            {row.Slot("StartPosition"),b=>WriteDummyPosition(b,cast.Start)},
            {row.Slot("Direction"),b=>ArenaWriteDirection(b,cast.Heading)},
            {row.Slot("OriginalOwner"),owner},
            {row.Slot("Team"),b=>b.Write(cast.Team,7)},
            {row.Slot("ServerCreateTime"),b=>b.Write((int)Math.Round(cast.ServerSeconds*100),19)},
            {row.Slot("Owner"),owner},
            {row.Slot("AbilityType"),b=>b.Write(wire[ability],14)}
        };
        if(cast.Pierced!=null)fields.Add(row.Slot("Targets"),writeTargets);
        if(type==1093610073){fields.Add(row.Slot("Targets"),b=>b.Write(0,8));fields.Add(row.Slot("TargetsChilled"),b=>b.Write(0,8));}
        if(type==StockBloodAxe)fields.Add(row.Slot("RageOnCast"),b=>b.Write(cast.Charges,4));
        StateTable(entry,row.Ends,row.Skip,fields);
        AddEntry(world,entry);
    }
    internal sealed class Dispel {internal GameObjectId Source;internal int Level,Mode;}
    static void ArenaWriteCombatRemovals(Bits world,IList<GameObjectId> removed,IList<ArenaProjectileStop> shots,IDictionary<GameObjectId,GameObjectId> replacements=null,ISet<GameObjectId> fistContacts=null,IDictionary<GameObjectId,int> naturalExpiries=null,IDictionary<GameObjectId,GameObjectId> destroyedOrbs=null,IDictionary<GameObjectId,Dispel> dispels=null)
    {
        int count=(removed==null?0:removed.Count)+(shots==null?0:shots.Count);
        if(count>32)throw new ArgumentOutOfRangeException("removed");
        world.Write(count,6);
        if(removed!=null) foreach(var id in removed) {
            EntityId(world,(int)id.Index,(int)id.Generation);
            Dispel dispel;
            if(dispels!=null && dispels.TryGetValue(id,out dispel)){
                world.Write(1,1);world.Write(0,1);world.Append(BitConverter.GetBytes(4));
                world.Append(BitConverter.GetBytes(1571808440));world.Write((int)Gameplay.GameValueType.Bool,8);world.Write(1,1);
                world.Append(BitConverter.GetBytes(-391347891));world.Write(2,8);world.Append(BitConverter.GetBytes(dispel.Level));
                world.Append(BitConverter.GetBytes(1117904551));world.Write(2,8);world.Append(BitConverter.GetBytes(dispel.Mode));
                world.Append(BitConverter.GetBytes(-1133438167));world.Write((int)Gameplay.GameValueType.GameObjectId,8);
                EntityId(world,(int)dispel.Source.Index,(int)dispel.Source.Generation);continue;
            }
            GameObjectId killer;
            if(destroyedOrbs!=null && destroyedOrbs.TryGetValue(id,out killer)){
                world.Write(1,1);world.Write(0,1);world.Append(BitConverter.GetBytes(2));
                world.Append(BitConverter.GetBytes(2111706596));world.Write((int)Gameplay.GameValueType.Bool,8);world.Write(1,1);
                world.Append(BitConverter.GetBytes(-1645283755));world.Write((int)Gameplay.GameValueType.GameObjectId,8);
                EntityId(world,(int)killer.Index,(int)killer.Generation);continue;
            }
            int expiryField=0;bool natural=naturalExpiries!=null && naturalExpiries.TryGetValue(id,out expiryField);
            if(natural || fistContacts!=null && fistContacts.Contains(id)){
                world.Write(1,1);world.Write(0,1);world.Append(BitConverter.GetBytes(1));
                world.Append(BitConverter.GetBytes(natural?expiryField:-462451296));world.Write((int)Gameplay.GameValueType.Bool,8);world.Write(1,1);
                continue;
            }
            GameObjectId next;
            if(replacements==null || !replacements.TryGetValue(id,out next)){world.Write(0,1);continue;}
            world.Write(1,1);world.Write(0,1);world.Append(BitConverter.GetBytes(2));
            world.Append(BitConverter.GetBytes(-103042966));world.Write((int)Gameplay.GameValueType.Bool,8);world.Write(1,1);
            world.Append(BitConverter.GetBytes(236468642));world.Write((int)Gameplay.GameValueType.GameObjectId,8);
            EntityId(world,(int)next.Index,(int)next.Generation);
        }
        if(shots==null)return;
        foreach(var shot in shots) {
            EntityId(world,(int)shot.Object.Index,(int)shot.Object.Generation);
            world.Write(1,1); // This destruction carries hit/miss information.
            world.Write(0,1); // Untyped Gameplay.DataTable.
            if(shot.BlockedByTrail.HasValue){
                world.Append(BitConverter.GetBytes(3));
                foreach(int field in new[]{1826388739,2083703273}){
                    world.Append(BitConverter.GetBytes(field));world.Write((int)Gameplay.GameValueType.Bool,8);world.Write(1,1);
                }
                world.Append(BitConverter.GetBytes(-1242974177));world.Write((int)Gameplay.GameValueType.GameObjectId,8);
                var trail=shot.BlockedByTrail.Value;EntityId(world,(int)trail.Index,(int)trail.Generation);continue;
            }
            if(shot.GuideContact){
                world.Append(BitConverter.GetBytes(1));world.Append(BitConverter.GetBytes(-613507725));
                world.Write((int)Gameplay.GameValueType.Bool,8);world.Write(1,1);continue;
            }
            if(shot.WallContact.HasValue){
                world.Append(BitConverter.GetBytes(shot.WallNormal.HasValue?3:2));
                world.Append(BitConverter.GetBytes(-6723727));world.Write((int)Gameplay.GameValueType.Bool,8);world.Write(1,1);
                world.Append(BitConverter.GetBytes(262886846));world.Write((int)Gameplay.GameValueType.Vector2,8);
                world.AlignedFloat(shot.WallContact.Value.X);world.AlignedFloat(shot.WallContact.Value.Y);
                if(shot.WallNormal.HasValue){
                    world.Append(BitConverter.GetBytes(-1404948945));world.Write((int)Gameplay.GameValueType.Vector2,8);
                    world.AlignedFloat(shot.WallNormal.Value.X);world.AlignedFloat(shot.WallNormal.Value.Y);
                }
                continue;
            }
            world.Append(BitConverter.GetBytes(shot.PierceCount>0?3:shot.TargetOnly?1:2));
            if(shot.Target.HasValue) {
                world.Append(BitConverter.GetBytes(shot.PierceCount>0?-1157246415:StunShared.MurMurHash3.Hash("Target")));
                world.Write((int)Gameplay.GameValueType.GameObjectId,8);
                var target=shot.Target.Value;
                EntityId(world,(int)target.Index,(int)target.Generation);
                if(shot.TargetOnly)continue;
                if(shot.PierceCount>0){
                    world.Append(BitConverter.GetBytes(1661145854));world.Write((int)Gameplay.GameValueType.Byte,8);
                    world.Write(shot.PierceCount,8);
                }
            }
            // Both original hits and misses carry elapsed projectile flight time.
            world.Append(BitConverter.GetBytes(-845891075));
            world.Write((int)Gameplay.GameValueType.Float,8);
            world.AlignedFloat(shot.FlightSeconds);
            if(!shot.Target.HasValue) {
                // Flag observed on a maximum-range Blood Axe miss, consumed by
                // the original impact helper when choosing the MissEffect.
                world.Append(BitConverter.GetBytes(-1913042087));
                world.Write((int)Gameplay.GameValueType.Bool,8);world.Write(1,1);
            }
        }
    }
}
