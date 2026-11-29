using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Gameplay;
using MathCore;

internal sealed partial class TeamArenaWorld
{
    internal const int SpiritWalkerRite=2074038071;
    internal const int GhostlyStrikeRite=849902099;
    internal sealed class SoulRules
    {
        internal sealed class PixieRules {
            public int Ability,Effect,Bolt,Cost;
            public double Cast,Post,Cooldown,Duration,Range,PlacementRadius,Follow,StopDistance,Damage,Heal,BoltRange,BoltRadius,BoltSpeed;
            public Vector2 FollowOwner(Vector2 position,Vector2 owner,double elapsed){
                var difference=owner-position;
                return difference.LengthSquared()<=StopDistance*StopDistance?position:
                    position+difference*(float)Math.Min(1,Math.Max(0,elapsed)*Follow);
            }
        }
        public PixieRules Pixie;
        internal sealed class RealmRules {
            public int Ability,Buff;
            public double Cast,Post,Cooldown,Miss,Range,Duration,Haste,Radius,Heal,WalkerBonus,WalkerHaste;
        }
        public RealmRules Realm;
        public GuideRules Guide;
        public int Ability,Projectile,Health,Energy,Bind,Link;
        public double Cast,Post,Cooldown,Speed,Radius,Range,Offset,Damage,Heal,SelfHeal,Slow,BindTime,LinkTime;
        public double BindRadius,DamageFraction,LinkRadius,HealFraction;
        public float WalkSpeed,Body,MapRadius;
        public static SoulRules Load(string game){
            var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
            Func<int,string,string,double> read=(id,group,key)=>double.Parse(StockBakkoRules.Find(rows,id,group,key),CultureInfo.InvariantCulture);
            Func<int,string,double> val=(id,key)=>read(id,"Constants",key);
            int hero=(int)ArenaChampion.Poloma,ability=(int)val(hero,"Ability1"),shot=(int)val(ability,"CastObject");
            int bind=(int)val(shot,"BuffType"),link=(int)val(shot,"BuffType2");
            int pixie=(int)val(hero,"Ability6"),effect=(int)val(pixie,"CastObject"),copy=(int)val(shot,"PixieProjectile");
            int realm=(int)val(hero,"Ability2"),selector=(int)val(realm,"CastObject"),protection=(int)val(selector,"ApplyBuffType");
            var offset=StockBakkoRules.Find(rows,shot,"Constants","SpawnOffset").Split(' ');
            double forward=double.Parse(offset[1],CultureInfo.InvariantCulture);
            return new SoulRules{Guide=GuideRules.Load(hero,read,val),Ability=ability,Projectile=shot,Health=(int)read(hero,"States","MaxHealth"),
                WalkSpeed=(float)read(hero,"States","MovementSpeed"),Body=(float)read(hero,"States","SpellCollisionRadius"),
                MapRadius=(float)read(hero,"States","MapCollisionRadius"),Speed=val(shot,"Speed"),
                Radius=read(shot,"States","SpellCollisionRadius"),Range=val(shot,"Range")-forward,Offset=forward,
                Cast=val(ability,"CastTime"),Post=val(ability,"PostCastTime"),Cooldown=val(ability,"Cooldown"),
                Damage=val(shot,"Damage"),Heal=val(shot,"Healing"),SelfHeal=val(shot,"SelfHealing"),Energy=(int)val(shot,"EnergyGain"),
                Slow=val(ability,"MoveSpeedFractionCasting"),Bind=bind,Link=link,BindTime=val(bind,"Duration"),LinkTime=val(link,"Duration"),
                BindRadius=val(bind,"Radius"),DamageFraction=val(bind,"DamageShareFactor"),LinkRadius=val(link,"Radius"),HealFraction=val(link,"HealShareFactor"),
                Realm=new RealmRules{Ability=realm,Buff=protection,Cast=val(realm,"CastTime"),Post=val(realm,"PostCastTime"),
                    Cooldown=val(realm,"Cooldown"),Miss=val(realm,"MissCooldown"),Range=val(selector,"MaxRange"),Duration=val(protection,"Duration"),
                    Haste=val(protection,"HasteFactor"),Radius=val(protection,"Radius"),Heal=val(protection,"AreaHeal"),
                    WalkerBonus=val(SpiritWalkerRite,"BonusDuration"),WalkerHaste=val(SpiritWalkerRite,"HasteFactor")},
                Pixie=new PixieRules{Ability=pixie,Effect=effect,Bolt=copy,Cost=(int)val(pixie,"EnergyCost"),Cast=val(pixie,"CastTime"),
                    Post=val(pixie,"PostCastTime"),Cooldown=val(pixie,"Cooldown"),Duration=val(effect,"Duration"),Range=val(effect,"Range"),
                    PlacementRadius=val(effect,"GuardianPlacementRadius"),Follow=val(effect,"MovementFraction"),StopDistance=val(effect,"GuardianMinDistance"),
                    Damage=val(copy,"Damage"),Heal=val(copy,"Healing"),BoltRange=val(copy,"Range"),BoltRadius=read(copy,"States","Radius"),BoltSpeed=val(copy,"Speed")}};
        }
    }
    internal sealed class SoulCast {
        public enum Spell {Bolt,Pixie,OtherSide,Guide,GuideRecast}
        public Spell Active;
        public bool Winding,HasPixie;
        public int RealmReady,RealmTarget;
        public int Count,Ready,PixieReady;
        public readonly GuideState Guide=new GuideState();
        public float AimLength;
        public Vector2 PixiePosition;
        public double PixieExpires,PixieLastStep;
        public double Started,PostUntil;
        public Vector2 Heading=new Vector2(1,0);
    }
    readonly SoulRules soulRules;
    internal SoulCast[] Souls {get;private set;}
    internal const int OtherSideEntry=1689015582;
    sealed class RealmState {public int End,Source;public float Speed;public double Duration;public bool Entering;}
    RealmState[] realms;
    internal bool OnOtherSide(int seat){return realms[seat]!=null;}
    bool Untargetable(int seat){return InDeadRoots(seat) || NetworkPhased(seat) || Underground(seat) || InPortal(seat) || OnOtherSide(seat) || Leaps[seat].Flying || GuideTravelling(seat) ||
        Electric[seat]!=null && Match.LastTick<Electric[seat].ClapLand;}
    internal float RealmSpeed(int seat){return OnOtherSide(seat) && !realms[seat].Entering?realms[seat].Speed:1;}

