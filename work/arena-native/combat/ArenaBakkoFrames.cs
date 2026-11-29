using System;
using System.Collections.Generic;
using Gameplay.GameObjects;
using MathCore;

internal static partial class NativeTrainingFrames
{
    internal sealed class ArenaPortal : ArenaSwing {
        internal int Type,Ability;
        internal bool Update,Inactive;
        internal GameObjectId? Traveler;
        internal Vector2 Origin,Destination,Heading;
        internal double Seconds,Duration;
    }
    static void WritePortal(Bits world,NativeArenaSchemas schemas,Dictionary<int,int> wire,ArenaPortal s){
        var row=schemas[s.Type];var fields=new Dictionary<int,Action<Bits>>();var entry=new Bits();
        entry.Write(s.Update?0:1,1);
        if(s.Update)entry.Write((int)s.Object.Index,10);
        else{
            EntityId(entry,(int)s.Object.Index,(int)s.Object.Generation);entry.Write(wire[s.Type],14);
            fields.Add(row.Slot("Owner"),b=>EntityId(b,(int)s.Owner.Index,(int)s.Owner.Generation));
            fields.Add(row.Slot("Team"),b=>b.Write(s.Team,7));
            fields.Add(row.Slot("AbilityType"),b=>b.Write(wire[s.Ability],14));
            fields.Add(row.Slot("ServerCreateTime"),b=>b.Write((int)Math.Round(s.Seconds*100),19));
        }
        if(s.Traveler.HasValue){
            if(!s.Update){
                var target=s.Traveler.Value;
                fields.Add(row.Slot("Target"),b=>EntityId(b,(int)target.Index,(int)target.Generation));
                fields.Add(row.Slot("StartPosition"),b=>WriteDummyPosition(b,s.Origin));
            }else fields.Add(row.Slot("TargetPosition"),b=>WriteDummyPosition(b,s.Destination));
            fields.Add(row.Slot("Direction"),b=>ArenaWriteDirection(b,s.Heading));
            if(s.Duration>=0)fields.Add(row.Slot("Duration"),b=>b.Write((int)Math.Round(s.Duration*100),18));
        }else{
            if(!s.Update)fields.Add(row.Slot("Position"),b=>{b.AlignedFloat(s.Origin.X);b.AlignedFloat(s.Origin.Y);});
            fields.Add(row.Slot("IsInactive"),b=>b.Write(s.Inactive?1:0,1));
            fields.Add(row.Slot("TeleportedCharacters"),b=>{
                b.Write(s.Targets.Length*2,8);
                foreach(var target in s.Targets)EntityId(b,(int)target.Index,(int)target.Generation);
            });
        }
        StateTable(entry,row.Ends,row.Skip,fields,true);AddEntry(world,entry);
    }
    internal sealed class ArenaMirror : ArenaSwing
    {
        public int Ability,Travel,Throw,Image;
        public double ImageHealth;
        public double Lifetime;
        public int Type;
        public bool Update,SyncImageHealth;
        public int ImageCastSlot;
        public Vector2 Origin,Endpoint,Heading;
        public double Duration,Seconds;
    }
    static void ArenaWriteMirror(Bits world,NativeArenaSchemas schemas,Dictionary<int,int> wire,ArenaMirror s){
        var row=schemas[s.Type];var fields=new Dictionary<int,Action<Bits>>();var entry=new Bits();
        entry.Write(s.Update?0:1,1);
        if(s.Update)entry.Write((int)s.Object.Index,10);
        else{
            EntityId(entry,(int)s.Object.Index,(int)s.Object.Generation);entry.Write(wire[s.Type],14);
            fields.Add(row.Slot("Team"),b=>b.Write(s.Team,7));
            fields.Add(row.Slot("ServerCreateTime"),b=>b.Write((int)Math.Round(s.Seconds*100),19));
            fields.Add(row.Slot("Owner"),b=>EntityId(b,(int)s.Owner.Index,(int)s.Owner.Generation));
            fields.Add(row.Slot("AbilityType"),b=>b.Write(wire[s.Ability],14));
            if(s.Type!=s.Throw)fields.Add(row.Slot("Target"),b=>EntityId(b,(int)s.Owner.Index,(int)s.Owner.Generation));
            if(s.Type!=s.Image)fields.Add(row.Slot("StartPosition"),b=>WriteDummyPosition(b,s.Origin));
        }
        if(s.Update && s.Type==s.Image){
            if(s.SyncImageHealth)fields.Add(row.Slot("Health"),b=>b.Write((int)Math.Round((s.ImageHealth+100)*10),13));
            fields.Add(row.Slot("CurrentCastAbility"),b=>b.Write(s.ImageCastSlot,3));
            fields.Add(row.Slot("AimDirectionOffset"),b=>ArenaWriteDirection(b,s.Heading));
        }else if(s.Type==s.Image){
            foreach(string field in new[]{"SpawnPosition","LastPosition","Position"})
                fields.Add(row.Slot(field),b=>WriteDummyPosition(b,s.Origin));
            fields.Add(row.Slot("Health"),b=>b.Write((int)Math.Round((s.ImageHealth+100)*10),13));
            fields.Add(row.Slot("Duration"),b=>b.Write((int)Math.Round(s.Lifetime*100),18));
            fields.Add(row.Slot("DisablePickUps"),b=>b.Write(1,1));
            fields.Add(row.Slot("AimDirection"),b=>ArenaWriteDirection(b,s.Heading));
            fields.Add(row.Slot("AimDirectionOffset"),b=>ArenaWriteDirection(b,s.Heading));
        }else{
            fields.Add(row.Slot("TargetPosition"),b=>WriteDummyPosition(b,s.Endpoint));
            if(s.Type==s.Travel){
                fields.Add(row.Slot("Duration"),b=>b.Write((int)Math.Floor(s.Duration*100+.00001),18));
                fields.Add(row.Slot("Direction"),b=>ArenaWriteDirection(b,s.Heading));
            }
        }
        StateTable(entry,row.Ends,row.Skip,fields,true);AddEntry(world,entry);
    }
    internal sealed class ArenaBakkoStatus : ArenaSwing
    {
        public int Type, Ability;
        public GameObjectId Target;
        public double Duration,ServerSeconds;
        public int? TravelDurationHundredths;
        public int? ShieldStacks,EffectCode;
        public double? SnareFactor,DescentTime;
        public float? FlyingHeight,FrostFactor;
        public Vector2 Endpoint;
        public Vector2? WorldPosition;
        public bool HasEndpoint;
        public double? PullBlend;
        public GameObjectId? ClawTarget;
        public Vector2 ClawStart;
        public int? ParryDirection,ParryAge;
        public int? RecastAbility;
        public int RecastSlot;
        public GameObjectId? GuideTarget;
        public Vector2? LeapDirection;
        public bool Untargeted,Update,ReflectImpact,SlamHit,ChannelForceComplete,TargetOnlyImpact;
        public Vector2 ImpactHeading;
        public bool LesserBurrow,TrailImpact;
        public Vector2? ImpactPosition;
        public GameObjectId? ImpactEvent;
        public GameObjectId? Companion;
        public double? StoppedAge;
    }
    static void ArenaWriteBakkoStatus(Bits world,NativeArenaSchemas rows,Dictionary<int,int> wire,ArenaBakkoStatus s)
    {
        var row=rows[s.Type];var entry=new Bits();
        var fields=new Dictionary<int,Action<Bits>>();
        entry.Write(s.Update?0:1,1);
        if(s.Type==84456417) {
            EntityId(entry,(int)s.Object.Index,(int)s.Object.Generation);entry.Write(wire[s.Type],14);
            if(!s.TargetOnlyImpact)fields.Add(row.Slot("Direction"),b=>ArenaWriteDirection(b,s.ImpactHeading));
            if(s.ImpactPosition.HasValue){
                fields.Add(row.Slot("Position"),b=>WriteDummyPosition(b,s.ImpactPosition.Value));
                fields.Add(row.Slot("PlayOnPosition"),b=>b.Write(1,1));
                fields.Add(row.Slot("ForceVisible"),b=>b.Write(1,1));
            }
            fields.Add(row.Slot("Owner"),b=>EntityId(b,(int)s.Owner.Index,(int)s.Owner.Generation));
            fields.Add(row.Slot("Target"),b=>EntityId(b,(int)s.Target.Index,(int)s.Target.Generation));
            fields.Add(row.Slot("Effect"),b=>b.Write(s.EffectCode??(s.ReflectImpact?rows.ReflectEffectCode:rows.StunEffectCode),rows.EffectWidth));
            if(!s.TargetOnlyImpact && !s.TrailImpact)fields.Add(row.Slot("PlayInUpdate"),b=>b.Write(1,1));
            fields.Add(row.Slot("ServerCreateTime"),b=>b.Write((int)Math.Round(s.ServerSeconds*100),19));
            StateTable(entry,row.Ends,row.Skip,fields);AddEntry(world,entry);return;
        }
        if(s.Update)entry.Write((int)s.Object.Index,10);
        else {
            EntityId(entry,(int)s.Object.Index,(int)s.Object.Generation);entry.Write(wire[s.Type],14);
            if(s.Duration>=0)fields.Add(row.Slot("Duration"),b=>b.Write((int)Math.Round(s.Duration*100),18));
            fields.Add(row.Slot("Team"),b=>b.Write(s.Team,7));
            fields.Add(row.Slot("ServerCreateTime"),b=>b.Write((int)Math.Round(s.ServerSeconds*100),19));
            if(!s.Untargeted)fields.Add(row.Slot("Target"),b=>EntityId(b,(int)s.Target.Index,(int)s.Target.Generation));
            fields.Add(row.Slot("Owner"),b=>EntityId(b,(int)s.Owner.Index,(int)s.Owner.Generation));
            fields.Add(row.Slot("AbilityType"),b=>b.Write(wire[s.Ability],14));
            if(s.SnareFactor.HasValue)fields.Add(row.Slots[-1661260985],b=>b.Write((int)Math.Round(s.SnareFactor.Value*100),7));
        }
        if(s.FrostFactor.HasValue){
            fields.Add(row.Slot("FrostFactor"),b=>b.AlignedFloat(s.FrostFactor.Value));
            if(s.Update)fields.Add(row.Slot("ServerCreateTime"),b=>b.Write((int)(s.ServerSeconds*100),19));
        }
        if(s.DescentTime.HasValue)fields.Add(row.Slot("DescentDuration"),b=>b.Write((int)(s.DescentTime.Value*100),11));
        if(s.FlyingHeight.HasValue){
            fields.Add(row.Slot("FlyDuration"),b=>b.AlignedFloat((float)s.Duration));
            fields.Add(row.Slot("FlyHeight"),b=>b.AlignedFloat(s.FlyingHeight.Value));
        }
        if(s.WorldPosition.HasValue)fields.Add(row.Slot("Position"),b=>WriteDummyPosition(b,s.WorldPosition.Value));
        if(s.PullBlend.HasValue)fields.Add(row.Slot("LerpFactor"),b=>b.AlignedFloat((float)s.PullBlend.Value));
        if(s.ClawTarget.HasValue){
            fields.Add(row.Slot("StartPosition"),b=>WriteDummyPosition(b,s.ClawStart));
            fields.Add(row.Slot("ObjectHit"),b=>EntityId(b,(int)s.ClawTarget.Value.Index,(int)s.ClawTarget.Value.Generation));
            fields.Add(row.Slot("Direction"),b=>{b.AlignedFloat(s.ImpactHeading.X);b.AlignedFloat(s.ImpactHeading.Y);});
        }
        if(s.RecastAbility.HasValue){
            fields.Add(row.Slot("RecastAbility"),b=>b.Write(wire[s.RecastAbility.Value],14));
            fields.Add(row.Slot("RecastSlotId"),b=>b.Append(BitConverter.GetBytes(s.RecastSlot)));
            if(s.GuideTarget.HasValue)fields.Add(row.Slot("RecastTarget"),b=>EntityId(b,(int)s.GuideTarget.Value.Index,(int)s.GuideTarget.Value.Generation));
        }
        if(s.LesserBurrow)fields.Add(row.Slot("IsLesserBurrow"),b=>b.Write(1,1));
        if(s.TravelDurationHundredths.HasValue)fields.Add(row.Slot("Duration"),b=>b.Write(s.TravelDurationHundredths.Value,18));
        if(s.LeapDirection.HasValue)fields.Add(row.Slot("Direction"),b=>ArenaWriteDirection(b,s.LeapDirection.Value));
        if(s.HasEndpoint || !s.Update && (s.Type==1029498819 || s.Type==925881823 || s.Type==2036877811 || s.Type==245740170))
            fields.Add(row.Slot("TargetPosition"),b=>WriteDummyPosition(b,s.Endpoint));
        if(s.ParryDirection.HasValue)fields.Add(row.Slot("ParryDirection"),b=>b.Write(s.ParryDirection.Value,3));
        if(s.ParryAge.HasValue)fields.Add(row.Slot("LastParryAge"),b=>b.Write(s.ParryAge.Value,11));
        if(s.ChannelForceComplete)fields.Add(row.Slot("ChannelForceComplete"),b=>b.Write(1,1));
        if(s.SlamHit)fields.Add(row.Slot("HitPlayer"),b=>b.Write(1,1));
        if(s.ShieldStacks.HasValue)fields.Add(row.Slot("ShieldStacks"),b=>b.Write(s.ShieldStacks.Value,5));
        if(s.StoppedAge.HasValue){
            fields.Add(row.Slot("ForcedStop"),b=>b.Write(1,1));
            fields.Add(row.Slot("StoppedAge"),b=>b.Write((int)Math.Round(s.StoppedAge.Value*100),11));
        }
        if(s.ImpactEvent.HasValue) {
            var effect=s.ImpactEvent.Value;
            fields.Add(row.Slot(s.ReflectImpact?"ReflectEffectId":"MeleeEffectId"),b=>EntityId(b,(int)effect.Index,(int)effect.Generation));
        }
        if(s.Companion.HasValue) {
            var peer=s.Companion.Value;
            fields.Add(row.Slot("TravelingCompanion"),b=>EntityId(b,(int)peer.Index,(int)peer.Generation));
        }
        // These travel objects carry an included, empty component table in retail.
        bool components=s.LeapDirection.HasValue || s.Type==1629871224 || s.Ability==16920816 || s.Ability==776026463 || s.Ability==64240820;
        StateTable(entry,row.Ends,row.Skip,fields,components);AddEntry(world,entry);
    }
}
