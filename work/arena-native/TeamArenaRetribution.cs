using System;
using System.Collections.Generic;
using System.Linq;
using MathCore;
using Point=StockBakkoCombat.Point;
using Record=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class TeamArenaWorld {
    internal const int BindingLight=2062860382,HeadlongRush=1305500345;
    internal sealed class RetributionRules {
        internal HammerSkill Cast;
        internal int Channel,Push,Snare,Gain;
        internal double Range,DashTime,ContactRadius,Damage,BonusDamage,Heal,BonusHeal,DamageFalloff,HealFalloff,
            Radius,Angle,Delay,Duration,Post,PushRange,PushTime,SnareBase,SnarePerCharge,ExtraRange,Cooldown,SlashReduction;
        internal RetailCurve Curve;
        internal static RetributionRules Load(Dictionary<int,Record> rows,Func<int,string,double> v,int primaryObject){
            int ability=(int)v((int)ArenaChampion.Raigon,"Ability2"),dash=(int)v(ability,"CastObject"),channel=(int)v(dash,"SpellType");
            return new RetributionRules{
                Cast=new HammerSkill{Ability=ability,Object=dash,Cast=v(ability,"CastTime"),Post=v(ability,"PostCastTime"),MoveFraction=0},
                Channel=channel,Push=(int)v(channel,"KnockbackType"),Snare=(int)v(BindingLight,"SlowType"),Gain=(int)v(channel,"EnergyGain"),
                Range=v(dash,"Range"),DashTime=v(dash,"Duration"),ContactRadius=v(dash,"FakeRadius"),
                Curve=new RetailCurve(rows[dash],StockBakkoRules.Find(rows,dash,"Constants","PositionCurve")),
                Damage=v(channel,"Damage"),BonusDamage=v(channel,"BonusDamage"),Heal=v(channel,"Healing"),BonusHeal=v(channel,"BonusHealing"),
                DamageFalloff=v(channel,"DamageReductionPerHit"),HealFalloff=v(channel,"HealingReductionPerHit"),
                Radius=v(channel,"Radius"),Angle=v(channel,"Angle"),Delay=v(channel,"ImpactDelay"),Duration=v(channel,"Duration"),Post=v(channel,"ChannelPostCast"),
                PushRange=v(channel,"KnockbackRange"),PushTime=v(channel,"KnockbackDuration"),SnareBase=v(BindingLight,"SlowDuration"),
                SnarePerCharge=v(BindingLight,"SlowBonusDuration"),ExtraRange=v(HeadlongRush,"BonusRange"),Cooldown=v(ability,"Cooldown"),
                SlashReduction=v(primaryObject,"CooldownReduction")};
        }
    }
    internal sealed class RetributionCast {
        internal bool Moving,Channeling,Struck;
        internal Vector2 Origin,Endpoint,Heading;
        internal double Released,ChannelStart,LockUntil;
        internal int Ready,Charges;
    }
    internal event Action<int,int,bool> RetributionPhase;
    bool RetributionLocked(int seat){
        var cast=Swords[seat].Retribution;
        return cast!=null && (cast.Moving || cast.Channeling || sunriseClock+.000001<cast.LockUntil);
    }
    void ReleaseRetribution(int seat,int tick){
        var sword=Swords[seat];var c=sword.Retribution;var r=sword.Rules.Retribution;
        c.Moving=true;c.Released=sunriseClock;c.Struck=false;c.Charges=sword.Rage;
        c.Origin=Movement.OriginForPeer(seat);c.Heading=ToNative(sword.Aim).Normalized;
        double scale=Array.IndexOf(equippedRites[seat],HeadlongRush)>=0?1+r.ExtraRange:1;
        c.Endpoint=c.Origin+c.Heading*(float)(r.Range*scale);c.Ready=tick+LeapTicks(r.Cooldown);
        if(RetributionPhase!=null)RetributionPhase(seat,r.Cast.Object,true);
    }
    void AdvanceRetribution(int seat,int tick){
        var s=Swords[seat];var c=s.Retribution;var r=s.Rules.Retribution;
        if(!IsAlive(seat)){
            if(RetributionPhase!=null && (c.Moving || c.Channeling))RetributionPhase(seat,c.Moving?r.Cast.Object:r.Channel,false);
            c.Moving=false;c.Channeling=false;return;
        }
        if(c.Moving){
            double age=sunriseClock-c.Released;
            if(age<=.000001)return;
            // The original expires the dash before advancing movement on its last step.
            if(age+.000001<r.DashTime){
                var desired=c.Origin+(c.Endpoint-c.Origin)*(float)r.Curve.At(age/r.DashTime);
                var position=Movement.DisplaceTo(seat,desired);
                bool contact=false;
                for(int i=0;i<teams.Length;i++){
                    if(teams[i]==teams[seat] || !IsAlive(i) || Untargetable(i))continue;
                    var offset=Movement.OriginForPeer(i)-position;
                    if(Vector2.Dot(offset,c.Heading)>=0 && offset.Length()<=r.ContactRadius+Combat[i].Radius){contact=true;break;}
                }
                if(!contact && Orb!=null && Orb.Health>0){
                    var offset=Orb.Position-position;
                    contact=Vector2.Dot(offset,c.Heading)>=0 && offset.Length()<=r.ContactRadius+bakko.RuneRadius;
                }
                if(!contact && (position-desired).Length()<.04)return;
            }
            c.Moving=false;c.Channeling=true;c.ChannelStart=sunriseClock;
            if(RetributionPhase!=null){RetributionPhase(seat,r.Cast.Object,false);RetributionPhase(seat,r.Channel,true);}
        }
        if(!c.Channeling)return;
        double elapsed=sunriseClock-c.ChannelStart;
        if(!c.Struck && elapsed+.000001>=r.Delay){
            c.Struck=true;
            if(StrikeRetribution(seat,tick,c,r))s.Rage=0;
        }
        if(elapsed+.000001<r.Duration)return;
        c.Channeling=false;s.Rage=0;c.LockUntil=sunriseClock+r.Post;
        if(RetributionPhase!=null)RetributionPhase(seat,r.Channel,false);
    }
    bool StrikeRetribution(int seat,int tick,RetributionCast c,RetributionRules r){
        var origin=Movement.OriginForPeer(seat);var direction=FromNative(c.Heading);
        Func<Vector2,double,bool> touches=(pos,radius)=>StockBakkoCombat.SectorHit(FromNative(origin),direction,FromNative(pos),radius,r.Angle,r.Radius,Combat.Terrain);
        var contacts=new List<KeyValuePair<double,int>>();
        for(int i=0;i<teams.Length;i++)
            if(teams[i]!=teams[seat] && IsAlive(i) && !Untargetable(i) && touches(Movement.OriginForPeer(i),Combat[i].Radius))
                contacts.Add(new KeyValuePair<double,int>((Movement.OriginForPeer(i)-origin).Length(),i));
        if(Orb!=null && Orb.Health>0 && touches(Orb.Position,bakko.RuneRadius))
            contacts.Add(new KeyValuePair<double,int>((Orb.Position-origin).Length(),-1));
        int hits=0;
        foreach(var contact in contacts.OrderBy(p=>p.Key)){
            double damage=(r.Damage+c.Charges*r.BonusDamage)*Math.Pow(1-r.DamageFalloff,hits);
            double heal=(r.Heal+c.Charges*r.BonusHeal)*Math.Pow(1-r.HealFalloff,hits);
            int target=contact.Value;
            if(target<0){
                PushOrb(seat,r.Cast.Ability,r.Push,direction,damage,sunriseClock,r.PushRange,r.PushTime);
                DamageOrb(seat,damage);
            }
            else{
                if(BlockMelee(seat,target))continue;
                ApplyHit(seat,target,damage,true,r.Channel);Vitals.GainEnergy(seat,r.Gain);
                if(IsAlive(target)){
                    var pos=Movement.OriginForPeer(target);var radial=pos-origin;
                    var push=pos+(radial.LengthSquared()>.00001?radial.Normalized:c.Heading)*(float)r.PushRange;
                    leapKnockbacks[target]=new LeapKnockback{Start=tick,End=tick+LeapTicks(r.PushTime),Origin=pos,Endpoint=push,DurationSeconds=r.PushTime,AllowCast=true};
                    if(AshkaStatus!=null)AshkaStatus(seat,target,r.Push,r.Cast.Ability,r.PushTime,push);
                    if(Array.IndexOf(equippedRites[seat],BindingLight)>=0){
                        double time=r.SnareBase+c.Charges*r.SnarePerCharge;
                        royalSlowDuration[target]=time;royalSlowEnd[target]=sunriseClock+time;
                        if(AshkaStatus!=null)AshkaStatus(seat,target,r.Snare,r.Cast.Ability,time,pos);
                    }
                }
            }
            if(weakenExpires[seat]>sunriseClock)heal*=1-weakenFactors[seat];
            Vitals.Heal(seat,heal);hits++;
        }
        return hits>0;
    }
}
