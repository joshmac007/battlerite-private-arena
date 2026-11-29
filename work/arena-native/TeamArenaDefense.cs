using System;
using System.Globalization;
using System.IO;
using Gameplay;
using Point=StockBakkoCombat.Point;

internal sealed partial class TeamArenaWorld
{
    internal sealed class UlricRules
    {
        public HammerKit Hammer;
        public InterveneRules Intervene;
        public int Health,CastTicks,DurationTicks,CooldownTicks;
        public float MapRadius,SpellRadius,MoveSpeed,MinimumFacingDot,ShieldRadius;
        public int Ability,Buff,Projectile,Blind,HitMarker,Push,Damage,Energy,MediumCharges,FullCharges,MediumCount,FullCount;
        public double WaveAngle,Speed,Range,Radius,BlindDuration,MarkerDuration,PushDuration,PushRange,VisionReduction;
        public static UlricRules Load(string game)
        {
            var rows=StockBakkoRules.ReadObjects(game,Path.Combine(game,@"Battlerite\Gameplay.go.bin"));
            Func<int,string,string,float> read=(id,section,name)=>float.Parse(StockBakkoRules.Find(rows,id,section,name),CultureInfo.InvariantCulture);
            int hero=(int)ArenaChampion.Ulric;
            int ability=int.Parse(StockBakkoRules.Find(rows,hero,"Constants","Ability4"),CultureInfo.InvariantCulture);
            int buff=int.Parse(StockBakkoRules.Find(rows,ability,"Constants","CastObject"),CultureInfo.InvariantCulture);
            Func<int,string,int> link=(id,key)=>int.Parse(StockBakkoRules.Find(rows,id,"Constants",key),CultureInfo.InvariantCulture);
            int projectile=link(buff,"ProjectileType"),helper=link(buff,"SpellType"),marker=link(projectile,"HitBuff");
            return new UlricRules{Hammer=HammerKit.Load(rows),Intervene=InterveneRules.Load(rows),Health=(int)read(hero,"States","MaxHealth"),MoveSpeed=read(hero,"States","MovementSpeed"),
                Ability=ability,Buff=buff,Projectile=projectile,HitMarker=marker,Blind=link(projectile,"BuffType"),Push=link(projectile,"KnockbackType"),
                MediumCharges=link(buff,"ProjectilesLevel2"),FullCharges=link(buff,"ProjectilesLevel3"),
                MediumCount=link(buff,"ProjectilesLevel2Count"),FullCount=link(buff,"ProjectilesLevel3Count"),
                WaveAngle=read(helper,"Constants","Angle"),Radius=read(projectile,"States","Radius"),
                Damage=link(projectile,"Damage"),Energy=link(projectile,"EnergyGain"),
                Speed=read(projectile,"Constants","Speed"),Range=read(projectile,"Constants","Range"),
                BlindDuration=read(projectile,"Constants","BuffDuration"),VisionReduction=read(projectile,"Constants","VisionReduction"),
                MarkerDuration=read(marker,"Constants","Duration"),PushDuration=read(projectile,"Constants","KnockbackDuration"),
                PushRange=read(projectile,"Constants","KnockbackRange"),
                MapRadius=read(hero,"States","MapCollisionRadius"),SpellRadius=read(hero,"States","SpellCollisionRadius"),
                MinimumFacingDot=(float)Math.Cos(read(buff,"Constants","Angle")*Math.PI/360),
                ShieldRadius=read(buff,"Constants","Radius"),CastTicks=(int)Math.Round(30*read(ability,"Constants","CastTime")),
                DurationTicks=(int)Math.Round(30*read(buff,"Constants","Duration")),CooldownTicks=(int)Math.Round(30*read(ability,"Constants","Cooldown"))};
        }
    }
    internal sealed class RadiantShield
    {
        readonly UlricRules rules;
        MathCore.Vector2 facing;
        int release=-1,end,ready;
        public int Charges {get;private set;}
        public bool Active {get;private set;}
        public int Ready {get{return ready;}}
        public int CastStart {get;private set;}
        public bool Winding {get{return release>=0;}}
        internal event Action Raised,Lowered,Charged;
        internal event Action<int,MathCore.Vector2> Discharged;
        internal RadiantShield(UlricRules rules){this.rules=rules;}
        public void Input(int tick,NativeTrainingInput sample){
            if(sample.Direction.LengthSquared()>.0001f)facing=sample.Direction.Normalized;
            if((sample.Pressed&InputFlags.Interrupt)!=0){Interrupt();return;}
            if(release<0 && !Active && tick>=ready && (sample.Pressed&InputFlags.Ability4)!=0 && (sample.Held&InputFlags.EX)==0)
                {CastStart=tick;release=tick+rules.CastTicks;}
        }
        public void Advance(int tick){
            if(Active && tick>=end)Interrupt();
            if(release>=0 && tick>=release){release=-1;Active=true;Charges=0;end=tick+rules.DurationTicks;ready=tick+rules.CooldownTicks;if(Raised!=null)Raised();}
        }
        public void Interrupt(bool discharge=true){
            release=-1;
            if(!Active)return;
            Active=false;
            if(Lowered!=null)Lowered();
            if(discharge && Charges>0 && Discharged!=null)Discharged(Charges,facing);
        }
        bool Faces(MathCore.Vector2 offset){
            return offset.LengthSquared()<=.000001f || MathCore.Vector2.Dot(offset.Normalized,facing)>=rules.MinimumFacingDot;
        }
        void Charge(){Charges++;if(Charged!=null)Charged();}
        public bool AbsorbMelee(MathCore.Vector2 toAttacker){
            if(!Active || toAttacker.LengthSquared()>rules.ShieldRadius*rules.ShieldRadius ||
                !Faces(toAttacker))return false;
            Charge();
            return true;
        }
        public StockBakkoDefense.Reflect Probe(int seat,int team,Point center,Point start,Point dir,double span,double radius){
            if(!Active || dir.Dot(FromNative(facing))>=0)return null;
            double along=StockBakkoDefense.Contact(start,dir,span,rules.ShieldRadius+radius,center);
            if(double.IsInfinity(along) || !Faces(ToNative(start+dir*along-center)))return null;
            return new StockBakkoDefense.Reflect{Peer=seat,Team=team,Along=along,Absorb=Charge};
        }
    }
    internal RadiantShield[] RadiantShields {get;private set;}
    public StockBakkoDefense[] Defense {get;private set;}
    public StockWarShout WarShout {get;private set;}
    int[] stunnedUntil;
    sealed class SlamPush
    {
        public int Owner,Start,End;
        public Point Origin,Direction;
    }
    // Cubic Hermite fit for KnockbackWallEffect's ForceCurve. Original Jade
    // tracks give an initial tangent of 2.50; Rook uses the same curve at a
    // different duration. The host evaluates it using elapsed simulation time.
    internal static double WallKnockbackProgress(double elapsed,double duration)
    {
        double t=Math.Min(1,Math.Max(0,elapsed/duration));
        return t*(2.5+t*(-2+.5*t));
    }
    SlamPush[] pushes;
    int[] snaredUntil;
    int[] dizzyingUntil;
    internal bool HasFreyaSlowHistory(int seat){return vaultSlowEnds[seat]>0 || electricSlowEnd[seat]>0;}
    double ElectricShieldSlow(int seat){
        if(electricSlowEnd[seat]<=sunriseClock)return 0;
        return electricRules.SlowFactor*Math.Min(1,(electricSlowEnd[seat]-sunriseClock)/electricRules.SlowTime);
    }
    internal double FreyaSlow(int seat){return Math.Max(ElectricShieldSlow(seat),VaultSlow(seat));}
    internal double VaultSlow(int seat){
        if(vaultSlowEnds[seat]<=sunriseClock)return 0;
        var r=electricRules.Vault;
        return r.SlowFactor*Math.Min(1,(vaultSlowEnds[seat]-sunriseClock)/r.SlowDuration);
    }
    float SnaredMoveFraction(int seat,int tick,bool includeSpeedOnlySlows=true)
    {
        double remaining=Math.Max(0,snaredUntil[seat]-tick);
        double slow=bakko.SlamSlowFactor*remaining/Math.Ceiling(bakko.SlamSlowDuration*30);
        if(includeSpeedOnlySlows)slow=Math.Max(slow,Math.Max(DeadSlow(seat),ChillSlow(seat)));
        if(tick<dizzyingUntil[seat])slow=Math.Max(slow,bakko.DizzyingFactor);
        if(tick<leapSlowUntil[seat])slow=Math.Max(slow,bakko.LeapSlowFactor);
        if(royalSlowEnd[seat]>sunriseClock)slow=Math.Max(slow,swordRules.Heavenly.Slow*(royalSlowEnd[seat]-sunriseClock)/royalSlowDuration[seat]);
        if(tick<fistSlowUntil[seat])slow=Math.Max(slow,ashkaRules.FistSlowFactor);
        return (float)Math.Max(0,1+(includeSpeedOnlySlows?PrismHaste(seat):0)-Math.Max(slow,includeSpeedOnlySlows?FreyaSlow(seat):VaultSlow(seat)));
    }
    bool CanAct(int seat,int tick){return !Underground(seat) && !OnOtherSide(seat) && !(Electric[seat]!=null && Leaps[seat].Flying) && CanMove(seat,tick);}
    bool CanMove(int seat,int tick)
    {
        if(IsFrozen(seat) || InDeadRoots(seat) || InRootNetwork(seat) || husks[seat]!=null || entangled[seat]!=null || InPortal(seat) || GuideTravelling(seat) || tick<stunnedUntil[seat] || tick<incapUntil[seat] ||
           leapKnockbacks[seat]!=null && !leapKnockbacks[seat].AllowCast && tick<leapKnockbacks[seat].End || pushes[seat]!=null && tick<pushes[seat].End) return false;
        foreach(var guard in Defense) if(guard!=null && guard.Companion==seat) return false;
        foreach(var charge in Charges) if(charge.Companion==seat)return false;
        return true;
    }
    void BindDefense(int seat)
    {
        var rites=equippedRites[seat];
        var kit=Array.IndexOf(rites,StockBakkoRules.RagingRamRite)>=0?bakko.WithRagingRam():bakko;
        var d=Defense[seat]=new StockBakkoDefense(kit,seat,teams[seat],Array.IndexOf(rites,StockBakkoRules.DizzyingDashRite)>=0);
        d.Terrain=Combat.Terrain;
        d.MeleeDenied=target=>BlockMelee(seat,target);
        d.Move=(target,point)=>FromNative(Movement.DisplaceTo(target,ToNative(point)));
        d.Damage=(target,amount)=>ApplyHit(seat,target,amount,true,d.Current==StockBakkoDefense.Slot.ShieldSlam?kit.SlamObject:kit.DashObject);
        d.CanPaySlam=()=>Vitals.EnergyForPeer(seat)>=bakko.SlamCost;
        d.PaySlam=()=>Vitals.TrySpendEnergy(seat,bakko.SlamCost);
        d.SnareOnRelease=(tick,target)=>{
            if(!IsAlive(target) || husks[target]!=null)return;
            int duration=(int)Math.Ceiling(bakko.DizzyingDuration*30);
            dizzyingUntil[target]=tick+duration;
            if(d.SpawnStatus!=null)d.SpawnStatus(new StockBakkoDefense.Status{Type=bakko.DizzyingSnare,
                Target=target,SourceAbility=kit.DashAbility,Tick=tick,DurationTicks=duration,DurationSeconds=bakko.DizzyingDuration});
        };
        d.PushTarget=(tick,target,origin,direction)=>{
            if(!IsAlive(target) || husks[target]!=null)return;
            int duration=(int)Math.Round(bakko.SlamPushDuration*30);
            int slow=(int)Math.Round(bakko.SlamSlowDuration*30);
            CancelForDisplacement(target,tick);
            pushes[target]=new SlamPush{Owner=seat,Origin=origin,Direction=direction,Start=tick,End=tick+duration};
            snaredUntil[target]=tick+slow;
            EmitSlamStatus(seat,target,bakko.SlamPushObject,tick,duration,origin+direction*bakko.SlamPushRange);
            EmitSlamStatus(seat,target,bakko.SlamSlowObject,tick,slow,origin);
        };
        d.GainEnergy=amount=>Vitals.GainEnergy(seat,amount);
        d.Stun=StunUntil;
    }
    void StunUntil(int target,int until)
    {
        if(husks[target]!=null)return;
        stunnedUntil[target]=Math.Max(stunnedUntil[target],until);
        CancelForDisplacement(target,Match.LastTick);
    }
    void CancelForDisplacement(int target,int tick)
    {
        if(Frost[target]!=null)Frost[target].Winding=false;
        if(Potions[target]!=null)Potions[target].Winding=false;
        if(RadiantShields[target]!=null)RadiantShields[target].Interrupt();
        if(Hammers[target]!=null)Hammers[target].Cancel();
        EndElectric(target);
        if(Swords[target]!=null){Swords[target].Winding=false;EndParry(target);CloseRiposteWindow(target);}
        CancelSunrise(target);
        if(Charges[target].Winding)Charges[target].Winding=false;
        Leaps[target].Winding=false;
        Combat.Cancel(target);WarShout.Cancel(target);
        if(Thorn[target]!=null)Thorn[target].Cancel(tick);
        if(Ashka[target]!=null)Ashka[target].Cancel();
        if(Defense[target]!=null)Defense[target].Cancel(tick);
    }
    void EmitSlamStatus(int owner,int target,int type,int tick,int duration,Point endpoint)
    {
        var emit=Defense[owner].SpawnStatus;
        if(emit!=null)emit(new StockBakkoDefense.Status{Type=type,SourceAbility=bakko.SlamAbility,Target=target,
            Tick=tick,DurationTicks=duration,DurationSeconds=type==bakko.SlamStunObject?bakko.SlamStun:duration/30.0,Endpoint=endpoint});
    }
    void AdvancePushes(int tick)
    {
        for(int seat=0;seat<pushes.Length;seat++) {
            var push=pushes[seat];
            if(push==null || tick<=push.Start)continue;
            bool wall=false;
            if(IsAlive(seat)){
                double fraction=WallKnockbackProgress((tick-push.Start)/30.0,bakko.SlamPushDuration);
                var wanted=push.Origin+push.Direction*(bakko.SlamPushRange*fraction);
                var end=FromNative(Movement.DisplaceTo(seat,ToNative(wanted)));
                wall=(wanted-end).Length>.002;
            }
            if(!IsAlive(seat) || wall || tick>=push.End){
                pushes[seat]=null;
                var defense=Defense[push.Owner];
                if(defense.StopStatus!=null)defense.StopStatus(bakko.SlamPushObject,seat);
                if(wall){
                    int duration=(int)Math.Ceiling(bakko.SlamStun*30);
                    defense.Stun(seat,tick+duration);
                    EmitSlamStatus(push.Owner,seat,bakko.SlamStunObject,tick,duration,FromNative(Movement.OriginForPeer(seat)));
                }
            }
        }
    }
    bool BlockMelee(int owner,int target)
    {
        if(teams[target]!=teams[owner] && IsAlive(target) && TriggerElectric(target,owner))return true;
        if(teams[target]!=teams[owner] && IsAlive(target) && ParryMelee(target,owner))return true;
        if(Sunrise[target]!=null && IsAlive(target) && teams[target]!=teams[owner])return TriggerSunrise(target);
        if(RadiantShields[target]!=null && IsAlive(target) && teams[owner]!=teams[target])
            return RadiantShields[target].AbsorbMelee(Movement.OriginForPeer(owner)-Movement.OriginForPeer(target));
        var d=Defense[target];
        return d!=null && IsAlive(target) && d.BlocksMelee(Match.LastTick,owner,teams[owner],FromNative(Movement.OriginForPeer(owner)));
    }
    StockBakkoDefense.Reflect ProbeShields(int source,Point start,Point direction,double span,double radius)
    {
        StockBakkoDefense.Reflect best=null;
        for(int i=0;i<Defense.Length;i++) {
            if(!IsAlive(i) || OnOtherSide(i) || teams[i]==teams[source])continue;
            var hit=Electric[i]!=null?ProbeElectric(i,source,start,direction,span,radius):Swords[i]!=null && Swords[i].Parry!=null?ProbeParry(i,start,direction,span,radius):Sunrise[i]!=null?ProbeSunrise(i,start,direction,span,radius):RadiantShields[i]!=null?RadiantShields[i].Probe(i,teams[i],FromNative(Movement.OriginForPeer(i)),start,direction,span,radius):
                Defense[i]?.Probe(Match.LastTick,teams[source],start,direction,span,radius);
            if(hit!=null && (best==null || hit.Along<best.Along))best=hit;
        }
        return best;
    }
    void AdvanceDefense(int tick)
    {
        var bodies=new StockBakkoDefense.Body[teams.Length];
        for(int i=0;i<teams.Length;i++) bodies[i]=new StockBakkoDefense.Body{Peer=i,Team=teams[i],Alive=IsAlive(i) && !Untargetable(i),
            Position=FromNative(Movement.OriginForPeer(i)),Radius=Combat[i].Radius};
        for(int i=0;i<teams.Length;i++) if(Defense[i]!=null) {
            if(!IsAlive(i)){if(Defense[i].Busy) Defense[i].Cancel(tick);continue;}
            Defense[i].Advance(tick,FromNative(Movement.OriginForPeer(i)),bodies);
        }
    }
    bool RouteDefense(int seat,int tick,NativeTrainingInput command,Point aim)
    {
        var d=Defense[seat];if(d==null)return false;
        d.Aim(aim);
        if((command.Pressed&InputFlags.Interrupt)!=0) {
            if(d.Busy)d.Cancel(tick);
            WarShout.Cancel(seat);
            return false;
        }
        bool guard=(command.Pressed&InputFlags.Ability4)!=0;
        bool charge=(command.Pressed&InputFlags.Ability5)!=0;
        bool slam=(command.Pressed&InputFlags.EXAbility2)!=0 || (charge && (command.Held&InputFlags.EX)!=0);
        if(guard || charge || slam) {
            // A successful Bulwark interrupts lower-priority casts, even during recovery.
            if(guard) {
                if(d.Press(tick,StockBakkoDefense.Slot.Bulwark,aim)) {
                    Combat[seat].Combat.Cancel();
                    WarShout.Cancel(seat);
                }
            } else if(!Combat[seat].Combat.Busy && !WarShout.Busy(seat,tick))
                d.Press(tick,slam?StockBakkoDefense.Slot.ShieldSlam:StockBakkoDefense.Slot.ShieldDash,aim);
            return true;
        }
        if(d.BlocksOtherCasts(tick) || WarShout.Busy(seat,tick))return true;
        if((command.Pressed&InputFlags.Ability6)!=0 && !Combat[seat].Combat.Busy)
            return WarShout.Press(seat,tick);
        return false;
    }
}
