using System;
using System.Collections.Generic;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;
using Point = StockBakkoCombat.Point;

internal enum ArenaChampion { Alysia=613085868, Ashka=1, Bakko=1422481252, Illaoi=1937802518, Thorn=1463164578, Ulric=1455985392, Sirius=259914044, Zander=1496688063, Poloma=1134478706, Raigon=1749055646, Freya=1606711539, Lucie=467463015 }

internal sealed partial class TeamArenaWorld : IArenaRoundWorld
{
    readonly int[] teams;
    readonly Vector2[] starts;
    readonly GameObjectId[] ids;
    readonly Vector2 vortexCenter;
    readonly StockBakkoRules bakko;
    readonly int[] capacities;
    readonly ArenaChampion[] champions;
    readonly int[][] equippedRites;
    readonly StockAshkaRules ashkaRules;
    internal StockAshkaCombat[] Ashka {get;private set;}
    sealed class IgniteStatus { public int Source,Start,Pulses; }
    IgniteStatus[] ignites;
    internal event Action<int,int,int,int,double,Vector2> AshkaStatus;
    readonly StockThornRules thornRules;
    readonly UlricRules radiantRules;
    public StockThornCombat[] Thorn {get;private set;}
    public event Action<int,StockThornCombat.Release> ThornReleased;
    readonly double bodyRadius;
    NativeIllaoiCombat[] illaoi;
    public NativeVesperSupport Vitals {get;private set;}
    public event Action<VesperCue> ChampionCue;
    public event Action<int,int,int,Vector2> Killed;
    int damageType;
    readonly List<NativeTrainingInput>[] input;
    readonly int[] lastSequence;
    int roundStart;
    public readonly NativeVesperPlayers Movement;
    public readonly ArenaMatch Match;
    public StockBakkoRoom Combat {get;private set;}
    public event Action<int,int,StockBakkoCombat.Slot,double> Hit;

    public TeamArenaWorld(int[] teamBySeat,GameObjectId[] actors,Vector2[] spawns,
        string mapDirectory,string mapGuid,Vector2 vortexCenter,StockBakkoRules rules,
        double startingHealth,double bodyRadius,int firstTick,ArenaChampion[] selections,StockThornRules thornRules=null,
        int[][] equippedRites=null,StockAshkaRules ashkaRules=null,UlricRules radiantRules=null,SunriseRules sunriseRules=null,MirrorRules mirrorRules=null,SoulRules soulRules=null,SwordRules swordRules=null,ElectricRules electricRules=null,PotionRules potionRules=null,FrostBoltRules frostRules=null)
    {
        if(rules==null || teamBySeat==null || actors==null || teamBySeat.Length!=actors.Length)
            throw new ArgumentException("Team roster and Bakko rules are required.");
        Movement=new NativeVesperPlayers(actors,spawns);
        Movement.LoadArenaMap(mapDirectory,mapGuid);
        hasMountRune=mapGuid==NativeVesperPlayers.TrainingMapGuid;
        this.vortexCenter=vortexCenter;
        if(startingHealth<=0 || startingHealth!=Math.Floor(startingHealth) || startingHealth>int.MaxValue)
            throw new ArgumentOutOfRangeException("startingHealth");
        if(selections==null || selections.Length!=actors.Length) throw new ArgumentException("One champion per seat required.");
        this.frostRules=frostRules;this.potionRules=potionRules;this.swordRules=swordRules;this.electricRules=electricRules;
        this.thornRules=thornRules;
        if(thornRules!=null){
            gripCurve=new RetailCurve(thornRules.GripDefinition,thornRules.GripCurve);
            gripCurve2=new RetailCurve(thornRules.GripDefinition,thornRules.GripCurve2);
        }
        this.ashkaRules=ashkaRules;
        champions=(ArenaChampion[])selections.Clone();
        this.radiantRules=radiantRules;this.sunriseRules=sunriseRules;this.mirrorRules=mirrorRules;this.soulRules=soulRules;
        this.equippedRites=new int[actors.Length][];
        if(equippedRites!=null && equippedRites.Length!=actors.Length)throw new ArgumentException("One loadout per seat required.");
        capacities=new int[actors.Length];
        var radii=new float[actors.Length];
        for(int i=0;i<actors.Length;i++) {
            var rites=equippedRites==null || equippedRites[i]==null?new int[0]:(int[])equippedRites[i].Clone();
            if(Array.Exists(rites,r=>!SupportsRite(champions[i],r)) || new HashSet<int>(rites).Count!=rites.Length)
                throw new ArgumentException("Invalid champion loadout.");
            this.equippedRites[i]=rites;
            switch(champions[i]) {
                case ArenaChampion.Alysia:
                    if(frostRules==null)throw new ArgumentException("Alysia rules are required.");
                    capacities[i]=frostRules.Health;radii[i]=frostRules.MapRadius;Movement.SetArenaSpeed(i,frostRules.WalkSpeed);break;
                case ArenaChampion.Lucie:
                    if(potionRules==null)throw new ArgumentException("Lucie rules are required.");
                    capacities[i]=potionRules.Health;radii[i]=potionRules.MapRadius;Movement.SetArenaSpeed(i,potionRules.WalkSpeed);break;
                case ArenaChampion.Freya:
                    if(electricRules==null)throw new ArgumentException("Freya rules are required.");
                    capacities[i]=electricRules.Health;radii[i]=electricRules.MapRadius;Movement.SetArenaSpeed(i,electricRules.Speed);break;
                case ArenaChampion.Raigon:
                    if(swordRules==null)throw new ArgumentException("Raigon rules are required.");
                    capacities[i]=swordRules.Health;radii[i]=swordRules.MapRadius;Movement.SetArenaSpeed(i,swordRules.Speed);break;
                case ArenaChampion.Poloma:
                    if(soulRules==null)throw new ArgumentException("Poloma rules are required.");
                    capacities[i]=soulRules.Health;radii[i]=soulRules.MapRadius;Movement.SetArenaSpeed(i,soulRules.WalkSpeed);break;
                case ArenaChampion.Zander:
                    if(mirrorRules==null)throw new ArgumentException("Zander rules are required.");
                    capacities[i]=mirrorRules.Health;radii[i]=mirrorRules.MapRadius;Movement.SetArenaSpeed(i,mirrorRules.Speed);break;
                case ArenaChampion.Sirius:
                    if(sunriseRules==null)throw new ArgumentException("Sirius rules are required.");
                    capacities[i]=sunriseRules.Health;radii[i]=(float)sunriseRules.MapRadius;
                    Movement.SetArenaSpeed(i,(float)sunriseRules.Speed);break;
                case ArenaChampion.Ulric:
                    if(radiantRules==null)throw new ArgumentException("Ulric rules are required.");
                    capacities[i]=radiantRules.Health;radii[i]=radiantRules.MapRadius;
                    Movement.SetArenaSpeed(i,radiantRules.MoveSpeed);break;
                case ArenaChampion.Illaoi: capacities[i]=NativeVesperSupport.MaxHealth;radii[i]=.5f;break;
                case ArenaChampion.Bakko: capacities[i]=(int)startingHealth;radii[i]=(float)rules.MapRadius;break;
                case ArenaChampion.Ashka:
                    if(ashkaRules==null)throw new ArgumentException("Ashka rules are required.");
                    Movement.SetArenaSpeed(i,(float)ashkaRules.MoveSpeed);
                    capacities[i]=ashkaRules.MaxHealth;radii[i]=(float)ashkaRules.MapRadius;break;
                case ArenaChampion.Thorn:
                    if(thornRules==null) throw new ArgumentException("Thorn's retail rules are required.");
                    capacities[i]=thornRules.MaxHealth;radii[i]=(float)thornRules.MapRadius;break;
                default: throw new ArgumentException("Unsupported champion.");
            }
        }
        Movement.SetArenaRadii(radii);
        this.bodyRadius=bodyRadius;
        bakko=rules;
        ids=(GameObjectId[])actors.Clone();
        starts=(Vector2[])spawns.Clone();
        teams=(int[])teamBySeat.Clone();
        input=new List<NativeTrainingInput>[actors.Length];
        lastSequence=new int[actors.Length];
        for(int i=0;i<actors.Length;i++) {
            input[i]=new List<NativeTrainingInput>();
            lastSequence[i]=-1;
        }
        Match=new ArenaMatch(teams,firstTick,this);
    }
    static Point FromNative(Vector2 p) {return new Point(p.X,p.Y);}
    static Vector2 ToNative(Point p) {return new Vector2((float)p.X,(float)p.Y);}

