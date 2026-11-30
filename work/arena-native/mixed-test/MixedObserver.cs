using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

public static partial class TrainingWireProfile
{
    static readonly int[] mixedIds = { 200, 210, 212, 214, 216, 218 };
    static readonly MethodInfo mixedRead = typeof(GameClient).BaseType.GetMethod("TryGetState", Any, null,
        new[] { typeof(GameObjectId), typeof(string), typeof(GameValue).MakeByRefType() }, null);
    static readonly Vector2[] mixedPositions = new Vector2[6];
    static readonly int[] mixedHealth = new int[6], mixedTypes = new int[6];
    static readonly string[] mixedArgs = Environment.GetCommandLineArgs();
    static readonly bool fireballDrill=Array.IndexOf(mixedArgs,"-mixedFireballProof")>=0;
    static readonly bool redComeback=Array.IndexOf(mixedArgs,"-mixedRedComeback")>=0;
    static readonly bool searingDrill=Array.IndexOf(mixedArgs,"-mixedSearingProof")>=0;
    static readonly bool flamestrikeDrill=Array.IndexOf(mixedArgs,"-mixedFlamestrikeProof")>=0;
    static readonly bool moltenDrill=Array.IndexOf(mixedArgs,"-mixedMoltenProof")>=0;
    static readonly bool radiantDrill=Array.IndexOf(mixedArgs,"-mixedRadiantProof")>=0;
    static readonly bool hammerDrill=Array.IndexOf(mixedArgs,"-mixedHammerProof")>=0;
    static readonly bool interveneDrill=Array.IndexOf(mixedArgs,"-mixedInterveneProof")>=0;
    static Vector2 mirrorOrigin;
    static readonly bool sunriseDrill=Array.IndexOf(mixedArgs,"-mixedSunriseProof")>=0;
    static readonly bool grandDrill=Array.IndexOf(mixedArgs,"-mixedGrandProof")>=0;
    static readonly bool prestigeDrill=Array.IndexOf(mixedArgs,"-mixedPrestigeProof")>=0;
    static readonly bool soulLinkDrill=Array.IndexOf(mixedArgs,"-mixedSoulLinksProof")>=0;
    static readonly bool pixieDrill=Array.IndexOf(mixedArgs,"-mixedPixieProof")>=0;
    static readonly bool realmDrill=Array.IndexOf(mixedArgs,"-mixedOtherSideProof")>=0;
    static readonly bool guideDrill=Array.IndexOf(mixedArgs,"-mixedGuideProof")>=0;
    static readonly bool heavenlyDrill=Array.IndexOf(mixedArgs,"-mixedHeavenlyProof")>=0;
    static readonly bool windDrill=Array.IndexOf(mixedArgs,"-mixedWindProof")>=0;
    static readonly bool retributionDrill=Array.IndexOf(mixedArgs,"-mixedRetributionProof")>=0;
    static readonly bool parryDrill=Array.IndexOf(mixedArgs,"-mixedParryProof")>=0;
    static readonly bool toxicDrill=Array.IndexOf(mixedArgs,"-mixedToxicProof")>=0;
    static readonly bool barrierDrill=Array.IndexOf(mixedArgs,"-mixedBarrierProof")>=0;
    static readonly bool electricDrill=Array.IndexOf(mixedArgs,"-mixedElectricProof")>=0;
    static readonly bool bashDrill=Array.IndexOf(mixedArgs,"-mixedBashProof")>=0;
    static readonly bool clapDrill=Array.IndexOf(mixedArgs,"-mixedClapProof")>=0;
    static readonly bool maceDrill=Array.IndexOf(mixedArgs,"-mixedMaceProof")>=0;
    static readonly bool riposteDrill=Array.IndexOf(mixedArgs,"-mixedRiposteProof")>=0;
    static int windFunded=-1;
    static readonly bool portalDrill=Array.IndexOf(mixedArgs,"-mixedPortalProof")>=0;
    static readonly bool swordDrill=Array.IndexOf(mixedArgs,"-mixedSwordProof")>=0;
    static readonly bool orbDrill=Array.IndexOf(mixedArgs,"-mixedOrbProof")>=0;
    static readonly bool whipDrill=Array.IndexOf(mixedArgs,"-mixedWhiplashProof")>=0;
    static readonly bool vaultDrill=Array.IndexOf(mixedArgs,"-mixedVaultProof")>=0;
    static readonly bool huskDrill=Array.IndexOf(mixedArgs,"-mixedHuskProof")>=0;
    static readonly bool burrowDrill=Array.IndexOf(mixedArgs,"-mixedBurrowProof")>=0;
    static readonly bool networkDrill=Array.IndexOf(mixedArgs,"-mixedRootNetworkProof")>=0;
    static readonly bool deadDrill=Array.IndexOf(mixedArgs,"-mixedDeadRootsProof")>=0;
    static bool sawVaultEnergy;
    static int vaultFunded=-1;
    static readonly bool graspDrill=Array.IndexOf(mixedArgs,"-mixedGraspProof")>=0;
    static readonly bool clutchDrill=Array.IndexOf(mixedArgs,"-mixedClutchProof")>=0;
    static readonly bool entangleDrill=Array.IndexOf(mixedArgs,"-mixedEntangleProof")>=0;
    static readonly bool clarityDrill=Array.IndexOf(mixedArgs,"-mixedClarityProof")>=0;
    static readonly bool gripDrill=Array.IndexOf(mixedArgs,"-mixedGripProof")>=0;
    static readonly bool gripEdge=Array.IndexOf(mixedArgs,"-mixedGripEdge")>=0;
    static readonly bool frostBoltDrill=Array.IndexOf(mixedArgs,"-mixedFrostBolt")>=0;
    static readonly bool iceLanceDrill=Array.IndexOf(mixedArgs,"-mixedIceLance")>=0;
    static readonly bool flashFreezeDrill=Array.IndexOf(mixedArgs,"-mixedFlashFreeze")>=0;
    static readonly bool prismDrill=Array.IndexOf(mixedArgs,"-mixedPrism")>=0;
    static readonly bool kitCycleDrill=Array.IndexOf(mixedArgs,"-mixedKitCycle")>=0;
    // Live isolated drills (-mixedDrillPlan <schedule.txt>, from mixed-test/drill_schedule.py). The host stages each drill
    // (positions, loadout, preconditions) at the same schedule ages; this seat only sends the drill's timed inputs.
    sealed class DrillInput{public int K,Seat,Age,Hold;public InputFlags Flags;public Vector2 Aim;public float Length;}
    sealed class DrillWindow{public int K,Start,Window;public Vector2[] Face=new Vector2[6];}
    static readonly List<DrillWindow> drillWindows=new List<DrillWindow>();
    static readonly List<DrillInput> drillInputs=new List<DrillInput>();
    static readonly string drillPlan=LoadDrillPlan();
    const int DrillSettle=30;
    static string LoadDrillPlan()
    {
        int at=Array.IndexOf(mixedArgs,"-mixedDrillPlan");
        if(at<0 || at+1>=mixedArgs.Length)return null;
        var ic=CultureInfo.InvariantCulture;
        foreach(var line in File.ReadAllLines(mixedArgs[at+1])){
            var f=line.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);if(f.Length<2)continue;
            int k=int.Parse(f[1]);
            if(f[0]=="drill"){var w=new DrillWindow{K=k,Start=int.Parse(f[3]),Window=int.Parse(f[4])};for(int i=0;i<6;i++)w.Face[i]=new Vector2(1,0);drillWindows.Add(w);}
            else if(f[0]=="seat"){int seat=int.Parse(f[2]);if(seat<6)drillWindows[k].Face[seat]=new Vector2(float.Parse(f[6],ic),float.Parse(f[7],ic));}
            else if(f[0]=="input"){
                var flag=(InputFlags)Enum.Parse(typeof(InputFlags),f[5]);
                // EX = the EX modifier with that slot's key (EXAbility1/2 are the champion's first/second EX slot, not M2/Space)
                if(f[6]=="1")flag=flag|InputFlags.EX;
                drillInputs.Add(new DrillInput{K=k,Seat=int.Parse(f[2]),Age=int.Parse(f[3]),Hold=int.Parse(f[4]),Flags=flag,
                    Aim=new Vector2(float.Parse(f[7],ic),float.Parse(f[8],ic)),Length=float.Parse(f[9],ic)});
            }
        }
        return mixedArgs[at+1];
    }
    // Client cast check (retail #f.#mY.#WX, the check the client runs before predicting a cast and incrementing its cast counter)
    // for every slot-bound ability row of the local hero, logged when this seat presses in a drill (mixed-castcheck.csv).
    // Values (#f.#KY): 0 ok, 2 energy, 3 cooldown/charges, 6 gcd, 7 interrupted, 10 casting, 12 channel, 13 spellBlocked,
    // 15 forceReleaseInput, 16 timeScale, 17 blessings.
    static int lastCheck=-1;static StreamWriter castCheck;
    static readonly BindingFlags CcAll=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static void CastCheckLog(int k,int local,InputFlags flags)
    {
        string res;
        try{
            var asm=typeof(GameClient).Assembly;
            var coreT=asm.GetType("#vNb.#b");var tccT=asm.GetType("#pcc.#Tcc");var cmT=asm.GetType("#f.#cm");var ofT=asm.GetType("#vNb.#of");var mY=asm.GetType("#f.#mY");
            object core=mixedWorld;
            var id=new GameObjectId((uint)(300+3*mixedSeat),1);
            MethodInfo getType=null,h0b=null,wx=null;
            foreach(var m in coreT.GetMethods(CcAll)){var ps=m.GetParameters();
                if(m.Name=="GetTypeId" && ps.Length==1 && ps[0].ParameterType==typeof(GameObjectId))getType=m;
                if(m.Name=="#H0b" && ps.Length==2 && ps[0].ParameterType==typeof(GameObjectId) && ps[1].ParameterType==typeof(int))h0b=m;}
            foreach(var m in mY.GetMethods(CcAll))if(m.Name=="#WX" && m.GetParameters().Length==4)wx=m;
            ConstructorInfo tccCtor=null;foreach(var c in tccT.GetConstructors(CcAll))if(c.GetParameters().Length==5)tccCtor=c;
            var typeId=getType.Invoke(core,new object[]{id});
            var self=tccCtor.Invoke(new object[]{core,id,typeId,new GameObjectId(),false});
            ConstructorInfo ofCtor=null;foreach(var c in ofT.GetConstructors(CcAll)){var ps=c.GetParameters();if(ps.Length==2 && ps[1].ParameterType.Name=="StateTableId")ofCtor=c;}
            MethodInfo ofGet=null;foreach(var m in ofT.GetMethods(CcAll)){var ps=m.GetParameters();if(m.Name=="Get" && !m.IsGenericMethod && ps.Length==1 && ps[0].ParameterType==typeof(int) && m.ReturnType==typeof(GameValue))ofGet=m;}
            var rows=CcList(h0b,core,id,"Abilities");var slots=CcList(h0b,core,id,"AbilitySlots");
            ConstructorInfo cmCtor=cmT.GetConstructors(CcAll)[0];
            var sb=new System.Text.StringBuilder();
            int slotHash=StunShared.MurMurHash3.Hash("SlotId");
            for(int si=0;si<slots.Count;si++){
                var st=CcTable(ofCtor,core,slots[si]);
                int row=(int)(GameValue)ofGet.Invoke(st,new object[]{slotHash});
                if(row<0 || row>=rows.Count)continue;
                var table=CcTable(ofCtor,core,rows[row]);
                var cm=cmCtor.Invoke(new object[]{table,self});
                var args=new object[]{core,self,cm,null};
                int ky=Convert.ToInt32(wx.Invoke(null,args));
                sb.Append(" s"+si+"r"+row+"="+ky);
            }
            res=sb.ToString();
        }catch(Exception e){var x=e.InnerException??e;res=" err "+x.GetType().Name+": "+x.Message;}
        if(castCheck==null)castCheck=LogFile("mixed-castcheck.csv","tick,drill,local,flags,checks");
        castCheck.WriteLine(mixedTick+","+k+","+local+","+(int)flags+","+res);
    }
    // Client cast path probes (mixed-castqueue.csv), written from Cecil hooks in the client's own cast code (ObserveTopbar.cs):
    // "ay" = local-player cast intake #f.#JY.#AY ran (with the hero's queue/counter fields), "dy" = queue step #f.#JY.#DY,
    // "wx" = every client cast check #f.#mY.#WX result (#KY) with the ability row it checked. Only around drill presses.
    static StreamWriter castQueue;static bool cqActive,cqInCheck;static int cqTick,cqDrill,cqLocal;
    static readonly string[] CqHero={"WantsToCastCounter","WantsToCastSlot","AbilitySlotQueued","AbilityQueueTime","LastInputFlags","LastInputFlagsFromCommand",
        "LastClientCastCounter","ServerInterruptCounter","ClientInterruptCastCounter","CastingAbilityType","GlobalCooldownLeft","IsInterrupted","ChannelObject","Energy","IsDead","TryingToCast"};
    static readonly string[] CqRow={"InputPressedCounter","InputPressedCounterAtLastCast","AbilityCastCounter","CooldownEndTime","Charges"};
    static readonly Dictionary<Type,FieldInfo> cqOfField=new Dictionary<Type,FieldInfo>();static MethodInfo cqOfGet2,cqClock;static bool cqClockSearched;
    static readonly Dictionary<string,FieldInfo> cqFields=new Dictionary<string,FieldInfo>();
    static FieldInfo CqField(Type t,Func<Type,bool> want,string key){
        FieldInfo f;if(cqFields.TryGetValue(t.FullName+"|"+key,out f))return f;
        foreach(var x in t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic))if(want(x.FieldType)){f=x;break;}
        cqFields[t.FullName+"|"+key]=f;return f;
    }
    static string CqFmt(GameValue v){
        try{switch(v.Type){case GameValueType.Int:return ((int)v).ToString(CultureInfo.InvariantCulture);case GameValueType.Float:return ((float)v).ToString("0.####",CultureInfo.InvariantCulture);
            case GameValueType.Bool:return (bool)v?"1":"0";case GameValueType.GameObjectId:return ((GameObjectId)v).Index.ToString();case GameValueType.GameObjectTypeId:return ((GameObjectTypeId)v).Id.ToString();
            default:return v.Type.ToString();}}catch{return "?";}
    }
    // state table (#vNb.#of) Get(hash) on a boxed struct holding one
    static string CqRead(object holder,string[] names){
        var sb=new System.Text.StringBuilder();
        var f=CqField(holder.GetType(),t=>t.FullName=="#vNb.#of","of");if(f==null)return " noTable";
        var of=f.GetValue(holder);
        if(cqOfGet2==null)foreach(var m in of.GetType().GetMethods(CcAll)){var ps=m.GetParameters();if(m.Name=="Get" && !m.IsGenericMethod && ps.Length==1 && ps[0].ParameterType==typeof(int) && m.ReturnType==typeof(GameValue))cqOfGet2=m;}
        foreach(var n in names){string s;try{s=CqFmt((GameValue)cqOfGet2.Invoke(of,new object[]{StunShared.MurMurHash3.Hash(n)}));}catch{s="x";}sb.Append(" "+n+"="+s);}
        return sb.ToString();
    }
    static void CqWrite(string kind,string text){
        if(castQueue==null)castQueue=LogFile("mixed-castqueue.csv","tick,drill,local,kind,clientTime,detail");
        string t="";
        try{
            if(!cqClockSearched){cqClockSearched=true;for(var ty=typeof(GameClient);ty!=null && cqClock==null;ty=ty.BaseType)foreach(var m in ty.GetMethods(CcAll|BindingFlags.DeclaredOnly))if(m.Name=="#O0b" && m.GetParameters().Length==0 && m.ReturnType==typeof(float)){cqClock=m;break;}}
            if(cqClock!=null && mixedWorld!=null)t=((float)cqClock.Invoke(mixedWorld,null)).ToString("0.####",CultureInfo.InvariantCulture);
        }catch{}
        castQueue.WriteLine(cqTick+","+cqDrill+","+cqLocal+","+kind+","+t+","+text);
    }
    static string CqHeroOf(object edc){
        try{
            var owner=edc.GetType().GetProperty("Owner").GetValue(edc,null);
            var active=owner.GetType().GetProperty("IsActive").GetValue(owner,null);var local=owner.GetType().GetProperty("IsLocalCharacter").GetValue(owner,null);
            return "active="+active+" local="+local+CqRead(owner,CqHero);
        }catch(Exception e){var x=e.InnerException??e;return "err "+x.GetType().Name+" "+x.Message.Replace(",",";");}
    }
    public static int ObserveWX(int ky,object je){
        if(!cqActive || cqInCheck)return ky;
        try{
            string ab="";var tf=CqField(je.GetType(),t=>t==typeof(GameObjectTypeId),"type");
            if(tf!=null)ab=((GameObjectTypeId)tf.GetValue(je)).Id.ToString();
            CqWrite("wx",ky+" ability="+ab+CqRead(je,CqRow));
        }catch{}
        return ky;
    }
    static int cqLastAy=-1,cqLastJy=-1;
    // #JY.Update entry (every AbilityStateSystem, every frame): logs once per tick for the local seat's system (300+3*seat)
    // Every #JY.Update of the local seat's AbilityStateSystem: entry/exit counters (mixed-jy.csv every 3 ticks from ObserveMixed);
    // an entry without exit = the update threw; no entries = the client stopped updating the object.
    static long jyEnter,jyExit;static int jyEnterTick=-1,jyExitTick=-1;static StreamWriter jyLog;
    static bool JyLocal(object edc){try{var idf=CqField(edc.GetType(),t=>t==typeof(GameObjectId),"id");return ((GameObjectId)idf.GetValue(edc)).Index==300+3*mixedSeat;}catch{return false;}}
    public static void ObserveJYExit(object edc){if(JyLocal(edc)){jyExit++;jyExitTick=mixedWorld!=null?(int)nativeTick.GetValue(mixedWorld):-1;}}
    static void JyReport(int tick){
        try{if(jyLog==null)jyLog=LogFile("mixed-jy.csv","tick,enter,exit,lastEnterTick,lastExitTick");jyLog.WriteLine(tick+","+jyEnter+","+jyExit+","+jyEnterTick+","+jyExitTick);}catch{}
    }
    static int jyWants=-1;
    public static void ObserveJY(object game,object edc){
        if(JyLocal(edc)){jyEnter++;jyEnterTick=mixedWorld!=null?(int)nativeTick.GetValue(mixedWorld):-1;
            // the client's own cast counter (WantsToCastCounter), for releasing a held chain key once the client has sent the cast
            try{var owner=edc.GetType().GetProperty("Owner").GetValue(edc,null);var r=CqRead(owner,new[]{"WantsToCastCounter"});int eq=r.IndexOf('=');int v;if(eq>0 && int.TryParse(r.Substring(eq+1),out v))jyWants=v;}catch{}}
        if(!cqActive || cqLastJy==cqTick)return;
        try{
            var idf=CqField(edc.GetType(),t=>t==typeof(GameObjectId),"id");var id=(GameObjectId)idf.GetValue(edc);
            if(id.Index!=300+3*mixedSeat)return;
            cqLastJy=cqTick;
            bool replay=false;try{replay=(bool)typeof(GameClient).GetProperty("IsPlayingReplay").GetValue(game,null);}catch{}
            CqWrite("jy","replay="+replay+" "+CqHeroOf(edc));
        }catch(Exception e){CqWrite("jy","err "+e.GetType().Name);}
    }
    public static void ObserveAY(object game,object edc){if(cqActive && cqLastAy!=cqTick){cqLastAy=cqTick;try{CqWrite("ay",CqHeroOf(edc));}catch{}}}
    public static void ObserveDY(object game,object edc){if(!cqActive)return;try{var d=CqHeroOf(edc);if(!d.Contains(" AbilitySlotQueued=-1 "))CqWrite("dy",d);}catch{}}
    static List<object> CcList(MethodInfo h0b,object core,GameObjectId id,string name)
    {
        var l=h0b.Invoke(core,new object[]{id,StunShared.MurMurHash3.Hash(name)});var res=new List<object>();
        var en=l.GetType().GetMethod("GetEnumerator").Invoke(l,null);
        var mn=en.GetType().GetMethod("MoveNext");var cur=en.GetType().GetProperty("Current");
        while((bool)mn.Invoke(en,null))res.Add(cur.GetValue(en,null));
        return res;
    }
    static object CcTable(ConstructorInfo ofCtor,object core,object stid)
    {
        var want=ofCtor.GetParameters()[1].ParameterType;
        if(stid.GetType()!=want){
            MethodInfo conv=null;
            foreach(var m in stid.GetType().GetMethods(CcAll))if((m.Name=="op_Implicit" || m.Name=="op_Explicit") && m.ReturnType==want)conv=m;
            if(conv==null)foreach(var m in want.GetMethods(CcAll))if((m.Name=="op_Implicit" || m.Name=="op_Explicit") && m.ReturnType==want && m.GetParameters()[0].ParameterType==stid.GetType())conv=m;
            stid=conv.Invoke(null,new[]{stid});
        }
        return ofCtor.Invoke(new[]{core,stid});
    }
    // Presses already sent (drill k, input index): a press whose hold window was skipped between two input samples is still
    // sent once on the next sample (up to 4 ticks late) instead of being lost.
    static int drillAimK=-1;static Vector2 drillAim;static float drillAimLength;
    static readonly HashSet<long> drillSent=new HashSet<long>();static readonly Dictionary<long,int> drillHoldStart=new Dictionary<long,int>();
    static void DrillPlanInput(ref ClientInputData input,Vector2 own)
    {
        // The current native tick, not mixedTick: ObserveMixed refreshes mixedTick only every 3 ticks, so a 2-tick press
        // window could fall between two refreshes and never be sent (live drills 5, 6, 20-22 had no input at all).
        int now=mixedWorld!=null?(int)nativeTick.GetValue(mixedWorld):mixedTick;
        int age=now-mixedFightStart-DrillSettle;
        DrillWindow w=null;foreach(var x in drillWindows)if(age>=x.Start && age<x.Start+x.Window){w=x;break;}
        if(w==null)return;
        int local=age-w.Start;
        var face=w.Face[mixedSeat<6?mixedSeat:0];
        input.AimDirection=face.LengthSquared()>.001f?face.Normalized:new Vector2(1,0);input.AimLength=5;
        // A player keeps the cursor where they aimed: after a press, the drill keeps that press's aim for the rest of the window
        // (the client predicts the cast a frame or more after the press and stamps the aim of that frame; with the default 5 m
        // back in place, live Croak FrogLeapRecast dashed 5.0 m instead of the drill's 4.5).
        if(drillAimK==w.K){input.AimDirection=drillAim;input.AimLength=drillAimLength;}
        for(int n=0;n<drillInputs.Count;n++){
            var i=drillInputs[n];
            if(i.K!=w.K || i.Seat!=mixedSeat || local<i.Age)continue;
            long key=((long)w.K<<20)|(long)n;
            bool inWindow=local<i.Age+Math.Max(2,i.Hold);
            // a held (chain) key is released as soon as the client has sent the cast (its cast counter moved since the press
            // began): holding a key whose ability re-fires while held (ForceReleaseInputBetweenCast False) would cast again
            if(i.Hold>2){
                if(local==i.Age || !drillHoldStart.ContainsKey(key))drillHoldStart[key]=jyWants;
                if(jyWants>drillHoldStart[key] && local>i.Age)continue;
            }
            if(!inWindow && (drillSent.Contains(key) || local>=i.Age+Math.Max(2,i.Hold)+4))continue;
            drillSent.Add(key);
            input.InputFlags|=i.Flags;
            if(i.Aim.LengthSquared()>.001f)input.AimDirection=i.Aim.Normalized;
            input.AimLength=i.Length;
            drillAimK=w.K;drillAim=input.AimDirection;drillAimLength=i.Length;
        }
        cqActive=false;cqTick=now;cqDrill=w.K;cqLocal=local;
        foreach(var i in drillInputs)if(i.K==w.K && i.Seat==mixedSeat && local>=i.Age-1 && local<=i.Age+12)cqActive=true;
        if(input.InputFlags!=InputFlags.None && lastCheck!=now){lastCheck=now;cqInCheck=true;try{CastCheckLog(w.K,local,input.InputFlags);}catch{}finally{cqInCheck=false;}}
        // Logging must never throw out of SetInput: an exception here aborts the client's whole input/update step for that
        // frame (client.log "LocalGameClient.UpdateThread - Failed to get or copy view state"), so the press of that frame
        // never reaches the client's cast intake. The old "{4:R}" on ints threw on every intent line (once per 3 ticks in
        // every drill window), which dropped presses the cast-check log had already recorded as sent.
        try{
            if(intents!=null && lastIntent!=now){
                lastIntent=now;
                intents.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5},{6}",now,mixedIds[mixedSeat],mixedRound,w.K,local,age,(int)input.InputFlags));
            }
        }catch{}
    }
    static int pixieFunded=-1;
    static int prestigeFunded=-1;
    static int prestigeImageSeen=-1,lastPrestigeScan=-1;
    static Vector2 prestigeImagePosition;
    static readonly bool searingFireDrill=Array.IndexOf(mixedArgs,"-mixedSearingFireProof")>=0;
    static int searingFunded=-1;
    static readonly bool heatDrill=Array.IndexOf(mixedArgs,"-mixedHeatProof")>=0;
    static readonly bool fireStormDrill=Array.IndexOf(mixedArgs,"-mixedFireStormProof")>=0;
    static readonly bool shortFireball=Array.IndexOf(mixedArgs,"-mixedShortFireball")>=0;
    static readonly bool projectileDrill=Array.IndexOf(mixedArgs,"-mixedProjectileProof")>=0;
    static readonly bool thornDrill=Array.IndexOf(mixedArgs,"-mixedThornProof")>=0;
    static readonly bool volleyOnly=Array.IndexOf(mixedArgs,"-mixedVolleyOnly")>=0;
    static readonly bool defenseDrill=Array.IndexOf(mixedArgs,"-mixedDefenseProof")>=0;
    static readonly bool wallDrill=Array.IndexOf(mixedArgs,"-mixedWallProof")>=0;
    static readonly bool leapDrill=Array.IndexOf(mixedArgs,"-mixedLeapProof")>=0;
    static readonly bool chargeDrill=Array.IndexOf(mixedArgs,"-mixedChargeProof")>=0;
    static readonly bool shortCharge=Array.IndexOf(mixedArgs,"-mixedShortCharge")>=0;
    static readonly bool barrageDrill=Array.IndexOf(mixedArgs,"-mixedBarrageProof")>=0;
    static readonly bool shortBarrage=Array.IndexOf(mixedArgs,"-mixedShortBarrage")>=0;
    static bool barrageRequested,barrageWounded;
    static int barrageSeen=-1,barrageFunded=-1;
    static int chargeImpactSeen=-1;
    static bool chargeWindowSaved,requestedQuit;
    static int chargeOn=-1;
    static int leapOn=-1,stompOn=-1;
    static readonly bool slamDrill=Array.IndexOf(mixedArgs,"-mixedSlamProof")>=0;
    static readonly bool mvpDrill=Array.IndexOf(mixedArgs,"-mixedMvpProof")>=0;
    static int mvpRound,mvpStart,mvpNext,mvpFinal,mvpFinalNext;
    static readonly int[] mvpSamples={24,84,150,216,285};
    static int guardOn=-1,dashOn=-1;
    static int wallAtPost=-1,wallCastAt=-1,wallWaypoint;
    static readonly Vector2[] duelPosts={new Vector2(-4,-4),new Vector2(1.1f,1),new Vector2(-1.1f,1),
        new Vector2(6,-4),new Vector2(-5,4),new Vector2(6,4)};
    static readonly int mixedCount = Int32.Parse(mixedArgs[Array.IndexOf(mixedArgs,"-mixedSeats")+1]);
    static readonly GameObjectId arenaId = new GameObjectId(5,1);
    static int mixedSeat = -1, mixedRound, mixedPhase, mixedTick = -1, mixedFightStart, previousRound;
    static int lastIntent = -1, lastShotRound, lastClockShot, lastUiTick, drillStart=-1, lastProjectileTick=-1, endShot;
    static StreamWriter states, intents, childLog, uiLog, shots;
    static StreamWriter thornLog, leapHeights;
    static int nextObject=500;
    static readonly Dictionary<int,int> recordedEffects=new Dictionary<int,int>();
    static MixedNavigation routes;
    static GameClient mixedWorld;

    static GameValue MixedState(GameClient world, GameObjectId id, string name)
    {
        object[] args = { id, name, null };
        return (bool)mixedRead.Invoke(world,args) ? (GameValue)args[2] : default(GameValue);
    }
    static StreamWriter LogFile(string name, string header)
    {
        var w = new StreamWriter(ResultFile(name),false);
        w.AutoFlush=true; w.WriteLine(header); return w;
    }
    static void ObserveMixed(GameClient world)
    {
        int tick=(int)nativeTick.GetValue(world);
        if((thornDrill || defenseDrill || slamDrill || barrageDrill) && thornLog!=null && mixedRound==1 && mixedSeat>=0 && tick-mixedFightStart<1350)
        {
            // Effects have consecutive server IDs. Read new ones, and recheck recently
            // seen objects so an anticipated object never hides the following volley.
            for(int i=Math.Max(500,nextObject-5);i<=Math.Min(550,nextObject+3);i++)
            {
                int type;
                var id=new GameObjectId((uint)i,1);
                if(!TryType(world,id,out type) || type==0) continue;
                GameObjectId caster=MixedState(world,id,"Owner");
                if(caster.Generation==0) continue;
                nextObject=Math.Max(nextObject,i+1);
                if(recordedEffects.ContainsKey(i)) continue;
                GameObjectId target=default(GameObjectId);
                if(type==899973599) target=MixedState(world,id,"GrippedTarget");
                if(type==111315539 || type==322727625) target=MixedState(world,id,"Target");
                if(type==1447505334 || type==1029498819 || type==925881823 || type==37 || type==34 || type==1902894321 || type==1027580093 ||
                    type==2036877811 || type==245740170 || type==2046833332)
                    target=MixedState(world,id,"Target");
                if(type==1447505334 && caster.Index==210) guardOn=tick;
                if((type==1029498819 || type==925881823) && caster.Index==210) dashOn=tick;
                if(type==2145666059 && caster.Index==210)leapOn=tick;
                if(type==1300686631 && caster.Index==210)stompOn=tick;
                if(type==1629871224 && caster.Index==210)chargeOn=tick;
                if(type==1722273303 && caster.Index==212)barrageSeen=tick;
                if(shortCharge && type==34 && caster.Index==210 && target.Index==212)chargeImpactSeen=tick;
                Vector2 direction=new Vector2();
                if(type==1613158271 || type==143096614) direction=MixedState(world,id,"Direction");
                thornLog.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5},{6:R},{7:R}",
                    tick,mixedIds[mixedSeat],i,type,caster.Index,target.Index,direction.X,direction.Y));
                recordedEffects[i]=type;
            }
        }
        bool recoveryWindow=mixedRound==1 && mixedPhase==1597037275 && mixedFightStart>0;
        bool recovered=((hammerDrill || interveneDrill) && recoveryWindow && tick-mixedFightStart>=600) ||
                       (!hammerDrill && searingDrill && recoveryWindow && (searingFireDrill?tick-mixedFightStart>=820:(moltenDrill || mixedHealth[1]==(flamestrikeDrill?240:250)) && tick-mixedFightStart>=420)) || (shortFireball && recoveryWindow && (fireStormDrill?tick-mixedFightStart>920:mixedHealth[1]==230 && tick-mixedFightStart>660)) ||
                       (shortCharge && chargeImpactSeen>=0 && tick-chargeImpactSeen>=90) ||
                       (shortBarrage && barrageSeen>=0 && tick-barrageSeen>=195);
        if(prestigeDrill)recovered=recoveryWindow && tick-mixedFightStart>=1200;
        if(soulLinkDrill)recovered=recoveryWindow && tick-mixedFightStart>=620;
        if(pixieDrill)recovered=recoveryWindow && tick-mixedFightStart>=650;
        if(guideDrill)recovered=recoveryWindow && tick-mixedFightStart>=425;
        if(portalDrill)recovered=recoveryWindow && tick-mixedFightStart>=620;
        if(swordDrill)recovered=recoveryWindow && tick-mixedFightStart>=(mixedTypes[1]==259914044?705:430);
        if(heavenlyDrill)recovered=recoveryWindow && tick-mixedFightStart>=600;
        if(windDrill)recovered=recoveryWindow && tick-mixedFightStart>=725;
        if(retributionDrill)recovered=recoveryWindow && tick-mixedFightStart>=530;
        if(electricDrill)recovered=recoveryWindow && tick-mixedFightStart>=(barrierDrill?640:mixedTypes[2]==467463015?600:560);
        if(parryDrill)recovered=recoveryWindow && tick-mixedFightStart>=615;
        if(orbDrill)recovered=recoveryWindow && tick-mixedFightStart>=(mixedTypes[1]==1463164578?835:1500);
        if(whipDrill || graspDrill || clutchDrill)recovered=recoveryWindow && tick-mixedFightStart>=615;
        if(vaultDrill)recovered=recoveryWindow && tick-mixedFightStart>=650;
        if(huskDrill)recovered=recoveryWindow && tick-mixedFightStart>=985;
        if(burrowDrill)recovered=recoveryWindow && tick-mixedFightStart>=815;
        if(networkDrill)recovered=recoveryWindow && tick-mixedFightStart>=565;
        if(deadDrill)recovered=recoveryWindow && tick-mixedFightStart>=925;
        if(entangleDrill)recovered=recoveryWindow && tick-mixedFightStart>=1020;
        if(clarityDrill)recovered=recoveryWindow && tick-mixedFightStart>=635;
        if(gripDrill)recovered=recoveryWindow && tick-mixedFightStart>=420;
        if(frostBoltDrill)recovered=recoveryWindow && tick-mixedFightStart>=420;
        if(iceLanceDrill)recovered=recoveryWindow && tick-mixedFightStart>=640;
        if(flashFreezeDrill)recovered=recoveryWindow && tick-mixedFightStart>=630;
        if(prismDrill)recovered=recoveryWindow && tick-mixedFightStart>=575;
        if(realmDrill)recovered=recoveryWindow && tick-mixedFightStart>=570;
        if(recovered && !chargeWindowSaved){
            File.WriteAllText(ResultFile("charge-window-end.txt"),tick.ToString(CultureInfo.InvariantCulture));
            chargeWindowSaved=true;
        }
        if(chargeWindowSaved && !requestedQuit && File.Exists(ResultFile("end-charge-probe"))){
            requestedQuit=true;
            UnityEngine.Application.Quit();
            return;
        }
        if(leapDrill && mixedRound==1 && mixedSeat>=0 && tick!=mixedTick &&
            ((leapOn>=0 && tick-leapOn<=90) || (stompOn>=0 && tick-stompOn<=90))){
            if(leapHeights==null)leapHeights=LogFile("mixed-leap-height.csv","tick,viewer,height,energy");
            var bakko=new GameObjectId(210,1);
            float height=MixedState(world,bakko,"Height"),energy=MixedState(world,bakko,"Energy");
            leapHeights.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2:R},{3:R}",tick,mixedIds[mixedSeat],height,energy));
        }
        if(projectileDrill && shots!=null && mixedSeat>=0 && tick!=lastProjectileTick && mixedRound==1 && tick-mixedFightStart<870)
        {
            lastProjectileTick=tick;
            for(int i=500;i<=501;i++)
            {
                var effect=new GameObjectId((uint)i,1);
                int type;
                if(!TryType(world,effect,out type) || type!=143096614) continue;
                GameObjectId thrower=MixedState(world,effect,"Owner");
                Vector2 dir=MixedState(world,effect,"Direction");
                shots.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5:R},{6:R}",
                    tick,mixedIds[mixedSeat],i,type,thrower.Index,dir.X,dir.Y));
            }
        }
        if (tick < 290 || tick < mixedTick+3) return;
        mixedTick=tick;
        mixedWorld=world;
        if(drillPlan!=null)JyReport(tick);
        var owner=(GameObjectId)Call(world,"#8Tb");
        mixedSeat=owner.Generation==1 ? Array.IndexOf(mixedIds,(int)owner.Index) : -1;
        if (mixedSeat < 0 || mixedSeat >= mixedCount) return;
        EnsureReplayExit();
        if (states==null)
        {
            states=LogFile("mixed-state.csv","tick,owner,actor,type,team,x,y,hp,round,phase,score1,score2,gate,hudTimer,dead,deathSeconds,killer");
            intents=LogFile("mixed-intent.csv","tick,owner,round,target,moveX,moveY,buttons");
            childLog=LogFile("mixed-children.csv","tick,owner,actor,field,child,generation,childType,parent");
            if(projectileDrill) shots=LogFile("mixed-projectiles.csv","tick,observedBy,id,type,owner,dirX,dirY");
            if(thornDrill || defenseDrill || slamDrill || barrageDrill) thornLog=LogFile(slamDrill?"mixed-slam.csv":defenseDrill?"mixed-defense.csv":"mixed-thorn.csv","tick,observedBy,id,type,owner,target,dirX,dirY");
            int path=Array.IndexOf(mixedArgs,"-gamedatapath");
            routes=new MixedNavigation(Path.Combine(mixedArgs[path+1],@"Maps\37bc7bd5353c26b4e93cb844b3c67c12.clg"));
        }
        mixedRound=MixedState(world,arenaId,"CurrentRound");
        GameObjectId phaseId=MixedState(world,arenaId,"CurrentPhase");
        if (!TryType(world,phaseId,out mixedPhase)) mixedPhase=0;
        if(mixedPhase==1597037275 && mixedRound!=previousRound)
        {
            mixedFightStart=tick;
            previousRound=mixedRound;
        }
        int blue=MixedState(world,arenaId,"Team1Score"),red=MixedState(world,arenaId,"Team2Score");
        bool gate=MixedState(world,arenaId,"KeepEverythingAtSpawn");
        float hudTimer=-999;
        var hud=Call(world,"#3Sb");
        object[] query={"TopbarHud",null,true};
        if(hud!=null && (bool)hud.GetType().GetMethod("#Udc",Any).Invoke(hud,query))
            hudTimer=((Gameplay.View.HudState)query[1]).Data.Get("TimeUntilSudden");
        for(int i=0;i<mixedCount;i++)
        {
            var id=new GameObjectId((uint)mixedIds[i],1);
            if(!TryType(world,id,out mixedTypes[i])) {mixedHealth[i]=0;continue;}
            ObserveStockSlots(world,owner,id,tick);
            mixedPositions[i]=MixedState(world,id,"Position");
            mixedHealth[i]=(int)(float)MixedState(world,id,"Health");
            int team=MixedState(world,id,"Team");
            bool dead=MixedState(world,id,"IsDead");
            float deathSeconds=MixedState(world,id,"TimeOfDeath");
            GameObjectId killer=MixedState(world,id,"DeathOwner");
            states.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},{4},{5:R},{6:R},{7},{8},{9},{10},{11},{12},{13:R},{14},{15:R},{16}",
                tick,owner.Index,id.Index,mixedTypes[i],team,mixedPositions[i].X,mixedPositions[i].Y,
                mixedHealth[i],mixedRound,mixedPhase,blue,red,gate?1:0,hudTimer,dead?1:0,deathSeconds,killer.Index));
            if(tick%60<=2)
                foreach(string field in new[]{"AbilityStateSystem","ItemSystem","BattleriteStateSystem"})
                {
                    GameObjectId child=MixedState(world,id,field);
                    int childType=0; GameObjectId parent=default(GameObjectId);
                    if(child.Generation!=0 && TryType(world,child,out childType)) parent=MixedState(world,child,"Owner");
                    childLog.WriteLine(tick+","+owner.Index+","+id.Index+","+field+","+child.Index+","+child.Generation+","+childType+","+parent.Index);
                }
        }
        int age=tick-mixedFightStart;
        if(mvpDrill && mixedSeat==0 && mixedPhase==1607548978)
        {
            if(mixedRound!=mvpRound){mvpRound=mixedRound;mvpStart=tick;mvpNext=0;}
            if(mvpNext<mvpSamples.Length && tick-mvpStart>=mvpSamples[mvpNext])
            {
                UnityEngine.Application.CaptureScreenshot(ResultFile("mvp-round-"+mvpRound+"-"+mvpSamples[mvpNext]+".png"));
                mvpNext++;
            }
        }
        if(mvpDrill && mixedSeat==0 && mixedPhase==226133157)
        {
            if(mvpFinal==0)mvpFinal=tick;
            if(mvpFinalNext<2 && tick-mvpFinal>=24+mvpFinalNext*36)
            {
                UnityEngine.Application.CaptureScreenshot(ResultFile("mvp-finish-"+(tick-mvpFinal)+".png"));
                mvpFinalNext++;
            }
        }
        if(mixedSeat==0 && mixedPhase==1597037275 && mixedRound>0 && age>300 && lastShotRound!=mixedRound)
        {
            lastShotRound=mixedRound;
            UnityEngine.Application.CaptureScreenshot(ResultFile("arena-round-"+mixedRound+".png"));
        }
        if(mixedSeat==0 && mixedRound==1 && mixedPhase==1597037275 && age>1000 && lastClockShot==0)
        {
            lastClockShot=1;UnityEngine.Application.CaptureScreenshot(ResultFile("arena-clock-later.png"));
        }
        if(mixedSeat==0 && (blue==3 || red==3) && mixedPhase==1607548978 && endShot==0)
        {
            endShot=tick;
        }
        if(endShot>0 && mixedSeat==0 && tick-endShot>252)
        {
            endShot=-1;
            UnityEngine.Application.CaptureScreenshot(ResultFile("arena-scored-finish.png"));
        }
        if(mixedSeat==0 && mixedPhase==226133157 && endShot==-1)
        {
            endShot=-2;
            UnityEngine.Application.CaptureScreenshot(ResultFile("arena-postmatch.png"));
        }
    }

    // Records the actual UI binding's returned data without modifying it.
    public static void ObserveMixedTopbar(BloodGUI.Data_TopBar result,object binding)
    {
        if(mixedSeat<0 || mixedRound<=0 || mixedTick-lastUiTick<15) return;
        lastUiTick=mixedTick;
        if(uiLog==null) uiLog=LogFile("mixed-topbar.csv","tick,owner,round,phase,timer,alliedWins,enemyWins,hasUiTable,uiStarted,uiInto,uiUntil,uiRoundSeconds,worldAge,worldStart,worldUntil,worldDuration,worldAgeStart");
        var getter=(Func<Gameplay.View.ViewState>)binding.GetType().GetField("_GetViewState",Any).GetValue(binding);
        var view=getter==null ? null : getter();
        object[] query={"TopbarHud",null,true};
        bool found=view!=null && view.HudStates!=null && (bool)view.HudStates.GetType().GetMethod("#Udc",Any).Invoke(view.HudStates,query);
        bool started=false;float into=-999,until=-999,seconds=-999;
        if(found)
        {
            var table=((Gameplay.View.HudState)query[1]).Data;
            started=table.Get("IsRoundStarted");into=table.Get("TimeIntoRound");until=table.Get("TimeUntilSudden");seconds=table.Get("RoundTime");
        }
        GameObjectId phase=MixedState(mixedWorld,arenaId,"CurrentPhase");
        string fields="";
        foreach(string key in new[]{"Age","SuddenStartTime","TimeUntilSudden","RoundDuration","AgeStartTime"})
            fields+=","+MixedState(mixedWorld,phase,key).ToString();
        uiLog.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4:R},{5},{6},{7},{8},{9:R},{10:R},{11:R}",
            mixedTick,mixedIds[mixedSeat],mixedRound,mixedPhase,result.RoundTimer,result.AlliedWins,result.EnemyWins,
            found,started,into,until,seconds)+fields);
    }

    static int FindFoe(bool blue,bool focus)
    {
        int counterpart=mixedSeat^1;
        if(!focus && mixedHealth[counterpart]>0)return counterpart;
        for(int i=blue?1:0;i<mixedCount;i+=2) if(mixedHealth[i]>0) return i;
        return -1;
    }
    static void MixedInput(ref ClientInputData input)
    {
        input.InputFlags=InputFlags.None;
        input.InputDirection=new Vector2();
        input.LocalSpaceInputDirection=new Vector2();
        if(mixedSeat<0 || mixedSeat>=mixedCount || routes==null || mixedHealth[mixedSeat]<=0 ||
           mixedPhase!=1597037275 || mixedRound<1) return;
        bool blue=mixedSeat%2==0;
        bool focus=redComeback && mixedRound>1?!blue:blue;
        int foe=FindFoe(blue,focus);
        if(foe<0) return;
        int age=mixedTick-mixedFightStart;
        if((thornDrill || barrageDrill || fireballDrill) && mixedRound==1 && age<1020 && (mixedSeat==1 || mixedSeat==2)) foe=mixedSeat==1?2:1;
        if((defenseDrill || slamDrill) && mixedRound==1 && age<1050 && (mixedSeat==1 || mixedSeat==2)) foe=mixedSeat==1?2:1;
        Vector2 own=mixedPositions[mixedSeat], other=mixedPositions[foe], aimed=other-own;
        float range=aimed.Length();
        input.AimDirection=range>.01f ? aimed.Normalized : new Vector2(blue?1:-1,0);
        input.AimLength=range;
        input.HoveredGameObject=new GameObjectId((uint)mixedIds[foe],1);
        Vector2 goal;
        bool holdStormPosition=false;
        if(drillPlan!=null){DrillPlanInput(ref input,own);return;}
        if(kitCycleDrill){
            // Kit cycle (sim-mode bring-up): walk to about 4 units from the nearest living enemy and press every binding
            // in turn (M1, M2, Space, Q, E, R, F, EX1, EX2), holding each for 4 frames once per 36 ticks; Q/E alternate
            // their aim between the enemy and the nearest living ally (supports' ally-targeted abilities).
            int nearest=-1;float best=float.MaxValue;
            for(int i=0;i<mixedCount;i++){if(i%2==mixedSeat%2 || mixedHealth[i]<=0)continue;float d=(mixedPositions[i]-own).Length();if(d<best){best=d;nearest=i;}}
            if(nearest>=0){foe=nearest;other=mixedPositions[foe];aimed=other-own;range=aimed.Length();
                input.AimDirection=range>.01f?aimed.Normalized:new Vector2(blue?1:-1,0);input.AimLength=range;input.HoveredGameObject=new GameObjectId((uint)mixedIds[foe],1);}
            goal=range>4.5f?other:own;
            int phase=(age+mixedSeat*9)%36,step=((age+mixedSeat*9)/36)%9;
            var keys=new[]{InputFlags.Ability1,InputFlags.Ability2,InputFlags.Ability3,InputFlags.Ability4,InputFlags.Ability5,InputFlags.Ability6,InputFlags.Ability7,InputFlags.EXAbility1,InputFlags.EXAbility2};
            if((step==3 || step==4) && ((age+mixedSeat*9)/324)%2==1){
                int ally=-1;for(int i=mixedSeat%2;i<mixedCount;i+=2)if(i!=mixedSeat && mixedHealth[i]>0)ally=i;
                if(ally>=0){var toAlly=mixedPositions[ally]-own;if(toAlly.LengthSquared()>.001f){input.AimDirection=toAlly.Normalized;input.AimLength=toAlly.Length();input.HoveredGameObject=new GameObjectId((uint)mixedIds[ally],1);}}
            }
            if(range<8f && phase<4)input.InputFlags|=keys[step];
        }else if(deadDrill){
            var spots=new[]{new Vector2(-4,0),new Vector2(2,1),new Vector2(-4,-3),new Vector2(0,-.5f)};
            goal=spots[mixedSeat];
            if(mixedSeat==0){
                if(age>=160 && age<695 && (float)MixedState(mixedWorld,new GameObjectId(200,1),"Energy")<100){
                    int victim=mixedHealth[1]>mixedHealth[3]?1:3;
                    goal=mixedPositions[victim]+new Vector2(-1,0);
                    var aim=mixedPositions[victim]-own;
                    if(aim.LengthSquared()>.001f)input.AimDirection=aim.Normalized;
                    input.AimLength=aim.Length();input.InputFlags|=InputFlags.Ability1;
                }else {input.AimDirection=new Vector2(1,0);input.AimLength=8;}
                if(age>=120 && age<126 || age>=750 && age<758)input.InputFlags|=InputFlags.Ability7;
                if(age>=750)goal=own;
            }
            if(mixedSeat==1 && age>=804 && age<811){
                input.AimDirection=new Vector2(-1,0);input.AimLength=6;input.InputFlags|=InputFlags.Ability1;
            }
            holdStormPosition=(goal-own).Length()<.18f;
        }else if(networkDrill){
            var spots=new[]{new Vector2(0,-1),new Vector2(1.5f,-1),new Vector2(-4,2),new Vector2(2,-2.3f)};
            goal=spots[mixedSeat];
            if(mixedSeat==0){
                var aim=(age<380?mixedPositions[1]:(mixedPositions[1]+mixedPositions[3])*.5f)-own;
                if(aim.LengthSquared()>.001f)input.AimDirection=aim.Normalized;
                input.AimLength=aim.Length();
                if(age>=150 && age<155 || age>=460 && age<466 || age>=530 && age<536)input.InputFlags|=InputFlags.EXAbility2;
                if(age>=200 && age<345)input.InputFlags|=InputFlags.Ability1;
                if(age>=350 && age<460)goal=new Vector2(-3.6f,1.4f);
                if(age>=460)goal=own;
            }
            if(mixedSeat==2 && age>=460)goal=own;
            holdStormPosition=(goal-own).Length()<.18f;
        }else if(burrowDrill){
            var spots=new[]{new Vector2(-3,-2),new Vector2(2,-1.5f),new Vector2(-4,3),new Vector2(2,-2.6f)};
            goal=spots[mixedSeat];
            if(mixedSeat==0){
                if(age>=205 && age<282)goal=(mixedPositions[1]+mixedPositions[3])*.5f;
                if(age>=282 && age<463)goal=new Vector2(1,3);
                if(age>=463)goal=(mixedPositions[1]+mixedPositions[3])*.5f;
                if(age>=600){
                    goal=mixedPositions[3]+new Vector2(-1.35f,0);
                    var freya=mixedPositions[3]-own;
                    if(freya.LengthSquared()>.001f)input.AimDirection=freya.Normalized;
                    input.AimLength=freya.Length();input.HoveredGameObject=new GameObjectId((uint)mixedIds[3],1);
                    if(age>=691 && age<698)input.InputFlags|=InputFlags.Ability1;
                    if(age>=724 && age<730)input.InputFlags|=InputFlags.Ability3;
                }
                if(age>=202 && age<206 || age>=310 && age<314 || age>=461 && age<465 || age>=484 && age<488)
                    input.InputFlags|=InputFlags.Ability3;
            }
            if(mixedSeat==3 && age>=685 && age<692)input.InputFlags|=InputFlags.Ability4;
            holdStormPosition=(goal-own).Length()<.22f;
        }else if(electricDrill){
            var posts=new[]{new Vector2(0,2),new Vector2(-3.5f,2),new Vector2(-4,5),new Vector2(1.6f,2)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.18f || age>=215;
            if(!barrierDrill && !toxicDrill && mixedSeat==0 && (age>=230 && age<236 || age>=492 && age<498))input.InputFlags|=InputFlags.Ability4;
            if(clapDrill && mixedSeat==0 && (age>=207 && age<213 || age>=309 && age<316))input.InputFlags|=InputFlags.Ability5;
            if(toxicDrill && mixedSeat==2 && (age>=205 && age<228 || age>=304 && age<329)){
                var toEnemy=mixedPositions[1]-own;
                if(toEnemy.LengthSquared()>.001f)input.AimDirection=toEnemy.Normalized;
                input.HoveredGameObject=new GameObjectId((uint)mixedIds[1],1);
                input.AimLength=toEnemy.Length();
                if(age<213 || age>=304 && age<312)input.InputFlags|=InputFlags.Ability1;
            }
            if(barrierDrill && mixedSeat==2){
                if(age>=217 && age<224){
                    var toAlly=mixedPositions[0]-own;
                    input.AimDirection=toAlly.Normalized;input.AimLength=toAlly.Length();
                    input.HoveredGameObject=new GameObjectId((uint)mixedIds[0],1);
                    input.InputFlags|=InputFlags.Ability3;
                }
                if(age>=531 && age<538)input.InputFlags|=InputFlags.SelfCast|InputFlags.Ability3;
            }
            if(clapDrill && mixedSeat==2 && mixedTypes[2]==467463015){
                if(age>=170 && age<202){
                    var toAlly=mixedPositions[0]-own;
                    if(toAlly.LengthSquared()>.001f)input.AimDirection=toAlly.Normalized;
                    input.AimLength=toAlly.Length();input.HoveredGameObject=new GameObjectId((uint)mixedIds[0],1);
                    if(age<177)input.InputFlags|=InputFlags.Ability2;
                }
                if(age>=253 && age<260)input.InputFlags|=InputFlags.SelfCast|InputFlags.Ability2;
            }
            if(maceDrill && mixedSeat==0 && (age>=274 && age<281 || age>=392 && age<399)){
                var aim=mixedPositions[3]-own;
                if(aim.LengthSquared()>.001f)input.AimDirection=aim.Normalized;
                input.AimLength=aim.Length();input.HoveredGameObject=new GameObjectId((uint)mixedIds[3],1);
                input.InputFlags|=InputFlags.Ability2;
            }
            if(bashDrill && mixedSeat==0 && age>=272 && age<317){
                var toBakko=mixedPositions[3]-own;
                if(toBakko.LengthSquared()>.001f)input.AimDirection=toBakko.Normalized;
                input.AimLength=toBakko.Length();input.HoveredGameObject=new GameObjectId((uint)mixedIds[3],1);
                input.InputFlags|=InputFlags.Ability1;
            }
            if(mixedSeat==1 || mixedSeat==3){
                var toFreya=mixedPositions[0]-own;
                if(toFreya.LengthSquared()>.001f)input.AimDirection=toFreya.Normalized;
                input.AimLength=toFreya.Length();input.HoveredGameObject=new GameObjectId((uint)mixedIds[0],1);
                if(mixedSeat==3 && (age>=231 && age<237 || age>=280 && age<286) ||
                   mixedSeat==1 && age>=232 && age<238)input.InputFlags|=InputFlags.Ability1;
            }
        }else if(portalDrill){
            var posts=new[]{new Vector2(-2,-3),new Vector2(-3,0),new Vector2(3.65f,0),new Vector2(0,0)};
            if(mixedSeat==1 && age>=278)posts[1]=new Vector2();
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.18f || age>=(mixedSeat==1?315:210);
            var destination=mixedSeat==1?(age<278?mixedPositions[3]:new Vector2(0,4)):
                mixedSeat==3?new Vector2(2,0):mixedPositions[3];
            var aim=destination-own;
            input.AimDirection=aim.LengthSquared()>.0001f?aim.Normalized:new Vector2(1,0);
            input.AimLength=aim.Length();input.HoveredGameObject=default(GameObjectId);
            if(mixedSeat==1 && age>=220 && age<226)input.InputFlags|=InputFlags.Ability4;
            if(mixedSeat==2 && age>=285 && age<310)input.InputFlags|=InputFlags.Ability1;
        }else if(swordDrill && !parryDrill && mixedTypes[1]==259914044){
            var posts=new[]{new Vector2(-3,-3),new Vector2(0,0),new Vector2(1.65f,0),new Vector2(0,3)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.2f || age>=210;
            int target=mixedSeat==1?2:1;
            var aim=mixedPositions[target]-own;
            if(aim.LengthSquared()>.001f)input.AimDirection=age>=422 && mixedSeat==1?-aim.Normalized:aim.Normalized;
            input.AimLength=aim.Length();input.HoveredGameObject=new GameObjectId((uint)mixedIds[target],1);
            if(mixedSeat==3 && age>=216 && age<222 || mixedSeat==1 && (age>=250 && age<290 || age>=422 && age<428)
                || mixedSeat==2 && (age>=267 && age<289 || age>=354 && age<360))input.InputFlags|=InputFlags.Ability1;
            if(mixedSeat==1 && age>=345 && age<350){input.AimLength=0;input.InputFlags|=InputFlags.Ability4;}
        }else if(parryDrill){
            var posts=new[]{new Vector2(-4,4),new Vector2(1.65f,2),new Vector2(0,2),new Vector2(-1.7f,2)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.15f || age>=231;
            int target=mixedSeat==2?1:2;var ray=mixedPositions[target]-own;
            if(ray.LengthSquared()>.001f){input.AimDirection=ray.Normalized;input.AimLength=ray.Length();input.AimDirectionOffset=input.AimDirection;}
            if(mixedSeat==2){
                if(age>=270 && age<330){input.AimDirection=new Vector2(-1,0);input.AimDirectionOffset=new Vector2(0,-1);}
                if(age>=275 && age<281 || age>=537 && age<543)input.InputFlags|=InputFlags.Ability4;
                // Consume the first recast after Parry ends, then try Q during a guard without contact.
                if(riposteDrill && (age>=331 && age<335 || age>=548 && age<551))input.InputFlags|=InputFlags.Ability4;
                if(age>=361 && age<368)input.InputFlags|=InputFlags.Ability1;
                if(mixedTypes[0]!=1134478706 && age>=559 && age<564)input.InputFlags|=InputFlags.Interrupt;
            }else if(mixedSeat==0 && mixedTypes[0]==1134478706 && age>=553 && age<560){
                input.HoveredGameObject=new GameObjectId((uint)mixedIds[2],1);
                input.InputFlags|=InputFlags.Ability2;
            }else if(mixedSeat==1 && (age>=237 && age<243 || age>=278 && age<284 || mixedTypes[0]==1134478706 && age>=495 && age<500) ||
                     mixedSeat==3 && age>=303 && age<309)input.InputFlags|=InputFlags.Ability1;
        }else if(retributionDrill){
            var posts=new[]{new Vector2(0,0),new Vector2(-1.65f,0),new Vector2(-1.65f,1.9f),new Vector2(-4,4)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.17f || age>=222;
            if(mixedSeat==1 || mixedSeat==2){
                var aim=mixedPositions[mixedSeat==1?0:1]-own;input.AimLength=aim.Length();
                input.AimDirection=age>=423 && mixedSeat==1?-aim.Normalized:aim.Normalized;
                if(mixedSeat==1){
                    if(age>=242 && age<248 || age>=272 && age<278 || age>=302 && age<308 ||
                       age>=374 && age<380 || age>=404 && age<410)input.InputFlags|=InputFlags.Ability1;
                    if(age>=330 && age<336 || age>=362 && age<367 || age>=438 && age<444)input.InputFlags|=InputFlags.Ability2;
                }else if(age>=241 && age<247)input.InputFlags|=InputFlags.Ability1;
            }
        }else if(windDrill){
            var posts=new[]{new Vector2(0,0),new Vector2(-1.65f,0),new Vector2(5,3),new Vector2(-4,4)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.2f || age>=220;
            if(mixedSeat==1){
                var aim=mixedPositions[0]-own;input.AimLength=aim.Length();input.AimDirection=aim.Normalized;
                if(windFunded<0 && (float)MixedState(mixedWorld,new GameObjectId(210,1),"Energy")>=50f)windFunded=mixedTick;
                int since=mixedTick-windFunded;
                if(age>=210 && age<215)input.InputFlags|=InputFlags.EX|InputFlags.Ability1;
                else if(age>=230 && windFunded<0)input.InputFlags|=InputFlags.Ability1;
                else if(windFunded>=0){
                    if(since>=26 && since<29 || since>=50 && since<56)input.InputFlags|=InputFlags.EXAbility1;
                    if(since>=31 && since<35)input.InputFlags|=InputFlags.Interrupt;
                    if(since>=84 && since<90)input.InputFlags|=InputFlags.EX|InputFlags.Ability1;
                    if(since>=125 && since<130 || since>=156 && since<161 || since>=187 && since<192 || since>=218 && since<223)
                        input.InputFlags|=InputFlags.Ability1;
                }
            }
        }else if(heavenlyDrill){
            var posts=new[]{new Vector2(3.2f,2),new Vector2(-6,2),new Vector2(.45f,2),new Vector2(-2,-4)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.18f || age>=213;
            if(mixedSeat==1){
                var point=age<255?new Vector2(-1,2):age<490?mixedPositions[2]:new Vector2(-6,4);
                var dir=point-own;
                if(dir.LengthSquared()>.0001f)input.AimDirection=dir.Normalized;
                input.AimLength=dir.Length();input.HoveredGameObject=default(GameObjectId);
                if(age>=228 && age<234 || age>=512 && age<518)input.InputFlags|=InputFlags.Ability3;
                if(age>=278 && age<283)input.InputFlags|=InputFlags.Ability1;
            }
        }else if(swordDrill){
            var posts=new[]{new Vector2(0,0),new Vector2(-1.65f,0),new Vector2(4,3),new Vector2(-4,4)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.2f || age>=235;
            if(mixedSeat==1){
                var aim=mixedPositions[0]-own;
                input.AimDirection=age<340?aim.Normalized:-aim.Normalized;input.AimLength=aim.Length();
                if(age>=250 && age<295 || age>=352 && age<357)input.InputFlags|=InputFlags.Ability1;
            }
        }else if(graspDrill){
            var posts=new[]{new Vector2(-2,2.05f),new Vector2(-4,5),new Vector2(0,-.1f),new Vector2(4,-2)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.12f || age>=204;
            var center=age<465?new Vector2(-2,0):mixedPositions[0]+new Vector2(0,-1.9f);
            var ray=(mixedSeat==3?center:mixedPositions[3])-own;
            if(ray.LengthSquared()>.001f){
                input.AimDirection=ray.Normalized;input.AimDirectionOffset=ray.Normalized;input.AimLength=ray.Length();
            }
            if(mixedSeat==3 && (age>=220 && age<227 || age>=485 && age<492))input.InputFlags|=InputFlags.Ability4;
            if(mixedSeat==0 && age>=270 && age<277)input.InputFlags|=InputFlags.Ability1;
            if(mixedSeat==0 && age>=540 && age<546)input.InputFlags|=InputFlags.Ability4|InputFlags.SelfCast;
        }else if(vaultDrill){
            var posts=new[]{new Vector2(-3,-4),new Vector2(-5,4),new Vector2(2.5f,-2),new Vector2(4,-2)};
            if(huskDrill && age>=535 && mixedSeat==1)posts[1]=mixedPositions[3]+new Vector2(0,-1);
            if(huskDrill && age>=800){
                posts[1]=mixedPositions[2]+new Vector2(0,-1);
                posts[3]=new Vector2(8,1);
            }
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.14f || age>=200;
            if(huskDrill && age>=535 && mixedSeat==1)holdStormPosition=(goal-own).Length()<.25f;
            if(huskDrill && age>=800 && mixedSeat==3)holdStormPosition=(goal-own).Length()<.25f;
            if(mixedSeat==2){
                var ray=mixedPositions[3]-own;
                input.AimDirection=ray.Normalized;input.AimDirectionOffset=ray.Normalized;
                input.AimLength=Math.Max(0,ray.Length()-.8f);
                if(vaultFunded<0 && (float)MixedState(mixedWorld,new GameObjectId(212,1),"Energy")>=25)vaultFunded=mixedTick;
                int since=mixedTick-vaultFunded;
                if(age>=201 && age<208)input.InputFlags|=InputFlags.EXAbility1;
                if(age>=230 && vaultFunded<0 && (!huskDrill || (float)MixedState(mixedWorld,new GameObjectId(214,1),"Energy")>=25)){
                    goal=mixedPositions[3];holdStormPosition=ray.Length()<1.5f;
                    input.InputFlags|=InputFlags.Ability1;
                }
                if(vaultFunded>=0){
                    if(since>=13 && since<18)input.InputFlags|=InputFlags.EXAbility1;
                    if(since>=33 && since<40)input.InputFlags|=InputFlags.Ability1;
                    if(since>=54 && since<60)input.InputFlags|=InputFlags.Ability3;
                }
                if(huskDrill && age>=903 && age<918){
                    var ally=mixedPositions[1]-own;
                    goal=mixedPositions[1];holdStormPosition=ally.Length()<1.55f;
                    input.AimDirection=ally.Normalized;input.AimDirectionOffset=ally.Normalized;
                    input.InputFlags|=InputFlags.Ability1;
                }
            }
            if(huskDrill && mixedSeat==3){
                float energy=MixedState(mixedWorld,new GameObjectId(214,1),"Energy");
                float freyaEnergy=MixedState(mixedWorld,new GameObjectId(212,1),"Energy");
                if(freyaEnergy>=25)sawVaultEnergy=true;
                if(age>=160 && energy<25 && (!sawVaultEnergy || age>=560 && age<795)){
                    var ray=mixedPositions[2]-own;
                    goal=mixedPositions[2];holdStormPosition=ray.Length()<1.45f;
                    input.AimDirection=ray.Normalized;input.AimDirectionOffset=ray.Normalized;
                    input.InputFlags|=InputFlags.Ability1;
                }
                if(age>=115 && age<120 || age<535 && sawVaultEnergy && freyaEnergy<25 && energy>=25)
                    input.InputFlags|=InputFlags.Ability6|InputFlags.SelfCast;
                if(age>=885 && age<891){
                    input.HoveredGameObject=new GameObjectId((uint)mixedIds[1],1);
                    input.InputFlags|=InputFlags.Ability6;
                }
            }
        }else if(whipDrill || clutchDrill){
            var posts=new[]{new Vector2(-3,-2),new Vector2(-5,4),new Vector2(0,-2),new Vector2(4,-2)};
            goal=mixedSeat==3 && age>=345?new Vector2(7,-5):posts[mixedSeat];
            if(whipDrill)goal=posts[mixedSeat];
            if(whipDrill && mixedSeat==2 && age>=534 && age<580){
                var jump=mixedPositions[3]-own;
                if(jump.LengthSquared()>.00001f){input.AimDirection=jump.Normalized;input.AimDirectionOffset=jump.Normalized;}
                input.AimLength=age<550?Math.Max(0,jump.Length()-.75f):jump.Length();
                if(age<539)input.InputFlags|=InputFlags.Ability3;
                if(age>=555 && age<563)input.InputFlags|=InputFlags.Ability1;
            }
            bool movingCaster=!whipDrill && mixedSeat==3 && age>=345 && age<465;
            holdStormPosition=(goal-own).Length()<.12f || age>=200 && !movingCaster;
            if(mixedSeat==3){
                var direction=whipDrill || age<465?new Vector2(-1,0):new Vector2(0,1);
                input.AimDirection=direction;input.AimDirectionOffset=direction;input.AimLength=8.5f;
                if(whipDrill && age>=278 && age<283)input.InputFlags|=InputFlags.Ability4;
                if(age>=220 && age<227 || age>=485 && age<492)input.InputFlags|=InputFlags.Ability4;
            }
        }else if(entangleDrill){
            var posts=new[]{new Vector2(-1,-2),new Vector2(-3,3),new Vector2(1,-2),new Vector2(5,-2)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.12f || age>=205;
            var ray=mixedPositions[mixedSeat==2 || mixedSeat==0 && age>=475 && age<510?3:2]-own;
            if(ray.LengthSquared()>.001f){
                input.AimDirection=ray.Normalized;input.AimDirectionOffset=ray.Normalized;input.AimLength=ray.Length();
            }
            if(mixedSeat==3 && (age>=221 && age<228 || age>=516 && age<523 || age>=824 && age<831))
                input.InputFlags|=InputFlags.Ability5;
            if(mixedSeat==0 && age>=251 && age<257)input.InputFlags|=InputFlags.Ability4;
            if(mixedSeat==0 && age>=480 && age<487)input.InputFlags|=InputFlags.Ability1;
            if(mixedSeat==3 && age>=856 && age<862)input.InputFlags|=InputFlags.Ability2;
            if(mixedSeat==1 && age>=860 && age<891)input.InputFlags|=InputFlags.Ability1;
            if(mixedSeat==2 && age>=550 && age<555)input.InputFlags|=InputFlags.Ability1;
        }else if(clarityDrill){
            var posts=new[]{new Vector2(-1,-2),new Vector2(-5,2),new Vector2(1,-2),new Vector2(5,-2)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.12f || age>=210;
            var point=mixedSeat==1 && age<250?own+new Vector2(1,0):
                mixedSeat==0?mixedPositions[age<400?1:2]:mixedPositions[mixedSeat==3?2:0];
            var ray=point-own;
            if(ray.LengthSquared()>.001f){
                input.AimDirection=ray.Normalized;input.AimDirectionOffset=ray.Normalized;input.AimLength=ray.Length();
            }
            if(mixedSeat==1 && age>=220 && age<225)input.InputFlags|=InputFlags.Ability5;
            if(mixedSeat==0 && (age>=252 && age<258 || age>=535 && age<541))input.InputFlags|=InputFlags.Ability4;
            if(mixedSeat==1 && age>=300 && age<306)input.InputFlags|=InputFlags.Ability1;
            if(mixedSeat==3 && age>=480 && age<486)input.InputFlags|=InputFlags.Ability2;
        }else if(flashFreezeDrill){
            var posts=new[]{new Vector2(-5,4),new Vector2(1,4),new Vector2(-1,4),new Vector2(6,-4)};
            goal=posts[mixedSeat];
            holdStormPosition=(goal-own).Length()<.12f || age>=192;
            if(mixedSeat==0){
                bool flash=age>=208 && age<218 || age>=493 && age<503;
                var aim=(flash?(mixedPositions[1]+mixedPositions[2])*.5f:mixedPositions[1])-own;
                if(aim.LengthSquared()>.001f){input.AimDirection=input.AimDirectionOffset=aim.Normalized;input.AimLength=aim.Length();}
                if(flash)input.InputFlags|=InputFlags.Ability5;
                if(age>=455 && age<465)input.InputFlags|=InputFlags.Ability2;
                if(age>=536 && age<546 || age>=564 && age<574)input.InputFlags|=InputFlags.Ability1;
            }
        }else if(prismDrill){
            var posts=new[]{new Vector2(-5,4),new Vector2(1,4),new Vector2(-1,4),new Vector2(6,-4)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.12f || age>=192;
            int peer=mixedSeat==0 && age<210?1:2;
            var ray=mixedPositions[peer]-own;
            if(ray.LengthSquared()>.001f){input.AimDirection=ray.Normalized;input.AimDirectionOffset=ray.Normalized;input.AimLength=ray.Length();}
            if(mixedSeat==0){
                input.HoveredGameObject=new GameObjectId((uint)mixedIds[peer],1);
                if(age>=192 && age<202 || age>=230 && age<240)input.InputFlags|=InputFlags.Ability4;
                if(age>=495 && age<505)input.InputFlags|=InputFlags.Ability4|InputFlags.SelfCast;
            }
            if(mixedSeat==1){
                if(age>=221 && age<230)input.InputFlags|=InputFlags.Ability2;
                if(age>=250 && age<262)input.InputFlags|=InputFlags.Ability1;
            }
        }else if(frostBoltDrill || iceLanceDrill){
            var posts=new[]{new Vector2(-3,4),new Vector2(2,4),new Vector2(-6,-4),new Vector2(6,-4)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.12f || age>=200;
            if(mixedSeat==0){
                var aim=!iceLanceDrill && age>=320?new Vector2(0,1):mixedPositions[1]-own;
                if(aim.LengthSquared()>.001f){input.AimDirection=aim.Normalized;input.AimDirectionOffset=input.AimDirection;input.AimLength=aim.Length();}
                if(iceLanceDrill){
                    // Deliberately point raw aim away. Both spells should follow the native offset cursor toward Lucie.
                    input.AimDirection=new Vector2(-input.AimDirectionOffset.Y,input.AimDirectionOffset.X);
                    if(age>=208 && age<=213 || age>=366 && age<=371)input.InputFlags|=InputFlags.Ability2;
                    if(age>=246 && age<=251 || age>=276 && age<=281 || age>=306 && age<=311 || age>=336 && age<=341 || age>=584 && age<=589)
                        input.InputFlags|=InputFlags.Ability1;
                }else{
                    if(age>=199 && age<=203 || age>=230 && age<=233 || age>=259 && age<=262 || age>=330 && age<=333)input.InputFlags|=InputFlags.Ability1;
                    if(age>=205 && age<=209)input.InputFlags|=InputFlags.Interrupt;
                }
            }
        }else if(gripDrill){
            bool blaze=mixedTypes[3]==1;
            var posts=new[]{new Vector2(-1,2),new Vector2(gripEdge?-5.85f:-4,2),new Vector2(6,-3),blaze?new Vector2(-5,-3):new Vector2(6,4)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.12f || age>=215;
            var aim=mixedSeat==1 && age<260?new Vector2(-1,0):mixedPositions[mixedSeat==1?0:1]-own;
            if(aim.LengthSquared()>.001f){
                input.AimDirection=aim.Normalized;input.AimDirectionOffset=input.AimDirection;input.AimLength=aim.Length();
            }
            if(mixedSeat==1 && (age>=220 && age<226 || age>=242 && age<248 || age>=265 && age<271) ||
               !gripEdge && mixedSeat==0 && mixedTypes[0]==467463015 && age>=275 && age<279)input.InputFlags|=InputFlags.Ability1;
            if(!blaze && mixedSeat==0 && mixedTypes[0]==1606711539 && age>=265 && age<310 && mixedHealth[0]<240)
                input.InputFlags|=InputFlags.Ability5;
            if(blaze && mixedSeat==3){
                bool searing=mixedTypes[2]==1422481252;
                var ray=age<263?new Vector2(1,0):mixedPositions[0]+new Vector2(-.35f,0)-own;
                input.AimDirection=ray.Normalized;input.AimDirectionOffset=input.AimDirection;input.AimLength=searing && age<263?4:ray.Length();
                if(age>=235 && age<241){
                    if(searing)input.InputFlags|=InputFlags.Ability3;
                    else input.InputFlags|=InputFlags.Ability5;
                }
                if(age>=270 && age<276)input.InputFlags|=InputFlags.Ability1;
            }
        }else if(orbDrill && mixedTypes[1]==1463164578){
            var posts=new[]{new Vector2(-1,-4),new Vector2(-2.15f,0),new Vector2(-.87f,1.75f),new Vector2(5,-3)};
            goal=posts[mixedSeat];
            if(mixedSeat==1){
                if(age>=675)goal=new Vector2(-3.25f,0);
                var aim=-own;input.AimDirection=aim.Normalized;input.AimLength=aim.Length();
                if(age>=640 && age<646 || age>=661 && age<667 || age>=686 && age<692 || age>=735 && age<741 || age>=757 && age<763)
                    input.InputFlags|=InputFlags.Ability1;
            }
            holdStormPosition=(goal-own).Length()<.18f;
        }else if(orbDrill){
            var posts=new[]{new Vector2(-1,-4),new Vector2(-5,0),new Vector2(-4,5),new Vector2(4,5)};
            bool cards=mixedTypes[2]==1496688063;
            if(cards){posts[2]=new Vector2(4.93f,-2.1f);posts[3]=new Vector2(5,2.7f);}
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.3f || age>=600;
            if(mixedSeat==1){
                var aim=(age<700?new Vector2():new Vector2(3.6f,0))-own;
                input.AimDirection=aim.Normalized;input.AimLength=aim.Length();input.HoveredGameObject=default(GameObjectId);
                if(age>=640 && age<648 || age>=685 && age<693)input.InputFlags|=InputFlags.Ability3;
                if(age>=740 && age<870)input.InputFlags|=InputFlags.Ability1;
            }
            if(cards && mixedSeat==3 && age>=400 && age<409){
                var aim=mixedPositions[2]-own;input.AimDirection=aim.Normalized;input.AimLength=aim.Length();
                input.HoveredGameObject=new GameObjectId((uint)mixedIds[2],1);input.InputFlags|=InputFlags.Ability1;
            }
            if(cards && mixedSeat==2 && age>=655 && age<702){
                var aim=new Vector2(3.28f,-.75f)-own;
                input.AimDirection=aim.Normalized;input.AimLength=aim.Length();input.HoveredGameObject=default(GameObjectId);
                if(age>=666 && age<673)input.InputFlags|=InputFlags.Ability1;
            }
        }else if(guideDrill){
            var posts=new[]{new Vector2(0,0),new Vector2(-4,0),new Vector2(3,2),new Vector2(-3,4)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.35f || age>=220;
            if(mixedSeat==1){
                var aim=mixedPositions[0]-own;
                input.AimDirection=aim.Normalized;input.AimLength=aim.Length();input.HoveredGameObject=new GameObjectId(200,1);
                if(age>=238 && age<247 || age>=286 && age<295)input.InputFlags|=InputFlags.Ability3;
            }
        }else if(realmDrill){
            var posts=new[]{new Vector2(0,0),new Vector2(-3.5f,0),new Vector2(2,0),new Vector2(-3,3)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.4f;
            if(mixedSeat==1 || mixedSeat==2){
                var aim=mixedPositions[0]-own;
                input.AimDirection=aim.Normalized;input.AimLength=aim.Length();
                input.HoveredGameObject=new GameObjectId(200,1);
                if(mixedSeat==1){
                    if(age>=180 && age<297 || age>=354 && age<361 ||
                       age>=415 && age<422 || age>=478 && age<485)input.InputFlags|=InputFlags.Ability1;
                    if(age>=454 && age<462)input.InputFlags|=InputFlags.Ability2|InputFlags.SelfCast;
                }else if(age>=331 && age<339)input.InputFlags|=InputFlags.Ability2;
            }
        }else if(pixieDrill){
            var posts=new[]{new Vector2(2.6f,3.4f),new Vector2(-3,3),new Vector2(2.6f,0),new Vector2(0,0)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.5f;
            if(mixedSeat==2 || mixedSeat==3){
                if(mixedSeat==2 && pixieFunded<0 && (float)MixedState(mixedWorld,new GameObjectId(212,1),"Energy")>=30f)
                    pixieFunded=mixedTick;
                int elapsed=mixedTick-pixieFunded;
                int target=mixedSeat==3 || pixieFunded>=0 && elapsed>=82 && elapsed<119?0:3;
                var aim=mixedPositions[target]-own;input.AimDirection=aim.Normalized;input.AimLength=aim.Length();
                input.HoveredGameObject=new GameObjectId((uint)mixedIds[target],1);
                if(mixedSeat==3 && age>=165 && age<215)input.InputFlags|=InputFlags.Ability1;
                if(mixedSeat==2 && age>200){
                    if(pixieFunded<0 || elapsed>=44 && elapsed<51 || elapsed>=70 && elapsed<76 ||
                       elapsed>=95 && elapsed<103 || elapsed>=163 && elapsed<169)input.InputFlags|=InputFlags.Ability1;
                    else if(elapsed>=18 && elapsed<27){
                        input.AimDirection=new Vector2(0,1);input.AimLength=3;
                        input.InputFlags|=InputFlags.Ability6;
                    }
                }
            }
        }else if(soulLinkDrill && mixedTypes[3]==1134478706){
            var posts=new[]{new Vector2(-3,2),new Vector2(1.4f,-.85f),new Vector2(0,0),new Vector2(1.4f,.85f)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.25f;
            if(mixedSeat>0){
                int target=mixedSeat==3?1:mixedSeat==1?2:age<239?1:3;
                var aim=mixedPositions[target]-own;input.AimDirection=aim.Normalized;input.AimLength=aim.Length();
                input.HoveredGameObject=new GameObjectId((uint)mixedIds[target],1);
                bool cast=mixedSeat==2?(age>=209 && age<215 || age>=246 && age<252):
                    mixedSeat==3?age>=305 && age<311:age>=356 && age<362;
                if(cast)input.InputFlags|=InputFlags.Ability1;
            }
        }else if(soulLinkDrill){
            var posts=new[]{new Vector2(2,2.5f),new Vector2(-2.5f,3),new Vector2(2,0),new Vector2(0,0)};
            goal=posts[mixedSeat];holdStormPosition=(goal-own).Length()<.3f;
            if(mixedSeat==2 || mixedSeat==3){
                int target=mixedSeat==3?(age<150?2:0):(age<240?3:age<275?1:age<310?3:0);
                var aim=mixedPositions[target]-own;input.AimDirection=aim.Normalized;input.AimLength=aim.Length();
                input.HoveredGameObject=new GameObjectId((uint)mixedIds[target],1);
                bool cast=mixedSeat==3?(age>=130 && age<136 || age>=170 && age<176):
                    (age>=208 && age<214 || age>=244 && age<250 || age>=280 && age<286 ||
                     age>=327 && age<333 || age>=367 && age<373);
                if(cast)input.InputFlags|=InputFlags.Ability1;
            }
        }else if(prestigeDrill){
            var posts=new[]{new Vector2(-2,0),new Vector2(-4,3),new Vector2(2,0),new Vector2(0,0)};
            bool imageHealthDrill=mixedTypes[2]==1134478706;
            goal=imageHealthDrill && mixedSeat==0 && age>=860?new Vector2(2,2.5f):posts[mixedSeat];
            holdStormPosition=(own-goal).Length()<.35f;
            if(imageHealthDrill && prestigeImageSeen<0 && age>300 && mixedTick!=lastPrestigeScan && (mixedSeat==2 || mixedSeat==3)){
                lastPrestigeScan=mixedTick;
                for(uint i=500;i<610;i++){
                    var id=new GameObjectId(i,1);int type;
                    if(!TryType(mixedWorld,id,out type) || type!=1790910122)continue;
                    prestigeImagePosition=MixedState(mixedWorld,id,"Position");
                    prestigeImageSeen=mixedTick;break;
                }
            }
            if(imageHealthDrill && prestigeImageSeen>=0 && (mixedSeat==2 || mixedSeat==3)){
                int elapsed=mixedTick-prestigeImageSeen;
                var destination=prestigeImagePosition;
                if(mixedSeat==2 && elapsed>=210)destination=mixedPositions[elapsed<260?3:0];
                var aim=destination-own;input.AimDirection=aim.Normalized;input.AimLength=aim.Length();
                holdStormPosition=true;
                bool shoot=mixedSeat==2?(elapsed>=4 && elapsed<10 || elapsed>=24 && elapsed<30 || elapsed>=90 && elapsed<180 ||
                    elapsed>=218 && elapsed<225 || elapsed>=312 && elapsed<319):
                    (elapsed>=48 && elapsed<55 || elapsed>=68 && elapsed<75);
                if(shoot)input.InputFlags|=InputFlags.Ability1;
            }else if(mixedSeat==3 && holdStormPosition && age>190){
                float energy=MixedState(mixedWorld,new GameObjectId(214,1),"Energy");
                if(energy>=100 && prestigeFunded<0)prestigeFunded=mixedTick;
                int target=mixedHealth[0]>mixedHealth[2]?0:2;
                var aim=mixedPositions[target]-own;
                input.AimDirection=aim.Normalized;input.AimLength=aim.Length();
                input.HoveredGameObject=new GameObjectId((uint)mixedIds[target],1);
                int elapsed=mixedTick-prestigeFunded;
                if(prestigeFunded<0)input.InputFlags|=InputFlags.Ability1;
                else if(elapsed>=24 && elapsed<45){
                    input.AimDirection=new Vector2(0,1);input.AimLength=3;
                    input.InputFlags|=InputFlags.Ability7;
                }else if(elapsed>=63 && elapsed<70)input.InputFlags|=InputFlags.Ability1;
                else if(elapsed>=93 && elapsed<102)input.InputFlags|=InputFlags.Ability2;
                else if(elapsed>=150 && elapsed<180){
                    input.AimDirection=new Vector2(1,0);input.AimLength=0;input.HoveredGameObject=default(GameObjectId);
                    if(elapsed<157)input.InputFlags|=InputFlags.Ability1;
                }
            }
        }else if(fireballDrill && mixedRound==1 && age<970){
            goal=duelPosts[mixedSeat];
            if(interveneDrill){
                var posts=new[]{new Vector2(6,5),new Vector2(-3,1),new Vector2(2,1),new Vector2(0,1)};
                if(sunriseDrill){posts[1]=new Vector2(-.8f,1);posts[2]=new Vector2(.9f,1);posts[3]=new Vector2(0,4);}
                goal=posts[mixedSeat];
                bool ready=(mixedPositions[1]-posts[1]).Length()<.45f && (mixedPositions[2]-posts[2]).Length()<.45f &&
                    (mixedPositions[3]-posts[3]).Length()<.45f;
                // At close range the two clients can render different smoothed
                // positions. Use the shared round clock to start the counter drill.
                if(sunriseDrill){
                    if(age>=300)drillStart=mixedFightStart+300;
                }else if(drillStart<0 && ready)drillStart=mixedTick;
                holdStormPosition=drillStart>=0 || mixedSeat==0;
                if(mixedSeat==1 && holdStormPosition){
                    int elapsed=mixedTick-drillStart;
                    if(elapsed>=12 && elapsed<21){if(!sunriseDrill)input.AimDirection=new Vector2(-1,0);input.InputFlags|=InputFlags.Ability1;}
                    int dashStart=sunriseDrill?68:48;
                    if(elapsed>=dashStart && elapsed<dashStart+9)input.InputFlags|=InputFlags.Ability3;
                    if(!sunriseDrill && elapsed>=88 && elapsed<97)input.InputFlags|=InputFlags.Ability1;
                }
                bool mirrorDrill=sunriseDrill && mixedTypes[3]==1496688063;
                if(mirrorDrill && mixedSeat==3 && drillStart>=0){
                    int elapsed=mixedTick-drillStart;
                    input.AimDirection=new Vector2(1,0);input.AimLength=5;
                    if(elapsed>=18 && elapsed<27)input.InputFlags|=InputFlags.Ability3;
                    if(elapsed>=111){
                        var cursor=mixedPositions[2]-own;
                        if(cursor.LengthSquared()>.0001f){input.AimDirection=cursor.Normalized;input.AimLength=cursor.Length();}
                        if(grandDrill){
                            if(elapsed<118)input.InputFlags|=InputFlags.Ability2;
                        }else if(elapsed<117 || elapsed>=139 && elapsed<145)input.InputFlags|=InputFlags.Ability1;
                    }
                }
                if(sunriseDrill && mixedSeat==2 && holdStormPosition){
                    int elapsed=mixedTick-drillStart;
                    if(mirrorDrill && elapsed>=0 && elapsed<17)mirrorOrigin=mixedPositions[3];
                    input.AimDirection=new Vector2(0,1);input.AimLength=.5f;
                    if(elapsed>=86){
                        var landing=(mirrorDrill?mirrorOrigin:mixedPositions[3])+new Vector2(.25f,0)-own;
                        input.AimDirection=landing.Normalized;input.AimLength=landing.Length();
                    }
                    if(elapsed>=50 && elapsed<58)input.InputFlags|=InputFlags.Ability4;
                }
            }else if(searingDrill && (mixedSeat==1 || mixedSeat==2)){
                float spacing=hammerDrill?.8f:2f;
                var casterPost=new Vector2(-spacing,1);var targetPost=new Vector2(spacing,1);
                goal=mixedSeat==1?targetPost:casterPost;
                bool ready=(mixedPositions[2]-casterPost).Length()<.45f && (mixedPositions[1]-targetPost).Length()<.45f;
                if(drillStart<0 && ready)drillStart=mixedTick;
                holdStormPosition=drillStart>=0;
                if(radiantDrill && mixedSeat==1 && holdStormPosition && mixedTick-drillStart>=6 && mixedTick-drillStart<15)
                    input.InputFlags|=InputFlags.Ability4;
                if(hammerDrill){
                    int elapsed=mixedTick-drillStart;
                    if(mixedSeat==1 && holdStormPosition && (elapsed>=20 && elapsed<73 || elapsed>=285 && elapsed<297))
                        input.InputFlags|=InputFlags.Ability1;
                }else if(mixedSeat==2 && holdStormPosition && searingFireDrill){
                    float energy=MixedState(mixedWorld,new GameObjectId(212,1),"Energy");
                    if(searingFunded<0 && energy>=50)searingFunded=mixedTick;
                    int elapsed=mixedTick-searingFunded;
                    if(searingFunded<0 && mixedTick-drillStart>=20)input.InputFlags|=InputFlags.Ability1;
                    else if(searingFunded>=0 && elapsed>=22 && elapsed<36)input.InputFlags|=InputFlags.EXAbility1;
                    else if(searingFunded>=0 && (elapsed>=69 && elapsed<75 || elapsed>=99 && elapsed<105))input.InputFlags|=InputFlags.Ability1;
                }else if(mixedSeat==2 && holdStormPosition && mixedTick-drillStart>=20 && mixedTick-drillStart<30)
                    input.InputFlags|=moltenDrill?InputFlags.Ability5:flamestrikeDrill?InputFlags.Ability4:InputFlags.Ability3;
            }else if(fireStormDrill && (mixedSeat==1 || mixedSeat==2)){
                bool ready=(mixedPositions[1]-duelPosts[1]).Length()<.45f &&
                           (mixedPositions[2]-duelPosts[2]).Length()<.45f;
                if(drillStart<0 && age>500 && ready)drillStart=mixedTick;
                holdStormPosition=drillStart>=0;
                if(mixedSeat==2 && holdStormPosition){
                    int elapsed=mixedTick-drillStart;
                    if(elapsed>=24 && elapsed<36)input.InputFlags|=InputFlags.Ability2;
                    if(elapsed>=114 && elapsed<126)input.InputFlags|=InputFlags.Ability1;
                }
            }else if(!fireStormDrill && mixedSeat==2 && age>560 && range<4){
                if(drillStart<0)drillStart=mixedTick;
                int elapsed=mixedTick-drillStart;
                if(mixedHealth[1]>230 && (elapsed<6 || elapsed>=32 && elapsed<38))input.InputFlags|=InputFlags.Ability1;
            }
        }
        else if(barrageDrill && mixedRound==1 && age<1020){
            goal=duelPosts[mixedSeat];
            if(mixedSeat==1 && age>200 && barrageSeen<0 && !barrageWounded){
                barrageWounded=MixedState(mixedWorld,new GameObjectId(212,1),"Health")<=230;
                if(!barrageWounded && range<=2)input.InputFlags|=InputFlags.Ability1;
            }
            if(mixedSeat==2 && age>200){
                goal=range>1.7f && !barrageRequested?other:own;
                float energy=MixedState(mixedWorld,new GameObjectId(212,1),"Energy");
                if(energy>=25 && barrageSeen<0){
                    barrageRequested=true;
                    if(barrageFunded<0)barrageFunded=mixedTick;
                    if(mixedTick-barrageFunded>=25)input.InputFlags|=mixedCount==6?
                        (InputFlags.EX|InputFlags.Ability2):InputFlags.EXAbility1;
                }else if(!barrageRequested && range<2)input.InputFlags|=InputFlags.Ability1;
                else if(!shortBarrage && barrageSeen>=0 && mixedTick-barrageSeen>=185 && mixedTick-barrageSeen<204)
                    input.InputFlags|=InputFlags.Ability2;
            }
        }
        else if(chargeDrill && mixedRound==1 && age<1050)
        {
            goal=mixedSeat==0?new Vector2(-4.0f,1):duelPosts[mixedSeat];
            if(chargeOn>=0)goal=own;
            else if(mixedSeat==1 && age>200){
                goal=range>1.65f?other:own;
                float energy=MixedState(mixedWorld,new GameObjectId(210,1),"Energy");
                if(range<2f)input.InputFlags|=energy<100?InputFlags.Ability1:InputFlags.Ability7;
            }
        }
        else if(leapDrill && mixedRound==1 && age<1050)
        {
            goal=duelPosts[mixedSeat];
            if(mixedSeat==2 && ((own-goal).Length()<.4f || leapOn>=0))goal=own;
            if(mixedSeat==1){
                if(leapOn<0 && age>220 && range<5f){
                    goal=own;input.InputFlags|=InputFlags.Ability3;
                }else if(leapOn>=0 && stompOn<0){
                    float energy=MixedState(mixedWorld,new GameObjectId(210,1),"Energy");
                    goal=range>1.65f?other:own;
                    if(mixedTick-leapOn>45 && energy<25)input.InputFlags|=InputFlags.Ability1;
                    else if(mixedTick-leapOn>273 && range<5f)input.InputFlags|=InputFlags.EXAbility1;
                }else if(stompOn>=0)goal=own;
            }
        }
        else if(wallDrill && mixedRound==1 && age<1050)
        {
            // Original Mount Araz tick 6049. Hold aim throughout windup and
            // let the players settle after sending their last movement input.
            var casterPost=new Vector2(4.412f,9.512f);
            var targetPost=new Vector2(4.485f,11.363f);
            goal=mixedSeat==1?casterPost:mixedSeat==2?targetPost:duelPosts[mixedSeat];
            if(mixedSeat==2 && wallWaypoint<2){
                // Approach the northern wall from inside the arena. A direct
                // route from the western spawn ends at the southern barrier.
                var waypoint=wallWaypoint==0?new Vector2(1,1):casterPost;
                if((own-waypoint).Length()<.8f) wallWaypoint++;
                else goal=waypoint;
            }
            if(mixedSeat==1 || mixedSeat==2){
                var post=mixedSeat==1?casterPost:targetPost;
                if(wallAtPost<0 && (own-post).Length()<.38f) wallAtPost=mixedTick;
                if(wallAtPost>=0) goal=own;
                if(mixedSeat==1){
                    input.AimDirection=new Vector2(-.0985f,.9951f).Normalized;
                    // The latest remote transform trails the target's predicted
                    // stop. Fire once it is in front of the shield near the wall.
                    if(wallCastAt<0 && wallAtPost>=0 && mixedTick-wallAtPost>=24 &&
                       (other-targetPost).Length()<2.5f && other.Y>own.Y+.4f && Math.Abs(other.X-own.X)<1.25f)
                        wallCastAt=mixedTick;
                    if(wallCastAt>=0 && mixedTick-wallCastAt<9) input.InputFlags|=InputFlags.Ability5;
                }
            }
        }
        else if(slamDrill && mixedRound==1 && age<1050)
        {
            goal=duelPosts[mixedSeat];
            if(mixedSeat==1)goal=new Vector2(.8f,1);
            if(mixedSeat==2)goal=new Vector2(-.8f,1);
            if(mixedSeat==1 && range<2.6f && (own-goal).Length()<.55f && (other-new Vector2(-.8f,1)).Length()<.55f)
            {
                if(mixedHealth[2]>215)input.InputFlags|=InputFlags.Ability1;
                else if(age%30<12)input.InputFlags|=InputFlags.EXAbility2;
            }
            if(mixedHealth[2]<215 && mixedSeat==2) goal=own;
        }
        else if(defenseDrill && mixedRound==1 && age<1050)
        {
            goal=duelPosts[mixedSeat];
            if(guardOn>=0 && (mixedSeat==1 || mixedSeat==2)) goal=own;
            if(mixedSeat==1 && guardOn<0 && age>260 && (own-goal).Length()<.55f &&
               (mixedPositions[2]-duelPosts[2]).Length()<.55f) input.InputFlags|=InputFlags.Ability4;
            if(mixedSeat==2 && guardOn>=0 && mixedTick-guardOn<44) input.InputFlags|=InputFlags.Ability1;
            if(mixedSeat==1 && guardOn>=0 && mixedTick-guardOn>150 && dashOn<0)
                input.InputFlags|=InputFlags.Ability5;
        }
        else if(volleyOnly && mixedRound==1)
        {
            goal=duelPosts[mixedSeat];
            if(mixedSeat==1) goal=new Vector2(4.5f,1);
            if(mixedSeat==2 && mixedTypes[2]==1463164578 && (own-goal).Length()<.5f &&
               (mixedPositions[1]-new Vector2(4.5f,1)).Length()<.5f)
            {
                // Sustain the single input across frame stalls. A confirmed hit ends the press.
                if(mixedHealth[1]==260) input.InputFlags|=InputFlags.Ability2;
            }
        }
        else if(thornDrill && mixedRound==1 && age<1020)
        {
            goal=duelPosts[mixedSeat];
            if(mixedSeat==1)
            {
                if(age>=370 && age<384) input.InputFlags|=InputFlags.Ability2;
                if(age>=420 && age<600) goal=own;
                if(age>=600) goal=new Vector2(4.5f,1);
            }
            if(mixedSeat==2 && mixedTypes[2]==1463164578)
            {
                if((age>=445 && age<455)||(age>=471 && age<481)||(age>=497 && age<507))
                    input.InputFlags|=InputFlags.Ability1;
                if(age>=640 && age<970 && mixedHealth[1]>=218) input.InputFlags|=InputFlags.Ability2;
            }
        }
        else if(projectileDrill && mixedRound==1 && age<760)
        {
            Vector2[] posts={new Vector2(-2,1),new Vector2(4.5f,1),new Vector2(-3,-4),new Vector2(3,-4)};
            goal=posts[mixedSeat];
            if(mixedSeat==1)
            {
                if(drillStart<0 && (own-goal).Length()<.65f && (mixedPositions[0]-posts[0]).Length()<.65f)
                    drillStart=mixedTick;
                int elapsed=mixedTick-drillStart;
                if(drillStart>=0 && ((elapsed>=18 && elapsed<30) || (elapsed>=204 && elapsed<216)))
                {
                    if(elapsed>=204)
                    {
                        input.AimDirection=new Vector2(0,1);input.AimLength=9.5f;
                        input.HoveredGameObject=default(GameObjectId);
                    }
                    input.InputFlags|=InputFlags.Ability2;
                }
            }
        }
        else if(mixedRound==1)
        {
            // Blue survives near the real vortex center. Red waits beyond the closing circle.
            goal=blue ? new Vector2(.0414f,(mixedSeat/2-1)*.8f) : new Vector2(16f,(mixedSeat/2-1)*1.7f);
        }
        else
        {
            goal=other;
            if(range<1.8f) goal=own;
            int cycle=(age+mixedSeat*3)%120;
            if(blue && mixedSeat==0 && range<5.2f && cycle<10) input.InputFlags|=InputFlags.Ability4;
            else if(focus && range<6 && cycle>=21 && cycle<31) input.InputFlags|=InputFlags.Ability2;
            else if(range<2.6f && (focus ? (age+mixedSeat*2)%22<9 : (age+mixedSeat*9)%156<10))
                input.InputFlags|=InputFlags.Ability1;
        }
        var movement=holdStormPosition?new Vector2():routes.Heading(mixedTick,own,goal);
        if(flashFreezeDrill && mixedSeat==1){
            if(age>=538 && age<614)movement=new Vector2(0,1);
            if(age>=542 && age<552 || age>=593 && age<603)input.InputFlags|=InputFlags.Ability1;
        }
        if(vaultDrill && mixedSeat==2 && vaultFunded>=0 && mixedTick-vaultFunded<13)
            movement=(own-mixedPositions[3]).Normalized;
        if(whipDrill && mixedSeat==2 && age>=277 && age<296)movement=new Vector2(1,0);
        if(graspDrill && mixedSeat==0 && (age>=261 && age<320 || age>=529 && age<585))movement=new Vector2(1,0);
        if(entangleDrill && mixedSeat==2 && age>=547 && age<615)movement=new Vector2(0,1);
        if(clarityDrill && mixedSeat==1 && age>=266 && age<279)movement=new Vector2(1,0);
        if(guideDrill && mixedSeat==0 && age>=282 && age<307)movement=new Vector2(0,1);
        if(holdStormPosition && heatDrill && mixedSeat==2){
            int elapsed=mixedTick-drillStart;
            if(elapsed>=29 && elapsed<96)movement=new Vector2(0,elapsed<48 || elapsed>=75?1:-1);
        }
        input.InputDirection=movement; input.LocalSpaceInputDirection=movement;
        if(movement.LengthSquared()>.01f) input.InputFlags|=InputFlags.Move;
        if(lastIntent!=mixedTick)
        {
            lastIntent=mixedTick;
            intents.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4:R},{5:R},{6}",
                mixedTick,mixedIds[mixedSeat],mixedRound,mixedIds[foe],movement.X,movement.Y,(int)input.InputFlags));
        }
    }
}
