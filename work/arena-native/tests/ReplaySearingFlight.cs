using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal static class ReplaySearingFlight
{
    public sealed class Case {
        public string Map {get;set;}
        public float[] Origin {get;set;}
        public float[] InitialAim {get;set;}
        public float[] LockedAim {get;set;}
        public float[] Victim {get;set;}
        public bool FireWard {get;set;}
    }
    static Vector2 Point(float[] v){return new Vector2(v[0],v[1]);}
    static void Require(bool test,string message){if(!test)throw new InvalidOperationException(message);}
    static object Run(string game,StockBakkoRules rules,StockAshkaRules ashka,Case c,bool controls){
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var origin=Point(c.Origin);
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,new[]{origin,Point(c.Victim),Point(c.Victim),origin+new Vector2(-9,0)},
            Path.Combine(game,@"Battlerite\Maps"),c.Map,new Vector2(),rules,260,.7,0,
            new[]{ArenaChampion.Ashka,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},null,
            c.FireWard?new[]{new[]{StockAshkaRules.FireWardRite},null,null,null}:null,ashka);
        int tick=0,seq=0,release=-1,locked=-1;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        room.LeapStatus+=(owner,target,type,ability,ticks,seconds,end,dir)=>{
            Require(owner==0 && target==0 && type==46 && ability==47,"Wrong Searing Flight travel object");release=room.Match.LastTick;
        };
        room.SearingDestination+=(seat,remaining,end,dir)=>{locked=room.Match.LastTick;};
        int wardTick=-1;
        room.AshkaStatus+=(source,target,type,ability,seconds,end)=>{
            Require(source==0 && target==0 && type==400055458 && ability==47 && seconds==3,"Unexpected Searing Flight status");
            wardTick=room.Match.LastTick;
        };
        Action<InputFlags,float[]> press=(flags,aim)=>{
            var delta=Point(aim)-origin;
            Require(room.Submit(0,++seq,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=delta.Normalized,
                AimLength=delta.Length(),HasAimLength=true,Pressed=flags}),"Rejected flight input");
            room.Advance(tick++);
        };
        if(controls){
            press(InputFlags.Ability3,c.InitialAim);press(InputFlags.Interrupt,c.InitialAim);
            Require(!room.Leaps[0].Winding && room.Leaps[0].Ready==0,"Interrupted flight spent cooldown");
            press(InputFlags.Ability2,c.InitialAim);
            Require(room.Ashka[0].Winding,"Missing Fire Storm windup");
        }
        int start=tick;press(InputFlags.Ability3,c.InitialAim);
        Require(!room.Ashka[0].Winding,"Flight left previous windup active");
        while(release<0 && tick<=start+6)room.Advance(tick++);
        Require(release==start+3,"Unexpected flight release tick");
        if(controls)Require(room.Vitals.Hit(0,release,10,true,1)==0,"Airborne Ashka took direct damage");
        var poses=new List<float[]>{new[]{origin.X,origin.Y}};
        while(room.Leaps[0].Flying && tick<release+32){
            int age=tick-release;
            if(age==6)press(InputFlags.None,c.LockedAim);
            else if(controls && age==7)press(InputFlags.Ability1,c.InitialAim);
            else room.Advance(tick++);
            var pos=room.Movement.OriginForPeer(0);poses.Add(new[]{pos.X,pos.Y});
        }
        var leap=room.Leaps[0];
        var caster=room.Ashka[0];
        double landingShield=caster.WardRemaining(leap.Land);
        Require(c.FireWard?wardTick==leap.Land && landingShield==16:wardTick==-1 && landingShield==0,"Fire Ward loadout or landing");
        Require(!leap.Flying && locked==release+6 && leap.Ready==release+270,"Flight lock or cooldown");
        if(controls){
            Require(leap.Land==release+19 && (room.Movement.OriginForPeer(0)-Point(c.LockedAim)).Length()<.02,
                "Flight ignored the updated aim or distance-dependent travel time");
            Require(room.Vitals.HealthForPeer(1)==250 && room.Vitals.HealthForPeer(2)==260 && room.Vitals.EnergyForPeer(0)==5,"Flight landing damage, team filtering or energy");
            Require(!room.Ashka[0].Winding && room.Ashka[0].CastCount==1,"Expected exactly one release");
            press(InputFlags.Ability3,c.InitialAim);Require(!leap.Winding,"Flight ignored cooldown");
            press(InputFlags.Ability1,c.InitialAim);Require(room.Ashka[0].Winding,"Ashka remained locked after landing");
            if(c.FireWard){
                int expired=0;caster.WardBroken=()=>expired++;
                Require(caster.WardRemaining(leap.Land+89)==16 && caster.WardRemaining(leap.Land+90)==0,"Fire Ward lifetime");
                Require(room.Vitals.PeriodicHit(0,tick,5.5,1)==0 && caster.WardRemaining(tick)==10.5,"Fire Ward fractional absorption");
                Require(room.Vitals.Hit(0,tick,15,true,1)==4.5 && caster.WardRemaining(tick)==0 && expired==1,"Fire Ward break and overflow");
                Require(room.Vitals.Hit(0,tick,2,true,1)==2 && expired==1,"Broken Fire Ward absorbed twice");
            }
        }
        return new{windup=release-start,lockAge=locked-release,landAge=leap.Land-release,
            waitSeconds=ashka.Searing.Wait,flightSeconds=leap.TravelSeconds,durationHundredths=leap.TravelDurationHundredths,
            wardStartAge=wardTick<0?(int?)null:wardTick-release,landingShield,poses};
    }
    internal static void Check(string game,StockBakkoRules rules){
        var ashka=StockAshkaRules.Load(game);
        foreach(bool ward in new[]{false,true})
            Run(game,rules,ashka,new Case{Map="0f4882342aed82c4aa7da471c1990591",FireWard=ward,
                Origin=new float[]{-3,0},InitialAim=new float[]{-3,8},LockedAim=new float[]{1,0},Victim=new float[]{1,0}},true);
        Console.WriteLine("PASS Fire Ward equipped and unequipped, self shield on landing, expiry, fractional absorption and overflow.");
        Console.WriteLine("PASS Searing Flight normal Space input, priority, aim lock, airborne protection, landing and cooldown.");
        Console.WriteLine("PASS Searing Fire "+new JavaScriptSerializer().Serialize(CheckSearingFire(game,rules,ashka)));
    }
    internal static object CheckSearingFire(string game,StockBakkoRules rules,StockAshkaRules ashka){
        var ids=new[]{new GameObjectId(200,1),new GameObjectId(210,1),new GameObjectId(212,1),new GameObjectId(214,1)};
        var points=new[]{new Vector2(-3,0),new Vector2(1.5f,0),new Vector2(1,1),new Vector2(1,2.6f)};
        var room=new TeamArenaWorld(new[]{1,2,1,2},ids,points,Path.Combine(game,@"Battlerite\Maps"),
            "0f4882342aed82c4aa7da471c1990591",new Vector2(),rules,260,.7,0,
            new[]{ArenaChampion.Ashka,ArenaChampion.Bakko,ArenaChampion.Bakko,ArenaChampion.Bakko},null,null,ashka);
        int tick=0,seq=0;
        while(room.Match.Phase!=ArenaMatchPhase.Fighting)room.Advance(tick++);
        Action<InputFlags,InputFlags> press=(pressed,held)=>{
            Require(room.Submit(0,++seq,new NativeTrainingInput{Actor=ids[0],Ack=room.Match.LastTick,Direction=new Vector2(1,0),
                AimLength=4,HasAimLength=true,Pressed=pressed,Held=held}),"EX input rejected");
            room.Advance(tick++);
        };
        Action<int> through=end=>{while(tick<=end)room.Advance(tick++);};
        var leap=room.Leaps[0];var caster=room.Ashka[0];int land=-1,release=-1;
        var pushed=new List<int>();var fired=new List<int>();
        room.LeapStatus+=(source,target,type,ability,ticks,seconds,end,dir)=>{
            Require(type==1054338869 && ability==7984539 && source==0 && target==0,"EX travel identity");
            release=room.Match.LastTick;
        };
        room.AshkaStatus+=(source,target,type,ability,seconds,end)=>{
            Require(source==0 && ability==7984539,"EX status attribution");
            if(type==1468608445 && target==0 && Math.Abs(seconds-4)<.0001)land=room.Match.LastTick;
            if(type==39 && Math.Abs(seconds-.3)<.0001)pushed.Add(target);
        };
        caster.Launched=shot=>{Require(shot.Skill.Projectile==1196096488,"Transformed shot lost its projectile");fired.Add(shot.Skill.Ability);};
        press(InputFlags.EXAbility1,0);Require(!leap.Winding && leap.Ready==0,"EX accepted without energy");
        room.Vitals.GainEnergy(0,50);
        press(InputFlags.EXAbility1,0);Require(leap.Winding && leap.Skill==ashka.SearingFire,"Direct EX binding");
        press(InputFlags.Interrupt,0);Require(!leap.Winding && room.Vitals.EnergyForPeer(0)==50 && leap.Ready==0,"Canceled EX cost");
        room.Vitals.Hit(0,tick,42,true,1);double wounded=room.Vitals.HealthForPeer(0);
        press(InputFlags.Ability3,InputFlags.EX);Require(leap.Winding && room.Vitals.EnergyForPeer(0)==50,"Modifier or early spend");
        through(leap.Release);
        Require(release==leap.Release && room.Vitals.EnergyForPeer(0)==0 && leap.Ready==release+270,"EX release cost or cooldown");
        through(release+32);
        Require(land==leap.Land && pushed.Count==2 && pushed.Contains(1) && pushed.Contains(3),"EX buff or push targets");
        Require(room.Vitals.HealthForPeer(1)==250 && room.Vitals.HealthForPeer(2)==260 && room.Vitals.HealthForPeer(3)==260,"EX separate damage radius");
        Require(Math.Abs(room.Movement.OriginForPeer(1).X-3.5)<.06 && Math.Abs(room.Movement.OriginForPeer(3).Y-4.6)<.06,"EX radial displacement");
        press(InputFlags.Ability3,0);Require(!leap.Winding,"EX shared Space cooldown");
        press(InputFlags.Ability1,0);through(tick+16);
        Require(fired.Count==1 && fired[0]==1927513947 && room.Vitals.HealthForPeer(1)==235 && room.Vitals.HealthForPeer(0)==wounded+15,"First pure hit or healing");
        through(caster.PureReadyTick);
        press(InputFlags.Ability1,0);through(tick+16);
        Require(fired.Count==2 && fired[1]==1652116917 && room.Vitals.HealthForPeer(1)==220 && room.Vitals.HealthForPeer(0)==wounded+30,"Second pure hit or healing");
        through(land+118);press(InputFlags.Ability1,0);
        Require(caster.Winding && caster.Skill==ashka.PureChain[0],"Last transformed cast");
        through(land+120);Require(caster.SelectedPrimary(land+120)==ashka.Chain[0],"Buff expiry");
        through(land+136);Require(fired.Count==3 && room.Vitals.HealthForPeer(1)==205 && room.Vitals.EnergyForPeer(0)==0,"Cast crossing expiry");
        return new{gameplayVersion=410,scope="Private room simulation. Empty loadout, direct and modifier EX controls.",
            release,land,pushed,abilities=fired,
            endingTargetHp=room.Vitals.HealthForPeer(1),endingCasterHp=room.Vitals.HealthForPeer(0),initialWoundedHp=wounded,
            endingEnergy=room.Vitals.EnergyForPeer(0),sharedCooldownTicks=leap.Ready-release,buffExpires=land+120};
    }
    internal static void Originals(string game,string path){
        var codec=new JavaScriptSerializer();
        var rules=StockBakkoRules.Load(game);var ashka=StockAshkaRules.Load(game);
        foreach(var c in codec.Deserialize<Case[]>(File.ReadAllText(path)))Console.WriteLine(codec.Serialize(Run(game,rules,ashka,c,false)));
    }
}