    internal static bool SupportsRite(ArenaChampion champion,int rite)
    {
        if(champion==ArenaChampion.Alysia)return rite==CrystallineLattice || rite==FigureSkating || rite==ArcticBlast || rite==Snowstorm || rite==ArcticCloak;
        if(champion==ArenaChampion.Lucie)return rite==Potency || rite==WeakeningToxic || rite==VampiricToxic || rite==Stimulant || rite==CompanionPotion || rite==Alacrity || rite==SiegeBarrier || rite==BlastShield;
        if(champion==ArenaChampion.Freya)return rite==ElectricConduction || rite==PositiveCharge || rite==Thunderbolt || rite==HammerTime || rite==LightningRod;
        if(champion==ArenaChampion.Raigon)return rite==RoyalDescent || rite==OverflowingPower || rite==BindingLight || rite==HeadlongRush || rite==Invigorate || rite==Duelist || rite==RiposteRite;
        if(champion==ArenaChampion.Sirius)return rite==SarosSlash || rite==DebilitatingSlash;
        if(champion==ArenaChampion.Poloma)return rite==SpiritWalkerRite || rite==GhostlyStrikeRite;
        if(champion==ArenaChampion.Zander)return rite==StackedDeckRite || rite==ArcaneShenanigans || rite==ShowdownRite;
        if(champion==ArenaChampion.Ulric) return rite==HammerKit.EnchantedWeapon || rite==InterveneRules.PenitenceRite;
        if(champion==ArenaChampion.Ashka) return rite==StockAshkaRules.WildfireRite || rite==StockAshkaRules.HeatRite || rite==StockAshkaRules.FireWardRite ||
            rite==StockAshkaRules.BlazeRite || rite==StockAshkaRules.MoltenCoreRite;
        if(champion==ArenaChampion.Thorn) return rite==StockThornRules.BranchOut || rite==NoEscape || rite==Lurker || rite==Subterranean || rite==Acupuncture || rite==StockThornRules.ParasiticStemsRite || rite==StockThornRules.SinisterSap || rite==StockThornRules.CreepingRoots || rite==StockThornRules.StranglingGrasp || rite==StockThornRules.WhiplashRite;
        return champion==ArenaChampion.Bakko && (rite==StockBakkoRules.DizzyingDashRite ||
            rite==StockBakkoRules.RagingRamRite || rite==StockBakkoRules.MammothStompRite);
    }

