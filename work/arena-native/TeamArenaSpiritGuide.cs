using System;
using MathCore;

internal sealed partial class TeamArenaWorld
{
    internal sealed class GuideRules {
        public int Ability,Projectile,Recast,Travel,Anchor,Energy,Push;
        public double Cast,Post,Cooldown,Speed,Range,Radius,Heal,Damage,Knockback,KnockbackTime,BonusDamage,BonusPush;
        public double Window,RecastTime,RecastPost,TravelSpeed,TravelRange,StopShort,CastSpeed;
        public static GuideRules Load(int hero,Func<int,string,string,double> read,Func<int,string,double> val){
            int a=(int)val(hero,"Ability3"),p=(int)val(a,"CastObject"),r=(int)val(p,"RecastAbility"),v=(int)val(r,"CastObject");
            return new GuideRules{Ability=a,Projectile=p,Recast=r,Travel=v,Anchor=(int)val(p,"RecastBuff"),Energy=(int)val(p,"EnergyGain"),
                Push=(int)val(p,"KnockbackType"),Cast=val(a,"CastTime"),Post=val(a,"PostCastTime"),Cooldown=val(a,"Cooldown"),
                CastSpeed=val(a,"MoveSpeedFractionCasting"),Speed=val(p,"Speed"),Range=val(p,"Range"),Radius=read(p,"States","Radius"),
                Heal=val(p,"Healing"),Damage=val(p,"Damage"),Knockback=val(p,"KnockbackRange"),KnockbackTime=val(p,"KnockbackDuration"),
                BonusDamage=val(GhostlyStrikeRite,"BonusDamage"),BonusPush=val(GhostlyStrikeRite,"KnockbackBonus"),
                Window=val(p,"RecastDuration"),RecastTime=val(r,"CastTime"),RecastPost=val(r,"PostCastTime"),
                TravelRange=val(v,"MaxRange"),TravelSpeed=val(v,"MaxRange")/val(v,"Duration"),StopShort=val(v,"TargetOffsetDistance")};
        }
    }
    internal sealed class GuideState {
        public int Ready,AnchorUntil,Target=-1;
        public ImageBody Image;
        public ArenaOrb OrbTarget;
        public Vector2 Impact,Origin,Destination,InitialEndpoint;
        public double Start,Seconds,InitialSeconds;
        public bool Travelling,FirstStep;
        public bool Available(int tick){return tick<AnchorUntil;}
    }
    internal bool GuideTravelling(int seat){return Souls!=null && Souls[seat]!=null && Souls[seat].Guide.Travelling;}
    internal event Action<int> GuideAnchored,GuideDeparted,GuideTravelUpdated;
    internal event Action<int> GuideAnchorEnded,GuideLanded;
    void ReleaseGuide(int seat,int tick,double clock){
        var c=Souls[seat];var g=c.Guide;var r=soulRules.Guide;
        c.Winding=false;
        var position=Movement.OriginForPeer(seat);
        if(c.Active==SoulCast.Spell.Guide){
            g.Ready=tick+LeapTicks(r.Cooldown);c.PostUntil=clock+r.Post;
            var shot=new ArenaBolt{Source=seat,Type=r.Projectile,Ability=r.Ability,Origin=FromNative(position),Position=FromNative(position),
                Heading=FromNative(c.Heading),Started=clock,Speed=r.Speed,Range=r.Range,Radius=r.Radius};
            bolts.Add(shot);if(BoltCreated!=null)BoltCreated(shot);
            return;
        }
        if(!g.Available(tick))return;
        g.AnchorUntil=0;if(GuideAnchorEnded!=null)GuideAnchorEnded(seat);
        // The retail travel object starts with the default world target (0,0). Its first
        // actor step uses that duration, then it publishes the duration of the locked path.
        double radius=position.Length(),initialDistance=Math.Min(radius,r.TravelRange);
        g.InitialEndpoint=radius>r.TravelRange?position*(float)(1-initialDistance/radius):new Vector2();
        g.InitialSeconds=initialDistance/r.TravelSpeed;g.FirstStep=true;
        g.Origin=position;g.Start=clock;g.Travelling=true;c.PostUntil=clock+r.RecastPost;
        if(GuideDeparted!=null)GuideDeparted(seat);
    }
    void AdvanceGuides(int tick,double clock,bool afterWalking=false){
        for(int seat=0;seat<Souls.Length;seat++){
            if(Souls[seat]==null)continue;
            var g=Souls[seat].Guide;
            if(!afterWalking && g.AnchorUntil!=0 && (!IsAlive(seat) || tick>=g.AnchorUntil)){
                g.AnchorUntil=0;if(GuideAnchorEnded!=null)GuideAnchorEnded(seat);
            }
            if(!g.Travelling || g.FirstStep!=afterWalking || clock<=g.Start)continue;
            if(g.FirstStep){
                var target=g.Target>=0 && IsAlive(g.Target)?Movement.OriginForPeer(g.Target):g.Impact;
                if(g.Image!=null && g.Image.Health>0)target=Mirrors[g.Image.Owner].Prestige.Position;
                if(g.OrbTarget!=null && g.OrbTarget==Orb && Orb.Health>0)target=Orb.Position;
                var delta=target-g.Origin;double length=delta.Length();
                g.Destination=g.Origin+delta*(float)(length>0?Math.Max(0,length-soulRules.Guide.StopShort)/length:0);
                g.Seconds=(g.Destination-g.Origin).Length()/soulRules.Guide.TravelSpeed;
            }
            double elapsed=clock-g.Start;
            double duration=g.FirstStep?g.InitialSeconds:g.Seconds;
            if(IsAlive(seat))Movement.AdvanceFlight(seat,g.Origin,g.Destination,duration>0?(float)(elapsed/duration):1);
            if(g.FirstStep){
                g.FirstStep=false;
                if(IsAlive(seat) && elapsed<g.Seconds && GuideTravelUpdated!=null)GuideTravelUpdated(seat);
            }
            if(IsAlive(seat) && elapsed<g.Seconds)continue;
            g.Travelling=false;if(GuideLanded!=null)GuideLanded(seat);
        }
    }
    void GuideContact(ArenaBolt shot,int victim,ImageBody image,int tick,StockBakkoCombat.Point anchorPosition){
        int source=shot.Source;var r=soulRules.Guide;
        bool bonus=Array.IndexOf(equippedRites[source],GhostlyStrikeRite)>=0;
        double damage=r.Damage+(bonus?r.BonusDamage:0);
        if(shot.OrbTarget!=null)HitOrb(shot,damage,sunriseClock,r.Knockback*(bonus?1+r.BonusPush:1),r.KnockbackTime);
        else if(image!=null)ChangeImageHealth(image,teams[source]==teams[image.Owner]?r.Heal:-damage);
        else if(victim>=0){
            if(teams[victim]==teams[source]){
                double healed=Vitals.Heal(victim,r.Heal);
                Vitals.GainEnergy(source,(int)Math.Floor(r.Energy*healed/r.Heal+.000001));
            }else{
                ApplyHit(source,victim,damage,true,r.Projectile);Vitals.GainEnergy(source,r.Energy);
                AshkaKnockback(source,victim,ToNative(shot.Heading),r.Push,r.Ability,r.Knockback*(bonus?1+r.BonusPush:1),r.KnockbackTime);
            }
        }
        if(Souls[source]==null || !IsAlive(source))return;
        var g=Souls[source].Guide;
        g.Target=victim;g.Image=image;g.OrbTarget=shot.OrbTarget;g.Impact=ToNative(anchorPosition);
        g.AnchorUntil=tick+LeapTicks(r.Window);
        if(GuideAnchored!=null)GuideAnchored(source);
    }
}
