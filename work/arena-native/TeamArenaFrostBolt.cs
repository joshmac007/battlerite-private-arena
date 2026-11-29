using System;
using System.Globalization;
using System.IO;
using Gameplay;
using MathCore;

internal sealed partial class TeamArenaWorld {
    internal sealed class FrostBoltRules {
        internal int First,Second,Projectile,Damage,Energy,Health;
        internal double Cast,Post,Cooldown,Reset,Range,Offset,Speed,Radius,MapCollision,MoveScale,MoveIn,MoveOut;
        internal float WalkSpeed,MapRadius,Body;
        internal int Lance,LanceProjectile,LanceDamage,LanceBonus,LanceEnergy,BoltBonus,Chill;
        internal double LanceCast,LancePost,LanceCooldown,LanceRange,LanceSpeed,LanceRadius,LanceMapRadius,LanceMove,LanceMoveIn,LanceMoveOut;
        internal double BoltFrost,LanceFrost,Decay,DecayDelay,MaxFrost,MaxSlow;
        internal RetailCurve SlowCurve;
        internal PrismRules Prism;
        internal FlashRules Flash;

        internal static FrostBoltRules Load(string game){
            var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
            Func<int,string,string,double> value=(id,group,key)=>double.Parse(StockBakkoRules.Find(rows,id,group,key),CultureInfo.InvariantCulture);
            Func<int,string,double> constant=(id,key)=>value(id,"Constants",key);
            int hero=(int)ArenaChampion.Alysia,first=(int)constant(hero,"Ability1"),second=(int)constant(first,"AbilityNext");
            int shot=(int)constant(first,"CastObject");
            if((int)constant(second,"AbilityNext")!=first || (int)constant(second,"CastObject")!=shot)
                throw new InvalidDataException("Unexpected Frost Bolt chain");
            var offset=StockBakkoRules.Find(rows,shot,"Constants","SpawnOffset").Split(' ');
            double forward=double.Parse(offset[1],CultureInfo.InvariantCulture);
            int lance=(int)constant(hero,"Ability2"),spear=(int)constant(lance,"CastObject"),chill=(int)constant(spear,"DebuffType");
            return new FrostBoltRules{First=first,Second=second,Projectile=shot,Damage=(int)constant(shot,"Damage"),Energy=(int)constant(shot,"EnergyGain"),
                Lance=lance,LanceProjectile=spear,LanceDamage=(int)constant(spear,"Damage"),LanceBonus=(int)constant(spear,"FrostDamageBonus"),LanceEnergy=(int)constant(spear,"EnergyGain"),
                LanceCast=constant(lance,"CastTime"),LancePost=constant(lance,"PostCastTime"),LanceCooldown=constant(lance,"Cooldown"),LanceRange=constant(spear,"Range"),
                LanceSpeed=constant(spear,"Speed"),LanceRadius=value(spear,"States","Radius"),LanceMapRadius=value(spear,"States","MapCollisionRadius"),
                LanceMove=constant(lance,"MoveSpeedFractionCasting"),LanceMoveIn=constant(lance,"MoveSpeedFractionInDuration"),LanceMoveOut=constant(lance,"MoveSpeedFractionOutDuration"),
                Prism=new PrismRules((int)constant(hero,"Ability4"),constant),
                Flash=new FlashRules((int)constant(hero,"Ability5"),constant),
                Chill=chill,BoltBonus=(int)constant(shot,"BonusDamage"),BoltFrost=constant(shot,"Frost"),LanceFrost=constant(spear,"Frost"),
                Decay=constant(chill,"FrostDecay"),DecayDelay=constant(chill,"FrostDecayDelay"),MaxFrost=constant(chill,"MaxFrost"),MaxSlow=constant(chill,"MaxSlow"),
                SlowCurve=new RetailCurve(rows[chill],StockBakkoRules.Find(rows,chill,"Constants","SlowCurve")),
                Cast=constant(first,"CastTime"),Post=constant(first,"PostCastTime"),Cooldown=constant(first,"Cooldown"),Reset=constant(first,"AbilityResetTime"),
                Range=constant(shot,"Range")-forward,Offset=forward,Speed=constant(shot,"Speed"),Radius=value(shot,"States","Radius"),MapCollision=value(shot,"States","MapCollisionRadius"),
                MoveScale=constant(first,"MoveSpeedFractionCasting"),MoveIn=constant(first,"MoveSpeedFractionInDuration"),MoveOut=constant(first,"MoveSpeedFractionOutDuration"),
                Health=(int)value(hero,"States","MaxHealth"),WalkSpeed=(float)value(hero,"States","MovementSpeed"),Body=(float)value(hero,"States","SpellCollisionRadius"),
                MapRadius=(float)value(hero,"States","MapCollisionRadius")};
        }
    }
    internal sealed class FrostCast {
        internal int Ability,LastReleaseAbility,Count,ReadyTick,LanceReadyTick;
        internal int PrismTarget,PrismReadyTick;
        internal double PrismReadyAt;
        internal double FlashReadyAt,AimLength;internal int FlashReadyTick;
        internal Vector2 GroundAim=new Vector2(1,0);
        internal bool Winding;
        internal double Start,Release,ReadyAt,ResetAt,Clock,LanceReadyAt,PostEnd,CastRate;
        internal Vector2 Aim=new Vector2(1,0);
        internal double Elapsed {get{return Winding?(Clock-Start)*CastRate:Clock-Release;}}
        // The stock actor field drops fractional centiseconds during windup and recovery.
        internal double DisplayElapsed {get{return Math.Floor(Math.Max(0,Elapsed)*100+.000001)/100;}}
        internal bool Recovering {get{return !Winding && Release>0 && Clock+.000001<PostEnd;}}
        internal int Selected(FrostBoltRules r){return LastReleaseAbility==r.First && Clock<ResetAt?r.Second:r.First;}
    }
    internal FrostCast[] Frost;
    readonly FrostBoltRules frostRules;