    public void ResetRound(int round)
    {
        roundStart=Match.LastTick;
        ClearRune();
        ResetClutches();
        if(championGrips!=null)for(int i=0;i<championGrips.Length;i++)if(BeingGripped(i))EndChampionGrip(i,false);
        if(entangled!=null)for(int i=0;i<entangled.Length;i++)if(entangled[i]!=null)EndEntangle(i,0);
        entangled=new Entangle[teams.Length];husks=new HuskState[teams.Length];burrows=new BurrowState[teams.Length];burrowReady=new int[teams.Length];
        networkRides=new NetworkRide[teams.Length];
        ResetDeadRoots();
        championGrips=new GripMotion[teams.Length];
        Movement.ResetArenaRound(roundStart,starts);
        Vitals=new NativeVesperSupport(Movement,capacities,bakko.RecoveryWindow);
        ResetSoulMarks();
        toxins=new ToxicStatus[teams.Length];
        barriers=new BarrierState[teams.Length];
        potionFlights.Clear();revitalized=new Revitalize[teams.Length];Potions=new PotionCast[teams.Length];Frost=new FrostCast[teams.Length];ResetChill();
        ResetFlashFreeze();
        prisms=new PrismShieldState[teams.Length];prismHasteHistory=new bool[teams.Length];
        if(potionRules!=null)Vitals.OutgoingHitDamage=(source,amount)=>
            amount*LucieDamageFactor(source);
        Vitals.AreAllies=(a,b)=>teams[a]==teams[b];
        Vitals.Died+=(target,source)=>{
            if(Killed!=null) Killed(target,source,damageType,source<0?vortexCenter:Movement.OriginForPeer(source));
        };
        illaoi=new NativeIllaoiCombat[teams.Length];
        Ashka=new StockAshkaCombat[teams.Length];
        ignites=new IgniteStatus[teams.Length];
        Thorn=new StockThornCombat[teams.Length];
        ResetLeaps();
        ResetPortals();Mirrors=new MirrorCast[teams.Length];Souls=new SoulCast[teams.Length];
        Charges=new ChargeCast[teams.Length];
        for(int i=0;i<Charges.Length;i++)Charges[i]=new ChargeCast();
        Vitals.MitigateFromPeer=(target,source,tick,damage)=>Untargetable(target)?0:illaoi[target]==null?damage:
            illaoi[target].ProtectWithBrace(target,source,tick,damage);
        Combat=new StockBakkoRoom(bakko);
        Combat.CanTarget=seat=>!Untargetable(seat);
        Combat.ResolveDamage=(owner,target,slot,damage)=>ApplyHit(owner,target,checked((int)damage),true,
            slot==StockBakkoCombat.Slot.WarAxe?bakko.WarObject:bakko.BloodObject);
        Combat.Terrain=(start,heading,length)=>Movement.WallDistance(ToNative(start),ToNative(heading),(float)length);
        Combat.Hit+=(owner,target,slot,amount)=>{if(Hit!=null) Hit(owner,target,slot,amount);};
        Defense=new StockBakkoDefense[teams.Length];stunnedUntil=new int[teams.Length];
        RadiantShields=new RadiantShield[teams.Length];
        if(frostRules!=null || thornRules!=null || mirrorRules!=null || electricRules!=null || potionRules!=null)previousBoltTargets=(Vector2[])starts.Clone();
        Swords=new SwordCast[teams.Length];Electric=new ElectricCast[teams.Length];
        vaultSlowEnds=new double[teams.Length];electricSlowEnd=new double[teams.Length];electricStaticEnd=new int[teams.Length];
        royalSlowEnd=new double[teams.Length];royalSlowDuration=new double[teams.Length];windShots.Clear();weakenExpires=new double[teams.Length];weakenFactors=new double[teams.Length];
        Hammers=new HammerCast[teams.Length];Sunrise=new SunriseCast[teams.Length];
        FavorUntil=new int[teams.Length];favorSource=new int[teams.Length];penitenceUntil=new int[teams.Length];
        if(radiantRules!=null || potionRules!=null)Vitals.HealingReceivedFraction=seat=>
            (radiantRules!=null && Match.LastTick<penitenceUntil[seat]?1-radiantRules.Intervene.HealingReduction:1)*
            (toxins[seat]!=null && toxins[seat].Weakening?1-potionRules.Toxic.HealReduction:1);
        ResetRadiantWaves();grandShots.Clear();catalystUntil=new int[teams.Length];bolts.Clear();heartsUntil=new int[teams.Length];if(BoltsReset!=null)BoltsReset();
        pushes=new SlamPush[teams.Length];snaredUntil=new int[teams.Length];
        dizzyingUntil=new int[teams.Length];
        WarShout=new StockWarShout(bakko,Movement,Vitals,teams);
        Vitals.AbsorbDamage=(seat,tick,damage)=>{
            if(catalystUntil[seat]>tick)damage*=1+mirrorRules.Grand.Amplify;
            if(heartsUntil[seat]>tick)damage*=1-mirrorRules.Cards.Fortify;
            damage=AbsorbHusk(seat,AbsorbBarrier(seat,AbsorbPrism(seat,AbsorbFrozen(seat,damage))));
            double remaining=WarShout.Absorb(seat,tick,AbsorbPortalShield(seat,AbsorbElectric(seat,tick,damage)));
            remaining=Ashka[seat]==null?remaining:Ashka[seat].AbsorbWard(tick,remaining);
            return AbsorbEntangle(seat,remaining);
        };
        for(int i=0;i<teams.Length;i++) {
            int seat=i;
            if(champions[i]==ArenaChampion.Alysia)Frost[i]=new FrostCast();
            if(champions[i]==ArenaChampion.Lucie)Potions[i]=new PotionCast{Charges=potionRules.MaxCharges};
            if(champions[i]==ArenaChampion.Freya){
                Electric[i]=new ElectricCast();
                Swords[i]=new SwordCast{Rules=electricRules.Bash};
            }
            if(champions[i]==ArenaChampion.Raigon)Swords[i]=new SwordCast{Rules=swordRules,Heavenly=new HeavenlyCast(),Retribution=new RetributionCast(),Parry=new ParryCast()};
            if(champions[i]==ArenaChampion.Poloma)Souls[i]=new SoulCast();
            if(champions[i]==ArenaChampion.Zander)Mirrors[i]=new MirrorCast{Range=(float)mirrorRules.MaxRange};
            if(champions[i]==ArenaChampion.Sirius){
                Sunrise[i]=new SunriseCast{Range=(float)sunriseRules.Range};
                Swords[i]=new SwordCast{Rules=sunriseRules.Crescent};
            }
            if(champions[i]==ArenaChampion.Ulric){
                var shield=RadiantShields[i]=new RadiantShield(radiantRules);
                Hammers[i]=new HammerCast(radiantRules.Hammer);
                shield.Discharged+=(charges,direction)=>QueueRadiantWave(seat,charges,direction);
            }
            double radius=champions[i]==ArenaChampion.Ashka?ashkaRules.SpellRadius:champions[i]==ArenaChampion.Illaoi?.5:champions[i]==ArenaChampion.Thorn?thornRules.SpellRadius:bodyRadius;
            if(RadiantShields[i]!=null)radius=radiantRules.SpellRadius;
            if(Mirrors[i]!=null)radius=mirrorRules.Body;
            if(Swords[i]!=null)radius=Swords[i].Rules.Body;
            if(Souls[i]!=null)radius=soulRules.Body;
            if(Frost[i]!=null)radius=frostRules.Body;
            if(Potions[i]!=null)radius=potionRules.Body;
            if(Electric[i]!=null)radius=electricRules.Body;
            if(Sunrise[i]!=null)radius=sunriseRules.Body;
            var fighter=Combat.Add(i,teams[i],FromNative(starts[i]),radius,capacities[i]);
            fighter.ReadHealth=()=>Vitals.HealthForPeer(seat);
            fighter.Combat.ReadEnergy=()=>Vitals.EnergyForPeer(seat);
            fighter.Combat.AwardEnergy=amount=>Vitals.GainEnergy(seat,amount);
            fighter.Combat.ProbeShield=ProbeShields;
            fighter.Combat.MeleeDenied=target=>BlockMelee(seat,target);
            if(champions[i]==ArenaChampion.Bakko) BindDefense(i);
            if(champions[i]==ArenaChampion.Illaoi) {
                var opposing=new List<int>();
                for(int j=0;j<teams.Length;j++) if(teams[j]!=teams[i]) opposing.Add(j);
                illaoi[i]=new NativeIllaoiCombat(Movement,Vitals,i,opposing.ToArray());
                illaoi[i].CanTarget=target=>!Untargetable(target);
                illaoi[i].BlockIdolStrike=target=>BlockMelee(seat,target);
            }
            if(champions[i]==ArenaChampion.Ashka){
                var fire=Ashka[i]=new StockAshkaCombat(ashkaRules,seat,teams[i],Array.IndexOf(equippedRites[i],StockAshkaRules.WildfireRite)>=0,
                    Array.IndexOf(equippedRites[i],StockAshkaRules.HeatRite)>=0);
                fire.Terrain=Combat.Terrain;fire.Shields=ProbeShields;
                fire.BlazeWall=(StockBakkoCombat.Point start,StockBakkoCombat.Point heading,double span,out StockBakkoCombat.Point normal)=>{
                    Vector2 n;
                    double distance=Movement.ProjectileWallDistance(ToNative(start),ToNative(heading),(float)span,(float)ashkaRules.BlazeMapRadius,out n);
                    normal=FromNative(n);return distance;
                };
                fire.AreaHit=target=>{
                    var skill=ashkaRules.Flamestrike;
                    ApplyHit(seat,target,skill.Damage,true,skill.Area);
                    Vitals.GainEnergy(seat,skill.Gain);
                    if(!IsAlive(target) || husks[target]!=null)return;
                    StunUntil(target,Match.LastTick+LeapTicks(skill.StunDuration));
                    if(AshkaStatus!=null)AshkaStatus(seat,target,skill.Stun,skill.Ability,skill.StunDuration,new Vector2());
                };
                fire.Impact=(source,target,skill)=>{
                    ApplyHit(source,target,skill.Damage,true,skill.Projectile);
                    if(skill.Healing>0)Vitals.Heal(source,skill.Healing);
                    Vitals.GainEnergy(source,skill.Gain);
                    if(IsAlive(target) && (skill==fire.Storm || skill==ashkaRules.Blaze || ignites[target]!=null)){
                        ignites[target]=new IgniteStatus{Source=source,Start=Match.LastTick};
                        if(AshkaStatus!=null)AshkaStatus(source,target,ashkaRules.Ignite,skill.Ability,ashkaRules.IgniteDuration,new Vector2());
                    }
                };
                fire.StormPush=(source,target,direction)=>AshkaKnockback(source,target,ToNative(direction),ashkaRules.Push,
                    fire.Storm.Ability,ashkaRules.PushRange,ashkaRules.PushDuration);
                fire.BlazePush=(source,target,direction)=>AshkaKnockback(source,target,ToNative(direction),ashkaRules.BlazePush,
                    ashkaRules.Blaze.Ability,ashkaRules.BlazePushRange,ashkaRules.BlazePushDuration);
                fire.BlazeConsumed=()=>{if(LeapStatusEnded!=null)LeapStatusEnded(ashkaRules.BlazeBuff,seat);};
            }
            if(champions[i]==ArenaChampion.Thorn) {
                var t=Thorn[i]=new StockThornCombat(thornRules,i,teams[i],Array.IndexOf(this.equippedRites[i],StockThornRules.BranchOut)>=0);
                t.HasSap=Array.IndexOf(this.equippedRites[i],StockThornRules.SinisterSap)>=0;
                t.WhiplashReleased=(tick,clock)=>StartWhiplash(seat,tick,clock);
                t.ClutchReleased=(origin,heading,length,clock)=>PlaceClutch(seat,origin,heading,length,clock);
                t.NetworkReleased=(tick,heading,length,clock)=>StartNetwork(seat,tick,ToNative(heading),length,clock);
                t.DeadReleased=(tick,heading,clock)=>StartDeadRoots(seat,tick,ToNative(heading),clock);
                t.RootReleased=(origin,heading,clock)=>LaunchRoots(seat,origin,heading,clock);
                t.CanAfford=cost=>Vitals.EnergyForPeer(seat)>=cost;
                t.SpendEnergy=cost=>Vitals.TrySpendEnergy(seat,cost);
                t.VolleyHit=(source,target,projectile,amount)=>ApplyHit(source,target,amount,true,projectile);
                t.Terrain=Combat.Terrain;
                t.ProbeShield=ProbeShields;
                t.MeleeDenied=target=>BlockMelee(seat,target);
                t.RedirectEnergy=Vitals.GainEnergy;
                t.HasParasiticStems=source=>Array.IndexOf(this.equippedRites[source],StockThornRules.ParasiticStemsRite)>=0;
                t.DrainHeal=(source,amount)=>Vitals.Heal(source,amount);
                t.Damage=(target,amount)=>ApplyHit(seat,target,amount,true,t.Current.Effect);
                t.DrainDamage=(source,target,amount)=>ApplyStatusDamage(source,target,Match.LastTick,thornRules.Barbs,amount);
                t.Heal=amount=>Vitals.Heal(seat,amount);
                t.GainEnergy=amount=>Vitals.GainEnergy(seat,amount);
                t.Released=release=>{
                    if(release.HitOrb)ClawOrb(seat,release,sunriseClock);
                    if(release.GrippedPeer.HasValue)StartChampionGrip(seat,release.GrippedPeer.Value,sunriseClock);
                    if(ThornReleased!=null)ThornReleased(seat,release);
                };
            }
            input[i].Clear();
        }
    }
    public bool IsAlive(int seat) {return Combat[seat].Health>0;}
    public float DistanceSquaredFromVortexCenter(int seat)
    {
        var d=Movement.OriginForPeer(seat)-vortexCenter;
        return Vector2.Dot(d,d);
    }
    public void ApplyVortexDamage(int seat,int amount)
    {
        damageType=1124727148;
        try{Vitals.PeriodicHit(seat,Match.LastTick,amount,-1,reducesRecovery:true);}
        finally{damageType=0;}
    }
    void AshkaKnockback(int source,int target,Vector2 direction,int type,int ability,double range,double seconds,Vector2? inputOffset=null)
    {
        if(!IsAlive(target) || husks[target]!=null)return;
        var origin=Movement.OriginForPeer(target);
        var end=origin+direction*(float)range+inputOffset.GetValueOrDefault();
        leapKnockbacks[target]=new LeapKnockback{Start=Match.LastTick,End=Match.LastTick+LeapTicks(seconds),
            Origin=origin,Endpoint=end,AllowCast=true,Curved=true,DurationSeconds=seconds,
            StartedSeconds=thornRules!=null && (ability==thornRules.Clutch.Ability || ability==thornRules.Whiplash.Ability)?(double?)sunriseClock:null,
            PriorProgress=ashkaRules!=null && ability==ashkaRules.Blaze.Ability?(float?)0:null};
        if(AshkaStatus!=null)AshkaStatus(source,target,type,ability,seconds,end);
    }
    void ApplyStatusDamage(int source,int target,int tick,int type,double amount){
        if(potionRules!=null)amount*=LucieDamageFactor(source);
        damageType=type;
        try{Vitals.PeriodicHit(target,tick,amount,source);}
        finally{damageType=0;}
    }
    internal double ApplyHit(int source,int target,double amount,bool direct,int type)
    {
        damageType=type;
        if(source>=0 && Electric[source]!=null && Electric[source].Shield>0 && Match.LastTick<Electric[source].ShieldEnd &&
            Array.IndexOf(equippedRites[source],PositiveCharge)>=0)amount*=1+electricRules.DamageBonus;
        if(source>=0 && weakenExpires[source]>sunriseClock)amount*=1-weakenFactors[source];
        var shell=husks[target];
        double prior=shell==null?0:shell.Remaining;
        try{
            double lost=Vitals.Hit(target,Match.LastTick,amount,direct,source);
            if(shell!=null && shell.Remaining<prior && direct && source>=0 && teams[source]!=teams[target] && thornRules.HuskTriggers.Contains(type))
                StingFromHusk(target,shell);
            return lost;
        }
        finally{damageType=0;}
    }

