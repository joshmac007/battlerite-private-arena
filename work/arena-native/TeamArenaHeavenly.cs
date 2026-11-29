using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Gameplay;
using MathCore;
using Point=StockBakkoCombat.Point;
using Record=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class TeamArenaWorld {
    internal const int RoyalDescent=674446208,OverflowingPower=949987667;
    internal sealed class RetailCurve {
        readonly Record[] nodes;
        internal RetailCurve(Record definition,string guid){
            var curve=((List<object>)definition["Curves"]).Cast<Record>().Single(c=>(string)c["GUID"]==guid);
            nodes=((List<object>)curve["Nodes"]).Cast<Record>().ToArray();
        }
        static double Value(Record n,string name){return Convert.ToDouble(n[name],CultureInfo.InvariantCulture);}
        internal double At(double x){
            if(x<=Value(nodes[0],"X"))return Value(nodes[0],"Y");
            for(int i=1;i<nodes.Length;i++){
                var a=nodes[i-1];var b=nodes[i];double end=Value(b,"X");
                if(x>end)continue;
                double width=end-Value(a,"X"),t=(x-Value(a,"X"))/width,u=1-t;
                return u*u*(1+2*t)*Value(a,"Y")+t*u*u*width*Value(a,"OutSlope")+
                    t*t*(3-2*t)*Value(b,"Y")-t*t*u*width*Value(b,"InSlope");
            }
            return Value(nodes.Last(),"Y");
        }
    }
    internal sealed class HeavenlyRules {
        internal StockBakkoRules.LeapSkill Leap;
        internal int Gain,BonusDamage,Snare,FirstBuff,SecondBuff,MaxCharges;
        internal double MinRange,StrikeRadius,SnareDuration,Slow;
        internal RetailCurve Position;
        internal HammerSkill FirstWind,SecondWind,ActivateWind;
        internal int WindCost,ChargesOnActivation;
        internal int FirstProjectile,SecondProjectile;
        internal double WaveRange,WaveSpeed,WaveRadius,MapRadius,WaveDamage,WaveHealing,DamageFalloff,HealFalloff,SelfHeal;
        internal static HeavenlyRules Load(Dictionary<int,Record> rows,Func<int,string,double> v,Func<int,HammerSkill> melee){
            Func<int,string,double> state=(id,key)=>double.Parse(StockBakkoRules.Find(rows,id,"States",key),CultureInfo.InvariantCulture);
            int ability=(int)v((int)ArenaChampion.Raigon,"Ability3"),effect=(int)v(ability,"CastObject");
            int ex=(int)v((int)v((int)ArenaChampion.Raigon,"Ability1"),"EXAbility"),activation=(int)v(ex,"CastObject");
            int buff=(int)v(OverflowingPower,"SlashingWaveBuff");
            var first=melee((int)v(buff,"PrimaryAttack"));int secondBuff=(int)v(first.Object,"BuffAdded");
            var second=melee((int)v(secondBuff,"PrimaryAttack"));int shot=(int)v(first.Object,"CastProjectile");
            int slow=(int)v(RoyalDescent,"SlowType");
            return new HeavenlyRules{Leap=new StockBakkoRules.LeapSkill{Ability=ability,Object=effect,
                    Cast=v(ability,"CastTime"),Cooldown=v(ability,"Cooldown"),Recovery=v(ability,"PostCastTime"),Range=v(effect,"MaxRange"),
                    Flight=v(effect,"Duration"),Wait=v(effect,"PostWaitTime"),Damage=(int)v(effect,"Damage"),Radius=v(effect,"Range")},
                Position=new RetailCurve(rows[effect],StockBakkoRules.Find(rows,effect,"Constants","PositionCurve")),
                MinRange=v(effect,"MinRange"),StrikeRadius=v(effect,"Radius"),Gain=(int)v(effect,"EnergyGain"),BonusDamage=(int)v(RoyalDescent,"RoyalDescentBonusDamage"),
                Snare=slow,SnareDuration=v(RoyalDescent,"SlowDuration"),Slow=v(slow,"SlowFactor"),
                FirstBuff=buff,SecondBuff=secondBuff,MaxCharges=(int)v(buff,"MaxCharges"),FirstWind=first,SecondWind=second,
                ActivateWind=new HammerSkill{Ability=ex,Object=activation,Cast=v(ex,"CastTime"),Post=v(ex,"PostCastTime"),MoveFraction=v(ex,"MoveSpeedFractionCasting")},
                WindCost=(int)v(ex,"EnergyCost"),ChargesOnActivation=(int)v(activation,"Charges"),
                FirstProjectile=shot,SecondProjectile=(int)v(second.Object,"CastProjectile"),SelfHeal=v(first.Object,"Healing"),
                WaveRange=v(shot,"Range"),WaveSpeed=v(shot,"Speed"),WaveRadius=state(shot,"Radius"),MapRadius=state(shot,"SpellCollisionRadius"),
                WaveDamage=v(shot,"Damage"),WaveHealing=v(shot,"Healing"),DamageFalloff=v(shot,"DamageReduction"),HealFalloff=v(shot,"HealingReduction")};
        }
    }
    internal sealed class HeavenlyCast {
        internal double Started,Released,NextCast;
        internal bool Recovering,SecondWind;
        internal int Charges;
    }
    double[] royalSlowEnd,royalSlowDuration;
    internal event Action<int,int,int,bool> WindBuff;
    internal bool RouteHeavenly(int seat,int tick,double previous,NativeTrainingInput input){
        var leap=Leaps[seat];var sword=Swords[seat];var h=sword.Heavenly;
        if(leap.Flying || h.Recovering)return true;
        if(leap.Winding){AimSearing(leap,input);return true;}
        if(sword.Skill==sword.Rules.Heavenly.ActivateWind && (sword.Winding || sunriseClock+.000001<sword.PostUntil))return true;
        if((input.Pressed&InputFlags.Ability3)==0 || sunriseClock<h.NextCast)return false;
        leap.Range=(float)swordRules.Heavenly.Leap.Range;
        if(!AimSearing(leap,input))return false;
        leap.Skill=swordRules.Heavenly.Leap;leap.Winding=true;h.Started=previous;
        sword.Winding=false;sword.PostUntil=0;return true;
    }
    void AdvanceHeavenly(int seat,int tick,LeapCast leap){
        var sword=Swords[seat];var h=sword.Heavenly;var r=sword.Rules.Heavenly;var skill=r.Leap;
        if(leap.Winding && sunriseClock+.000001>=h.Started+skill.Cast){
            leap.Winding=false;leap.Flying=true;leap.Release=tick;h.Released=sunriseClock;
            h.NextCast=sunriseClock+skill.Cooldown;leap.Ready=tick+LeapTicks(skill.Cooldown);
            leap.Origin=Movement.OriginForPeer(seat);
            float range=(float)Math.Max(r.MinRange,Math.Min(skill.Range,leap.Range));
            leap.Endpoint=Movement.TravelEndpoint(seat,leap.Origin+leap.Direction*range);
            leap.Finish=tick+LeapTicks(skill.Flight+skill.Wait);sword.Count=(sword.Count+1)%2048;
            if(LeapStatus!=null)LeapStatus(seat,seat,skill.Object,skill.Ability,leap.Finish-tick,skill.Flight,leap.Endpoint,leap.Direction);
        }
        double age=sunriseClock-h.Released;
        if(leap.Flying){
            Movement.AdvanceFlight(seat,leap.Origin,leap.Endpoint,(float)r.Position.At(age/skill.Flight));
            if(age+.000001<skill.Flight)return;
            leap.Flying=false;h.Recovering=true;leap.Land=tick;
            LandHeavenly(seat,tick,leap.Endpoint);
        }
        if(h.Recovering && age+.000001>=skill.Flight+skill.Wait){
            h.Recovering=false;leap.Finish=tick;
            if(LeapStatusEnded!=null)LeapStatusEnded(skill.Object,seat);
        }
    }
    void LandHeavenly(int seat,int tick,Vector2 center){
        var r=swordRules.Heavenly;bool royal=Array.IndexOf(equippedRites[seat],RoyalDescent)>=0;
        bool hit=false;int damage=r.Leap.Damage+(royal?r.BonusDamage:0);
        var start=FromNative(center);var heading=FromNative(Leaps[seat].Direction);
        for(int target=0;target<teams.Length;target++){
            if(teams[seat]==teams[target] || !IsAlive(target) || Untargetable(target))continue;
            var offset=Movement.OriginForPeer(target)-center;float range=offset.Length();
            if(double.IsInfinity(StockBakkoDefense.Contact(start,heading,r.Leap.Radius,r.StrikeRadius+Combat[target].Radius,FromNative(Movement.OriginForPeer(target)))))continue;
            if(range>.001 && Movement.WallDistance(center,offset.Normalized,range)<range-Combat[target].Radius)continue;
            if(BlockMelee(seat,target))continue;
            hit=true;ApplyHit(seat,target,damage,true,r.Leap.Object);
            if(royal && IsAlive(target) && husks[target]==null){
                royalSlowDuration[target]=r.SnareDuration;royalSlowEnd[target]=sunriseClock+r.SnareDuration;
                if(AshkaStatus!=null)AshkaStatus(seat,target,r.Snare,r.Leap.Ability,r.SnareDuration,Movement.OriginForPeer(target));
            }
        }
        bool orbHit=Orb!=null && Orb.Health>0 && !double.IsInfinity(StockBakkoDefense.Contact(start,heading,r.Leap.Radius,r.StrikeRadius+bakko.RuneRadius,FromNative(Orb.Position)));
        if(orbHit)DamageOrb(seat,damage);
        if(!hit && !orbHit)return;
        if(hit)Vitals.GainEnergy(seat,r.Gain);
        if(Array.IndexOf(equippedRites[seat],OverflowingPower)>=0)GrantWind(seat,r.Leap.Ability);
    }
    void GrantWind(int seat,int ability){
        var h=Swords[seat].Heavenly;var r=swordRules.Heavenly;
        if(h.Charges++==0){h.SecondWind=false;if(WindBuff!=null)WindBuff(seat,r.FirstBuff,ability,true);}
        h.Charges=Math.Min(h.Charges,r.MaxCharges);
    }
    internal sealed class WindShot {
        internal int Owner,Source,Type,Ability,LaunchTick;
        internal double Started,Travel,Range;
        internal Point Start,Heading;
        internal readonly List<int> Hits=new List<int>();
    }
    readonly List<WindShot> windShots=new List<WindShot>();
    internal event Action<WindShot> WindLaunch,WindHits,WindEnd;
    internal event Action<WindShot,StockBakkoDefense.Reflect,double> WindReflect;
    void ConsumeWind(int seat,int tick,HammerSkill skill,int target){
        var r=swordRules.Heavenly;var h=Swords[seat].Heavenly;
        if(WindBuff!=null)WindBuff(seat,h.SecondWind?r.SecondBuff:r.FirstBuff,skill.Ability,false);
        h.Charges--;h.SecondWind=!h.SecondWind;
        if(h.Charges>0 && WindBuff!=null)WindBuff(seat,h.SecondWind?r.SecondBuff:r.FirstBuff,skill.Ability,true);
        var wave=new WindShot{Owner=seat,Source=seat,Type=skill==r.FirstWind?r.FirstProjectile:r.SecondProjectile,
            Ability=skill.Ability,LaunchTick=tick+1,Heading=Swords[seat].Aim,Range=r.WaveRange};
        if(target>=0)wave.Hits.Add(target);
        windShots.Add(wave);
    }
    void AdvanceWinds(int tick){
        var r=swordRules.Heavenly;
        for(int i=windShots.Count-1;i>=0;i--){
            var s=windShots[i];if(tick<s.LaunchTick)continue;
            if(tick==s.LaunchTick){
                s.Start=FromNative(Movement.OriginForPeer(s.Source));s.Started=sunriseClock;
                if(WindLaunch!=null)WindLaunch(s);continue;
            }
            double along=Math.Min(s.Range,(sunriseClock-s.Started)*r.WaveSpeed),span=along-s.Travel;
            if(span<=0)continue;
            var from=s.Start+s.Heading*s.Travel;Vector2 normal;
            double wall=Movement.ProjectileWallDistance(ToNative(from),ToNative(s.Heading),(float)span,(float)r.MapRadius,out normal);
            var guard=ProbeShields(s.Source,from,s.Heading,span,r.WaveRadius);
            double limit=guard==null?wall:Math.Min(wall,guard.Along);
            var hits=new List<KeyValuePair<double,int>>();
            for(int other=0;other<teams.Length;other++){
                if(teams[other]==teams[s.Source] || !IsAlive(other) || Untargetable(other) || s.Hits.Contains(other))continue;
                double dist=StockBakkoDefense.Contact(from,s.Heading,span,r.WaveRadius+Combat[other].Radius,FromNative(Movement.OriginForPeer(other)));
                if(dist<limit)hits.Add(new KeyValuePair<double,int>(dist,other));
            }
            foreach(var contact in hits.OrderBy(hit=>hit.Key)){
                int other=contact.Value;
                ApplyHit(s.Source,other,r.WaveDamage*Math.Pow(1-r.DamageFalloff,s.Hits.Count),true,s.Type);
                Vitals.Heal(s.Source,r.WaveHealing*Math.Pow(1-r.HealFalloff,s.Hits.Count));
                s.Hits.Add(other);
            }
            if(hits.Count>0 && WindHits!=null)WindHits(s);
            if(guard!=null && guard.Along<wall && guard.Absorb==null){
                if(guard.OnContact!=null)guard.OnContact();
                s.Range-=s.Travel+guard.Along;s.Travel=0;s.Start=guard.Start;s.Heading=guard.Heading;s.Source=guard.Peer;s.Hits.Clear();
                if(WindReflect!=null)WindReflect(s,guard,sunriseClock-s.Started);
                s.Started=sunriseClock;if(s.Range>.00001)continue;
            }else if(guard!=null && guard.Along<wall)guard.Absorb();
            else if(wall>span && along<s.Range){s.Travel=along;continue;}
            if(WindEnd!=null)WindEnd(s);windShots.RemoveAt(i);
        }
    }
}
