using System;
using System.Globalization;
using MathCore;

internal sealed partial class TeamArenaWorld {
    internal const int WeakeningToxic=95572065,VampiricToxic=1178343196;
    internal sealed class ToxicRules {
        internal readonly int Ability,Projectile,Debuff,Damage,Energy,Pulses;
        internal readonly double Cast,Post,Cooldown,Offset,Range,Speed,Radius,Duration,PulseDamage,HealReduction,DamageReduction,PulseHeal;
        internal ToxicRules(int ability,Func<int,string,double> read,Func<int,string,string,double> field,Func<int,string,string> constant){
            Ability=ability;Projectile=(int)read(ability,"CastObject");Debuff=(int)read(Projectile,"ToxicVialDebuffType");
            Cast=read(ability,"CastTime");Post=read(ability,"PostCastTime");Cooldown=read(ability,"Cooldown");
            Offset=double.Parse(constant(Projectile,"SpawnOffset").Split(' ')[1],CultureInfo.InvariantCulture);
            Range=read(Projectile,"Range")-Offset;Speed=read(Projectile,"Speed");Radius=field(Projectile,"States","SpellCollisionRadius");
            Damage=(int)read(Projectile,"Damage");Energy=(int)read(Projectile,"EnergyGain");
            Duration=read(Debuff,"Duration");Pulses=(int)read(Debuff,"TickCount");PulseDamage=read(Debuff,"Damage");
            HealReduction=read(WeakeningToxic,"WeakeningToxicHealingModifier");DamageReduction=read(WeakeningToxic,"WeakeningToxicDamageModifier");
            PulseHeal=read(VampiricToxic,"VampiricToxicHealing");
        }
    }
    sealed class ToxicStatus {internal int Source,Pulses;internal double Start;internal bool Weakening,Vampiric;}
    ToxicStatus[] toxins;
    double lastToxicClock,toxicStepStart;
    double LucieDamageFactor(int source){
        double factor=revitalized[source]!=null && revitalized[source].Stimulated?1+potionRules.DamageBonus:1;
        return toxins[source]!=null && toxins[source].Weakening?factor*(1-potionRules.Toxic.DamageReduction):factor;
    }
    void ReleaseToxic(int seat,int tick,double clock){
        var r=potionRules.Toxic;var c=Potions[seat];
        c.Winding=false;c.Release=clock;c.PostEnd=clock+r.Post;c.Count=(c.Count+1)%2048;
        c.ToxicReadyAt=c.PostEnd+r.Cooldown;c.ToxicReady=tick+LeapTicks(r.Post+r.Cooldown);
        var heading=FromNative(c.Aim);
        var origin=FromNative(Movement.OriginForPeer(seat))+heading*r.Offset;
        var bolt=new ArenaBolt{Source=seat,Type=r.Projectile,Ability=r.Ability,Origin=origin,Position=origin,
            Heading=heading,Started=clock,Range=r.Range,Speed=r.Speed,Radius=r.Radius};
        bolts.Add(bolt);if(BoltCreated!=null)BoltCreated(bolt);
    }
    void HitToxic(ArenaBolt shot,int target){
        var r=potionRules.Toxic;int source=shot.Source;
        ApplyHit(source,target,r.Damage,true,r.Projectile);
        Vitals.GainEnergy(source,r.Energy);
        if(!IsAlive(target))return;
        var rites=equippedRites[source];
        toxins[target]=new ToxicStatus{Source=source,Start=toxicStepStart,Weakening=Array.IndexOf(rites,WeakeningToxic)>=0,
            Vampiric=Array.IndexOf(rites,VampiricToxic)>=0};
        if(AshkaStatus!=null)AshkaStatus(source,target,r.Debuff,r.Ability,r.Duration,Movement.OriginForPeer(target));
    }
    void AdvanceToxic(int tick,double clock){
        toxicStepStart=lastToxicClock;lastToxicClock=clock;
        var r=potionRules.Toxic;
        for(int i=0;i<toxins.Length;i++){
            var toxin=toxins[i];if(toxin==null)continue;
            while(IsAlive(i) && toxin.Pulses<r.Pulses && clock+.000001>=toxin.Start+(toxin.Pulses+1)*r.Duration/r.Pulses){
                toxin.Pulses++;
                ApplyStatusDamage(toxin.Source,i,tick,r.Debuff,r.PulseDamage);
                if(toxin.Vampiric)Vitals.Heal(toxin.Source,r.PulseHeal);
            }
            if(IsAlive(i) && toxin.Pulses<r.Pulses)continue;
            toxins[i]=null;
            if(IsAlive(i) && PotionExpired!=null)PotionExpired(r.Debuff,i);
            else if(LeapStatusEnded!=null)LeapStatusEnded(r.Debuff,i);
        }
    }
}