    // Accept only this connection's controlled actor. Inputs are staged until
    // the next host tick, so a cast by one seat never gets an earlier clock.
    public bool Submit(int seat,int sequence,NativeTrainingInput sample)
    {
        if(seat<0 || seat>=ids.Length || sample==null || !sample.Actor.Equals(ids[seat]) ||
           (Match.Phase!=ArenaMatchPhase.Fighting && Match.Phase!=ArenaMatchPhase.SuddenDeath) ||
           !IsAlive(seat) || sequence<=lastSequence[seat] || sample.Ack<roundStart ||
           sample.Ack>Match.LastTick) return false;
        lastSequence[seat]=sequence;
        input[seat].Add(new NativeTrainingInput{Actor=sample.Actor,Ack=sample.Ack,
            Direction=sample.Direction,CursorDirection=sample.CursorDirection,Movement=sample.Movement,Held=sample.Held,
            Pressed=sample.Pressed,CommandEndTime=sample.CommandEndTime,Hover=sample.Hover,
            HasAimLength=sample.HasAimLength,AimLength=sample.AimLength});
        return true;
    }

    public void Advance(int tick)
    {
        Advance(tick,tick/(double)ArenaRules.Hz);
    }
    // A replay encounter can restore the preceding snapshot for collision checks while
    // running the same input and effect handlers as a live room.
    internal void RestoreContactSnapshot(Vector2[] positions){
        Array.Copy(positions,previousBoltTargets,previousBoltTargets.Length);
    }
    internal void Advance(int tick,double simulationSeconds)
    {
        Match.Advance(tick,now=>{
            double previousClock=sunriseClock;
            sunriseClock=simulationSeconds;
            if(now==Match.PhaseStartTick && Match.Phase==ArenaMatchPhase.Fighting)priorRootClock=simulationSeconds-1.0/30;
            if(soulRules!=null){AdvanceGuides(now,simulationSeconds);AdvanceOtherSide(now);}
            if(frostRules!=null){AdvanceChill(simulationSeconds);AdvancePrisms(simulationSeconds);AdvanceStars(now,simulationSeconds,previousClock);}
            if(potionRules!=null)ExpireBarriers(simulationSeconds);
            if(thornRules!=null){AdvanceNetwork(now,simulationSeconds);AdvanceBurrows(now,simulationSeconds,priorRootClock);AdvanceDeadRoots(now,simulationSeconds);PrepareHusks(now,simulationSeconds);}
            AdvanceSoulDamage(now);
            ExpireGrasps(simulationSeconds);
            if(now==Match.PhaseStartTick && Match.Phase==ArenaMatchPhase.Fighting) Movement.OpenArenaGates();
            for(int seat=0;seat<ids.Length;seat++) {
                if(input[seat].Count>0 && IsAlive(seat))
                    Movement.Accept(seat,now,input[seat][input[seat].Count-1]);
                if(Sunrise[seat]!=null && !Sunrise[seat].Charged && simulationSeconds>=Sunrise[seat].RechargeAt)Sunrise[seat].Charged=true;
                if(Frost[seat]!=null)FrostInput(seat,now,simulationSeconds);
                if(Potions[seat]!=null)PotionInput(seat,now,simulationSeconds);
                if(Electric[seat]!=null)AdvanceElectric(seat,now);
                if(Swords[seat]!=null)SwordInput(seat,now);
                if(Souls[seat]!=null)AdvanceSoul(seat,now,simulationSeconds);
                if(Mirrors[seat]!=null)AdvanceMirror(seat,now,simulationSeconds);
                if(Sunrise[seat]!=null){
                    if(!IsAlive(seat) || !CanAct(seat,now))CancelSunrise(seat);
                    else foreach(var sample in input[seat])SunriseInput(seat,now,sample);
                    if(IsAlive(seat))AdvanceSunrise(seat,now);
                }
                if(RadiantShields[seat]!=null){
                    var shield=RadiantShields[seat];
                    if(!IsAlive(seat) || !CanAct(seat,now)){shield.Interrupt(IsAlive(seat));Hammers[seat].Cancel();Leaps[seat].Winding=false;}
                    else foreach(var sample in input[seat]){
                        if(RouteIntervene(seat,now,sample))continue;
                        shield.Input(now,sample);
                        Hammers[seat].Input(now,sample,shield.Active || shield.Winding);
                    }
                    shield.Advance(now);
                }
                if(Ashka[seat]!=null && (Leaps[seat].Winding || Leaps[seat].Flying && now<=Leaps[seat].Release+LeapTicks(Leaps[seat].Skill.Wait)))
                    foreach(var sample in input[seat])AimSearing(Leaps[seat],sample);
            }
            Movement.Advance(now,i=>IsAlive(i) && graspEnds[i]==0 && !BeingGripped(i) && (Electric[i]==null || now>=Electric[i].ClapEnd) && (Swords[i]==null || Swords[i].Retribution==null || !Swords[i].Retribution.Moving && !Swords[i].Retribution.Channeling) && CanMove(i,now) && !Charges[i].Active && (Mirrors[i]==null || !Mirrors[i].Winding && !Mirrors[i].Flying && !Mirrors[i].Prestige.Winding && !(Mirrors[i].CardWinding && Mirrors[i].GrandCast)) && (Sunrise[i]==null || !Sunrise[i].Active) && (!Leaps[i].Locked(now) || Hammers[i]!=null && Leaps[i].Winding) && (Defense[i]==null ||
                !(Defense[i].Dashing || Defense[i].Winding && Defense[i].Current==StockBakkoDefense.Slot.ShieldSlam)),
                seat=>BurrowSpeed(seat)*SpringSpeed(seat)*BarrierSpeed(seat)*RealmSpeed(seat)*SnaredMoveFraction(seat,now)*(Frost[seat]!=null?FrostMove(seat):Potions[seat]!=null && Potions[seat].Winding?(Potions[seat].LastAbility==potionRules.Clarity.Ability?(float)potionRules.Clarity.Movement:Potions[seat].LastAbility==potionRules.Toxic.Ability?0:(float)potionRules.CastMovement):Souls[seat]!=null && Souls[seat].Winding && Souls[seat].Active==SoulCast.Spell.Bolt?(float)soulRules.Slow:Souls[seat]!=null && Souls[seat].Winding && (Souls[seat].Active==SoulCast.Spell.Guide || Souls[seat].Active==SoulCast.Spell.GuideRecast)?(float)soulRules.Guide.CastSpeed:Mirrors[seat]!=null && Mirrors[seat].CardWinding?(float)mirrorRules.Cards.Slow:Ashka[seat]!=null?Ashka[seat].MovementFraction(now):Thorn[seat]!=null?(float)Thorn[seat].MovementFractionAt(simulationSeconds):
                Swords[seat]!=null && Swords[seat].Parry!=null && Swords[seat].Parry.Active?(Array.IndexOf(equippedRites[seat],Invigorate)>=0?1f:(float)(1-swordRules.Parry.Slow)):
                Swords[seat]!=null && Swords[seat].Winding?(float)Swords[seat].Skill.MoveFraction:
                Hammers[seat]!=null && Leaps[seat].Winding?(float)radiantRules.Intervene.CastMovement:
                Hammers[seat]!=null && Hammers[seat].Winding?(float)Hammers[seat].Skill.MoveFraction:(float)Combat[seat].Combat.MovementFraction));
            if(frostRules!=null)for(int i=0;i<ids.Length;i++)if(Frost[i]!=null)ReleaseFrost(i,now);
            if(soulRules!=null)AdvanceGuides(now,simulationSeconds,afterWalking:true);
            if(mirrorRules!=null)AdvancePortals(now,simulationSeconds);
            if(potionRules!=null){
                for(int i=0;i<ids.Length;i++)if(Potions[i]!=null)ReleasePotion(i,now,simulationSeconds);
                AdvancePotions(simulationSeconds);
            }
            AdvanceOrb(simulationSeconds);
            AdvancePushes(now);
            AdvanceChampionGrips(simulationSeconds);
            AdvanceLeaps(now);
            AdvanceDefense(now);
            for(int seat=0;seat<ids.Length;seat++)if(Swords[seat]!=null){
                if(Swords[seat].Retribution!=null)AdvanceRetribution(seat,now);
                AdvanceSword(seat,now);
                if(Electric[seat]!=null)LandClap(seat,now);
                AdvanceRiposte(seat,now);
            }
            for(int seat=0;seat<ids.Length;seat++)if(Hammers[seat]!=null)AdvanceHammer(seat,now);
            for(int seat=0;seat<ids.Length;seat++)AdvanceCharge(seat,now);
            WarShout.Advance(now);
            for(int seat=0;seat<ids.Length;seat++) {
                Combat.Move(seat,FromNative(Movement.OriginForPeer(seat)));
            }
            Combat.Advance(now-roundStart);
            for(int seat=0;seat<ids.Length;seat++) {
                if(IsAlive(seat) && CanAct(seat,now)) foreach(var sample in input[seat]) {
                    if(Frost[seat]!=null || RadiantShields[seat]!=null || Sunrise[seat]!=null || Mirrors[seat]!=null || Souls[seat]!=null || Swords[seat]!=null || Electric[seat]!=null || Potions[seat]!=null)continue;
                    if(illaoi[seat]!=null) {illaoi[seat].Press(now,sample);continue;}
                    var aim=FromNative(sample.Direction);
                    if(Ashka[seat]!=null){
                        if(RouteSearing(seat,now,sample))continue;
                        Ashka[seat].Input(now,aim,(sample.Pressed&InputFlags.Interrupt)!=0,
                            ((sample.Pressed|sample.Held)&InputFlags.Ability1)!=0,
                            (sample.Pressed&InputFlags.Ability2)!=0,(sample.Held&InputFlags.Move)!=0 && sample.Movement.LengthSquared()>.001f,
                            (sample.Pressed&InputFlags.Ability4)!=0 && (sample.Held&InputFlags.EX)==0,
                            sample.HasAimLength?(double?)sample.AimLength:null);
                        continue;
                    }
                    if(Thorn[seat]!=null) {
                        var hero=Thorn[seat];
                        hero.Aim(aim);
                        if(sample.HasAimLength && !float.IsNaN(sample.AimLength))hero.CursorLength=sample.AimLength;
                        if((sample.Pressed&InputFlags.Interrupt)!=0) hero.Cancel(now);
                        else if((sample.Pressed&InputFlags.Ability7)!=0){
                            if(Vitals.EnergyForPeer(seat)>=thornRules.Dead.Cost)hero.PressDead(now,aim,priorRootClock);
                        }
                        else if((sample.Pressed&InputFlags.EXAbility2)!=0 || (sample.Pressed&InputFlags.Ability3)!=0 && ((sample.Held|sample.Pressed)&InputFlags.EX)!=0){
                            if(Vitals.EnergyForPeer(seat)>=thornRules.Network.Cost)hero.PressNetwork(now,aim,burrowReady[seat],priorRootClock);
                        }
                        else if((sample.Pressed&InputFlags.EXAbility1)!=0 ||
                                (sample.Pressed&InputFlags.Ability2)!=0 && (sample.Held&InputFlags.EX)!=0)
                            hero.PressDire(now,aim,true);
                        else if(((sample.Pressed|sample.Held)&(InputFlags.Ability4|InputFlags.EX))==InputFlags.Ability4){
                            if(WhiplashAvailable(seat))hero.PressWhiplash(now,aim,priorRootClock);
                            else hero.PressClutch(now,aim,priorRootClock);
                        }
                        else if(((sample.Pressed|sample.Held)&(InputFlags.Ability5|InputFlags.EX))==InputFlags.Ability5)hero.PressRoots(now,aim,priorRootClock);
                        else if((sample.Pressed&InputFlags.Ability2)!=0) hero.PressDire(now,aim);
                        else if(((sample.Pressed|sample.Held)&InputFlags.Ability1)!=0) hero.Press(now,aim);
                        continue;
                    }
                    if(RouteCharge(seat,now,sample) || RouteLeap(seat,now,sample) || RouteDefense(seat,now,sample,aim))continue;
                    if((sample.Pressed&InputFlags.Interrupt)!=0) Combat.Cancel(seat);
                    else if((sample.Pressed&InputFlags.Ability2)!=0) Combat.Press(seat,StockBakkoCombat.Slot.BloodAxe,aim);
                    else if(((sample.Pressed|sample.Held)&InputFlags.Ability1)!=0) Combat.Press(seat,StockBakkoCombat.Slot.WarAxe,aim);
                }
                input[seat].Clear();
            }
            for(int seat=0;seat<ids.Length;seat++) if(Thorn[seat]!=null || Ashka[seat]!=null) {
                if(!IsAlive(seat)){
                    if(Thorn[seat]!=null)Thorn[seat].Cancel(now);
                    else{Ashka[seat].Cancel();Ashka[seat].ClearBlaze(now);}
                }
                var bodies=new StockThornCombat.Body[ids.Length];
                for(int j=0;j<ids.Length;j++){
                    var from=Movement.WalkStartForContact(j);
                    bodies[j]=new StockThornCombat.Body{Peer=j,Team=teams[j],Position=FromNative(Movement.OriginForPeer(j)),
                        WalkStart=from.HasValue?(StockBakkoCombat.Point?)FromNative(from.Value):null,
                        Radius=Combat[j].Radius,Alive=IsAlive(j) && !Untargetable(j)};
                }
                var origin=FromNative(Movement.OriginForPeer(seat));
                if(Thorn[seat]!=null){
                    StockThornCombat.Body? orbBody=null;
                    if(Orb!=null && Orb.Health>0)
                        orbBody=new StockThornCombat.Body{Position=FromNative(Orb.Position),Radius=bakko.RuneRadius};
                    Thorn[seat].Advance(now,origin,bodies,orbBody,simulationSeconds);
                }
                else Ashka[seat].Advance(now,origin,bodies);
            }
            for(int target=0;target<ignites.Length;target++){
                var burn=ignites[target];
                if(burn==null)continue;
                if(!IsAlive(target)){ignites[target]=null;continue;}
                int age=now-burn.Start;
                int duration=LeapTicks(ashkaRules.IgniteDuration);
                int due=burn.Pulses==0?1:burn.Pulses*duration/(ashkaRules.IgnitePulses-1);
                if(age>=due){
                    ApplyStatusDamage(burn.Source,target,now,ashkaRules.Ignite,ashkaRules.IgniteDamage);
                    if(++burn.Pulses==ashkaRules.IgnitePulses)ignites[target]=null;
                }
            }
            foreach(var champion in illaoi) if(champion!=null) {
                champion.Advance(now);
                while(champion.Cues.Count>0) {
                    var cue=champion.Cues.Dequeue();
                    if(ChampionCue!=null) ChampionCue(cue);
                }
            }
            AdvanceRadiantWaves(now,simulationSeconds);
            if(potionRules!=null)AdvanceToxic(now,simulationSeconds);
            AdvanceClutches(now,simulationSeconds);
            AdvanceWhiplash(now,simulationSeconds);
            AdvanceBolts(now,simulationSeconds);
            if(frostRules!=null)PublishChill();
            if(thornRules!=null){AdvanceEntangles(now,simulationSeconds);priorRootClock=simulationSeconds;}
            AdvanceGrandShots(now,simulationSeconds);
            if(swordRules!=null)AdvanceWinds(now);
            if(soulRules!=null)for(int seat=0;seat<ids.Length;seat++)MovePixie(seat,simulationSeconds);
            if(previousBoltTargets!=null)for(int seat=0;seat<ids.Length;seat++)previousBoltTargets[seat]=Movement.OriginForPeer(seat);
        });
    }
}