    int RealmRecipient(int source,NativeTrainingInput sample){
        if(((sample.Held|sample.Pressed)&InputFlags.SelfCast)!=0)return source;
        int peer=Array.IndexOf(ids,sample.Hover);
        if(peer<0 || teams[peer]!=teams[source])return -1;
        return peer;
    }
    void ReleaseOtherSide(int source,int tick,double clock){
        var cast=Souls[source];var r=soulRules.Realm;
        int peer=cast.RealmTarget;
        cast.Winding=false;cast.PostUntil=clock+r.Post;
        if(peer<0 || !IsAlive(peer) || Untargetable(peer) ||
           (Movement.OriginForPeer(source)-Movement.OriginForPeer(peer)).Length()>r.Range){
            cast.RealmReady=tick+LeapTicks(r.Miss);return;
        }
        cast.RealmReady=tick+LeapTicks(r.Cooldown);
        bool walker=Array.IndexOf(equippedRites[source],SpiritWalkerRite)>=0;
        double seconds=r.Duration+(walker?r.WalkerBonus:0);
        var sword=Swords[peer];
        bool entering=peer!=source && sword!=null && sword.Parry!=null && sword.Parry.Active;
        // The two allied Parry interruptions made Raigon untargetable immediately
        // and published the timed Other Side buff one snapshot later.
        realms[peer]=new RealmState{Source=source,Duration=seconds,Entering=entering,
            Speed=(float)(1+(walker?r.WalkerHaste:r.Haste)),End=tick+LeapTicks(seconds)+(entering?1:0)};
        CancelForDisplacement(peer,tick);
        if(illaoi[peer]!=null)illaoi[peer].CancelQueuedAttacks();
        if(Souls[peer]!=null)Souls[peer].Winding=false;
        if(AshkaStatus!=null)AshkaStatus(source,peer,entering?OtherSideEntry:r.Buff,r.Ability,entering?1.0/ArenaRules.Hz:seconds,Movement.OriginForPeer(peer));
    }
    void AdvanceOtherSide(int tick){
        for(int target=0;target<realms.Length;target++){
            var realm=realms[target];
            if(realm==null)continue;
            bool cancelled=input[target].Exists(s=>(s.Pressed&InputFlags.Interrupt)!=0);
            if(realm.Entering){
                realm.Entering=false;
                if(!cancelled && IsAlive(target) && AshkaStatus!=null)
                    AshkaStatus(realm.Source,target,soulRules.Realm.Buff,soulRules.Realm.Ability,realm.Duration,Movement.OriginForPeer(target));
            }
            if(realm.End>tick && !cancelled && IsAlive(target))continue;
            realms[target]=null;
            if(tick<realm.End && LeapStatusEnded!=null)LeapStatusEnded(soulRules.Realm.Buff,target);
            if(!IsAlive(target))continue;
            var center=Movement.OriginForPeer(target);var r=soulRules.Realm;
            for(int ally=0;ally<ids.Length;ally++){
                if(teams[ally]==teams[target] && IsAlive(ally) && (Movement.OriginForPeer(ally)-center).Length()<=r.Radius)
                    Vitals.Heal(ally,r.Heal);
            }
        }
    }
    internal event Action<int,bool> PixiePositionChanged;
    internal event Action<int> PixieEnded;
    sealed class SoulMark {public int Owner,Start,End;}
    struct SharedSoulDamage {public int Tick,Owner,Target;public double Amount;}
    SoulMark[] binds,links;
    readonly Queue<SharedSoulDamage> sharedDamage=new Queue<SharedSoulDamage>();
    bool sharingVitals;
    internal event Action<int,int,int> BindRefreshed;