    void FrostInput(int seat,int tick,double clock){
        var c=Frost[seat];double prior=c.Clock;c.Clock=clock;
        if(!IsAlive(seat) || !CanAct(seat,tick)){c.Winding=false;return;}
        foreach(var sample in input[seat]){
            var aim=sample.CursorDirection;
            if(!(aim.LengthSquared()>.00001f) || float.IsInfinity(aim.LengthSquared()))aim=sample.Direction;
            if(aim.LengthSquared()>.00001f && !float.IsInfinity(aim.LengthSquared()))c.Aim=aim.Normalized;
            if(sample.Direction.LengthSquared()>.00001f && !float.IsInfinity(sample.Direction.LengthSquared()))c.GroundAim=sample.Direction.Normalized;
            if(sample.HasAimLength && !float.IsNaN(sample.AimLength))c.AimLength=Math.Max(0,sample.AimLength);
            if((sample.Pressed&InputFlags.Interrupt)!=0){c.Winding=false;continue;}
            var keys=sample.Pressed|sample.Held;
            if((keys&(InputFlags.Ability4|InputFlags.EX))==InputFlags.Ability4 && c.Clock+.000001>=c.PrismReadyAt &&
               !(c.Winding && c.Ability==frostRules.Prism.Ability)){
                c.Ability=frostRules.Prism.Ability;c.Winding=true;c.Start=prior;c.CastRate=2;
                c.PrismTarget=RealmRecipient(seat,sample);c.Count=(c.Count+1)%2048;
                continue;
            }
            if(c.Winding || clock+.000001<c.PostEnd || (keys&InputFlags.EX)!=0)continue;
            if((keys&InputFlags.Ability5)!=0 && clock+.000001>=c.FlashReadyAt){
                c.Ability=frostRules.Flash.Ability;c.CastRate=1.18;c.Start=prior;c.Winding=true;c.Count=(c.Count+1)%2048;
                continue;
            }
            bool lance=(keys&InputFlags.Ability2)!=0 && clock+.000001>=c.LanceReadyAt;
            if(!lance && ((keys&InputFlags.Ability1)==0 || clock+.000001<c.ReadyAt))continue;
            c.Ability=lance?frostRules.Lance:c.Selected(frostRules);
            // Approximate the public v410 cast clock. Individual retail casts vary slightly.
            c.CastRate=lance?1.086:1.16;c.Winding=true;
            c.Start=Math.Max(prior,Math.Max(c.PostEnd,lance?c.LanceReadyAt:c.ReadyAt));
            c.Count=(c.Count+1)%2048;
        }
    }
    float FrostMove(int seat){
        var c=Frost[seat];var r=frostRules;
        if(c.Ability==r.Prism.Ability)return 1;
        bool lance=c.Ability==r.Lance,flash=c.Ability==r.Flash.Ability;double scale=flash?r.Flash.Move:lance?r.LanceMove:r.MoveScale;
        if(c.Winding)return (float)(1-(1-scale)*Math.Min(1,(c.Clock-c.Start)/(flash?r.Flash.MoveIn:lance?r.LanceMoveIn:r.MoveIn)));
        if(c.Release<=0)return 1;
        return (float)(scale+(1-scale)*Math.Min(1,Math.Max(0,c.Clock-c.Release)/(flash?r.Flash.MoveOut:lance?r.LanceMoveOut:r.MoveOut)));
    }
    void ReleaseFrost(int seat,int tick){
        var c=Frost[seat];var r=frostRules;
        if(c.Ability==r.Flash.Ability){
            if(c.Winding && c.Elapsed+.000001>=r.Flash.Cast)ReleaseStar(seat,tick);
            return;
        }
        if(c.Ability==r.Prism.Ability){
            if(c.Winding && c.Elapsed+.000001>=r.Prism.Cast)ReleasePrism(seat,tick);
            return;
        }
        bool lance=c.Ability==r.Lance;
        if(!c.Winding || c.Elapsed+.000001<(lance?r.LanceCast:r.Cast))return;
        c.Winding=false;c.Release=c.Clock;c.PostEnd=c.Clock+(lance?r.LancePost:r.Post);
        if(lance){c.LanceReadyAt=c.PostEnd+r.LanceCooldown;c.LanceReadyTick=tick+LeapTicks(r.LancePost+r.LanceCooldown);}
        else{c.LastReleaseAbility=c.Ability;c.ReadyAt=c.PostEnd+r.Cooldown;c.ReadyTick=tick+LeapTicks(r.Post+r.Cooldown);c.ResetAt=c.Clock+r.Reset;}
        var heading=FromNative(c.Aim);
        var origin=FromNative(Movement.OriginForPeer(seat))+heading*(lance?0:r.Offset);
        var bolt=new ArenaBolt{Source=seat,Ability=c.Ability,Type=lance?r.LanceProjectile:r.Projectile,Position=origin,Origin=origin,Heading=heading,
            Started=c.Clock,Range=lance?r.LanceRange:r.Range,Speed=lance?r.LanceSpeed:r.Speed,Radius=lance?r.LanceRadius:r.Radius};
        bolts.Add(bolt);if(BoltCreated!=null)BoltCreated(bolt);
    }
    internal sealed class ChillState {
        internal int Source,Ability;
        internal double Factor,LastHit,Previous;
        internal bool Published;
        internal void Add(double clock,double amount){Factor+=amount;LastHit=Previous=clock;}
        internal void Advance(FrostBoltRules r,double clock){
            Factor=Math.Min(Factor,r.MaxFrost);
            if(Previous+.000001>=LastHit+r.DecayDelay)Factor=Math.Max(0,Factor-r.Decay*(clock-Previous));
            Previous=clock;
        }
    }
    ChillState[] chills;
    bool[] hadChill;
    internal event Action<int,ChillState,bool> ChillChanged;
    internal event Action<int> ChillEnded;
    internal double ChillSlow(int seat){var c=chills[seat];return c==null?0:frostRules.MaxSlow*frostRules.SlowCurve.At(Math.Min(c.Factor,frostRules.MaxFrost));}
    internal bool HadChill(int seat){return hadChill[seat];}
    void EndChill(int seat){
        if(chills[seat]==null)return;
        chills[seat]=null;if(ChillEnded!=null)ChillEnded(seat);
    }
    void ResetChill(){
        if(chills!=null)for(int i=0;i<chills.Length;i++)EndChill(i);
        chills=new ChillState[teams.Length];hadChill=new bool[teams.Length];
    }
    void AdvanceChill(double clock){
        for(int i=0;i<chills.Length;i++){
            var c=chills[i];if(c==null)continue;
            c.Advance(frostRules,clock);
            if(!IsAlive(i) || c.Factor<.000001)EndChill(i);

        }
    }
    void PublishChill(){
        if(ChillChanged==null)return;
        for(int i=0;i<chills.Length;i++){
            var c=chills[i];if(c==null)continue;
            ChillChanged(i,c,!c.Published);c.Published=true;
        }
    }
    void FrostImpact(ArenaBolt bolt,int target,bool lance,double clock){
        var r=frostRules;var c=chills[target];
        int amount=lance?r.LanceDamage:r.Damage;
        if(c!=null)amount+=lance?r.LanceBonus:r.BoltBonus;
        ApplyHit(bolt.Source,target,amount,true,bolt.Type);
        Vitals.GainEnergy(bolt.Source,lance?r.LanceEnergy:r.Energy);
        if(!IsAlive(target) || husks[target]!=null || !lance && c==null)return;
        AddChill(bolt.Source,target,bolt.Ability,lance?r.LanceFrost:r.BoltFrost,clock);
    }
    void AddChill(int source,int target,int ability,double amount,double clock){
        if(IsFrozen(target))return;
        var c=chills[target];
        if(c==null)c=chills[target]=new ChillState{Source=source,Ability=ability};
        c.Add(clock,amount);hadChill[target]=true;
    }
}