    void ResetSoulMarks(){
        sharedDamage.Clear();
        realms=new RealmState[teams.Length];
        binds=new SoulMark[teams.Length];links=new SoulMark[teams.Length];
        if(soulRules==null)return;
        Vitals.HealthLost+=(target,tick,amount)=>{
            if(sharingVitals)return;
            ForLinkedPeers(binds,target,tick,soulRules.BindRadius,(peer,owner)=>
                sharedDamage.Enqueue(new SharedSoulDamage{Tick=tick+1,Owner=owner,Target=peer,Amount=amount*soulRules.DamageFraction}));
        };
        Vitals.HealthRestored+=(target,amount,otherDirectRecipient)=>{
            if(sharingVitals)return;
            sharingVitals=true;
            try{
                ForLinkedPeers(links,target,Match.LastTick,soulRules.LinkRadius,(peer,owner)=>{
                    if(peer!=otherDirectRecipient && !GuideTravelling(peer))Vitals.Heal(peer,amount*soulRules.HealFraction);
                });
            }finally{sharingVitals=false;}
        };
        Vitals.Died+=(target,source)=>{
            binds[target]=null;links[target]=null;
        };
    }
    void ForLinkedPeers(SoulMark[] marks,int target,int tick,double radius,Action<int,int> apply){
        var mark=marks[target];
        if(mark==null || tick>=mark.End)return;
        var origin=Movement.OriginForPeer(target);
        for(int peer=0;peer<marks.Length;peer++){
            var other=marks[peer];
            if(peer==target || other==null || other.Owner!=mark.Owner || tick>=other.End || Vitals.HealthForPeer(peer)<=0)continue;
            if((Movement.OriginForPeer(peer)-origin).LengthSquared()<=radius*radius)apply(peer,mark.Owner);
        }
    }
    void AdvanceSoulDamage(int tick){
        while(sharedDamage.Count>0 && sharedDamage.Peek().Tick<=tick){
            var hit=sharedDamage.Dequeue();
            sharingVitals=true;damageType=soulRules.Bind;
            try{Vitals.PeriodicHit(hit.Target,tick,hit.Amount,hit.Owner);}
            finally{damageType=0;sharingVitals=false;}
        }
    }
    void ApplySoulMark(int source,int target,int tick,bool hostile){
        var marks=hostile?binds:links;
        double seconds=hostile?soulRules.BindTime:soulRules.LinkTime;
        int duration=LeapTicks(seconds);
        var mark=marks[target];
        if(hostile && mark!=null && mark.Owner==source && tick<mark.End){
            mark.End=tick+duration;
            if(BindRefreshed!=null)BindRefreshed(target,mark.Start,duration);
            return;
        }
        marks[target]=new SoulMark{Start=tick,End=tick+duration,Owner=source};
        if(AshkaStatus!=null)AshkaStatus(source,target,hostile?soulRules.Bind:soulRules.Link,
            soulRules.Ability,seconds,Movement.OriginForPeer(target));
    }
    void AdvanceSoul(int seat,int tick,double clock){
        var c=Souls[seat];var r=soulRules;
        var pixie=r.Pixie;
        var owner=Movement.OriginForPeer(seat);
        if(c.HasPixie && (clock+.000001>=c.PixieExpires || !IsAlive(seat))){
            c.HasPixie=false;if(PixieEnded!=null)PixieEnded(seat);
        }
        if(!IsAlive(seat) || !CanAct(seat,tick)){c.Winding=false;return;}
        foreach(var inputSample in input[seat]){
            if(inputSample.Direction.LengthSquared()>.000001f && !float.IsInfinity(inputSample.Direction.LengthSquared()))
                c.Heading=inputSample.Direction.Normalized;
            if(inputSample.HasAimLength && !float.IsNaN(inputSample.AimLength) && !float.IsInfinity(inputSample.AimLength))
                c.AimLength=Math.Max(0,inputSample.AimLength);
            if((inputSample.Pressed&InputFlags.Interrupt)!=0){c.Winding=false;continue;}
            var buttons=inputSample.Pressed|inputSample.Held;
            if(c.Winding && c.Active==SoulCast.Spell.OtherSide){
                c.RealmTarget=RealmRecipient(seat,inputSample);
                continue;
            }
            if((inputSample.Pressed&InputFlags.Ability3)!=0 && (buttons&InputFlags.EX)==0 &&
               (c.Guide.Available(tick) || tick>=c.Guide.Ready)){
                c.Active=c.Guide.Available(tick)?SoulCast.Spell.GuideRecast:SoulCast.Spell.Guide;
            }else if((buttons&InputFlags.Ability2)!=0 && (buttons&InputFlags.EX)==0 && tick>=c.RealmReady){
                c.Active=SoulCast.Spell.OtherSide;c.RealmTarget=RealmRecipient(seat,inputSample);
            }else if((buttons&InputFlags.Ability6)!=0 && tick>=c.PixieReady && Vitals.EnergyForPeer(seat)>=pixie.Cost){
                if(c.Winding && c.Active==SoulCast.Spell.Pixie)continue;
                c.Active=SoulCast.Spell.Pixie;
            }else{
                if(c.Winding || tick<c.Ready || clock-1.0/30+.000001<c.PostUntil)continue;
                if((buttons&InputFlags.Ability1)==0 || (inputSample.Held&InputFlags.EX)!=0)continue;
                c.Active=SoulCast.Spell.Bolt;
            }
            c.Winding=true;c.Started=clock-1.0/30;c.Count=(c.Count+1)%2048;
        }
        double duration=c.Active==SoulCast.Spell.Guide?r.Guide.Cast:c.Active==SoulCast.Spell.GuideRecast?r.Guide.RecastTime:
            c.Active==SoulCast.Spell.OtherSide?r.Realm.Cast:c.Active==SoulCast.Spell.Pixie?pixie.Cast:r.Cast;
        if(!c.Winding || clock+.000001<c.Started+duration)return;
        if(c.Active==SoulCast.Spell.OtherSide){ReleaseOtherSide(seat,tick,clock);return;}
        if(c.Active==SoulCast.Spell.Guide || c.Active==SoulCast.Spell.GuideRecast){ReleaseGuide(seat,tick,clock);return;}
        if(c.Active==SoulCast.Spell.Pixie){
            c.Winding=false;
            if(!Vitals.TrySpendEnergy(seat,pixie.Cost))return;
            c.PostUntil=clock+pixie.Post;c.PixieReady=tick+LeapTicks(pixie.Cooldown);
            float range=Math.Min(c.AimLength,(float)pixie.Range);
            Vector2 normal;
            if(range>0)range=Math.Min(range,Movement.ProjectileWallDistance(owner,c.Heading,range,(float)pixie.PlacementRadius,out normal));
            c.PixiePosition=owner+c.Heading*range;c.HasPixie=true;c.PixieExpires=clock+pixie.Duration;c.PixieLastStep=clock;
            if(PixiePositionChanged!=null)PixiePositionChanged(seat,true);
            return;
        }
        c.Winding=false;c.Ready=tick+LeapTicks(r.Cooldown);c.PostUntil=clock+r.Post;
        var position=FromNative(Movement.OriginForPeer(seat)+c.Heading*(float)r.Offset);
        var shot=new ArenaBolt{Source=seat,Type=r.Projectile,Ability=r.Ability,Origin=position,Position=position,Heading=FromNative(c.Heading),
            Started=clock,Speed=r.Speed,Range=r.Range,Radius=r.Radius};
        bolts.Add(shot);if(BoltCreated!=null)BoltCreated(shot);
        if(c.HasPixie){
            var delta=owner+c.Heading*c.AimLength-c.PixiePosition;
            var origin=FromNative(c.PixiePosition);
            var copied=new ArenaBolt{Source=seat,Type=pixie.Bolt,Ability=r.Ability,Origin=origin,Position=origin,
                Heading=FromNative(delta.LengthSquared()>.000001f?delta.Normalized:c.Heading),Started=clock,
                Speed=pixie.BoltSpeed,Range=pixie.BoltRange,Radius=pixie.BoltRadius};
            bolts.Add(copied);if(BoltCreated!=null)BoltCreated(copied);
        }
    }
    void MovePixie(int seat,double clock){
        var c=Souls[seat];
        if(c==null || !c.HasPixie || clock<=c.PixieLastStep)return;
        // All 46 original copies use the companion's position from before this step.
        var moved=soulRules.Pixie.FollowOwner(c.PixiePosition,Movement.OriginForPeer(seat),clock-c.PixieLastStep);
        c.PixieLastStep=clock;
        if((moved-c.PixiePosition).LengthSquared()>0){
            c.PixiePosition=moved;if(PixiePositionChanged!=null)PixiePositionChanged(seat,false);
        }
    }
    void SoulImpact(ArenaBolt bolt,int target,ImageBody image,int tick){
        var r=soulRules;
        int source=bolt.Source;
        bool copy=bolt.Type==r.Pixie.Bolt;
        double heal=copy?r.Pixie.Heal:r.Heal,damage=copy?r.Pixie.Damage:r.Damage;
        if(image!=null){
            ChangeImageHealth(image,teams[source]==teams[image.Owner]?heal:-damage);
            return;
        }
        if(teams[target]!=teams[source]){
            ApplyHit(source,target,damage,true,bolt.Type);if(!copy)Vitals.GainEnergy(source,r.Energy);
            if(IsAlive(target))ApplySoulMark(source,target,tick,true);
        }else{
            double restored=Vitals.Heal(target,heal,copy?-1:source);
            if(!copy){
                Vitals.Heal(source,r.SelfHeal,target);
                Vitals.GainEnergy(source,(int)Math.Floor(r.Energy*restored/r.Heal+.000001));
            }
            ApplySoulMark(source,source,tick,false);
            ApplySoulMark(source,target,tick,false);
        }
    }
}
