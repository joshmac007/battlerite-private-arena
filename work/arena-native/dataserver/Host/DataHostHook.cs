// Host-side half of the DataHost integration: implements the partial hook declared in MixedArenaHost.cs
// and reads the host's own state (heroes, vitals, types, teams, seats) into HostMirror.HeroState rows,
// using the slot rules of the legacy writers:
//   updates: combat/ArenaStockFrames.cs ArenaWriteVitalsEntry + bootstrap/ArenaStockLife.cs ArenaWriteDeathFields
//   init spawn: ArenaBattleFrames.cs BattleFrame (initialize branch) + bootstrap/ArenaStockChildren.cs ArenaChildLinks
// Compiled only by dataserver/build_data_host.ps1; the normal build_mixed_host.ps1 build never sees this file,
// so the partial method has no implementation there and its call compiles to nothing.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Host;

internal sealed partial class MixedArenaHost
{
    readonly HostMirror dataHost=HostMirror.Create();
    readonly List<HostMirror.HeroState> dataHostRows=new List<HostMirror.HeroState>();
    readonly List<HostMirror.ShotState> dataHostShots=new List<HostMirror.ShotState>();

    partial void DataEnvelope(int recipient,bool init,ref byte[] data)
    {
        if(dataHost==null)return;
        var legacy=data;
        try{
            if(recipient==0){
                int ms;ReadMs(data,out ms);
                var sim=dataHost.SimHost;
                if(sim!=null && !dataHost.Failed){
                    if(init){SimSwapMatch();SimPreload();}
                    if(simSeeded && sim.DrillMode){
                        var ph=room.Match.Phase;
                        if((ph==ArenaMatchPhase.Fighting || ph==ArenaMatchPhase.SuddenDeath) && drillFightStart<0)drillFightStart=room.Match.PhaseStartTick;
                        if(drillFightStart>=0)sim.DrillTick(tick-drillFightStart-DataHost.Host.HostSim.DrillSettle,tick,ms);
                    }
                    if(simSeeded){var si=SimInputs();sim.ClientCounter=lastCastCounter;sim.Step(tick,ms,si);}
                }
                dataHostRows.Clear();
                for(int i=0;i<n;i++){
                    if(sim==null || init || !simSeeded){dataHostRows.Add(DataHostHero(i,init));continue;}
                    var h=new HostMirror.HeroState{Seat=i,Index=heroes[i].Entity,Generation=heroes[i].Generation,TypeId=RealType(i),Wire=heroes[i].WireType,Position=heroes[i].Position};
                    h.Owner=i;      // every owner gets its hero as LocalUser state (retail), which carries LastClientCastCounter
                    sim.FillHero(h);
                    if(lastCastCounter!=null)h.Add("LastClientCastCounter",Gameplay.GameValue.Create<int>(lastCastCounter[i]));
                    try{if(i<peers.Count && peers[i]!=null)h.Add("Latency",Gameplay.GameValue.Create<float>(peers[i].AverageRoundtripTime*1000f*0.5f));}catch{}
                    dataHostRows.Add(h);
                }
                dataHostShots.Clear();
                if(sim==null)foreach(var shot in launched){var s=DataHostShot(shot);if(s!=null)dataHostShots.Add(s);}
                if(init)dataHost.SeedOpening(n,opening.Select(o=>Tuple.Create(o.Data,o.Bits)));
                dataHost.BeginTick(tick,ms,init,n,dataHostRows,dataHostShots);
            }
            if(clientWorldAck!=null && recipient<clientWorldAck.Length && clientWorldAck[recipient]>appliedWorldAck[recipient]){
                appliedWorldAck[recipient]=clientWorldAck[recipient];dataHost.AckTick(recipient,clientWorldAck[recipient]);
            }
            data=dataHost.Envelope(recipient,init,data);
        }catch(Exception ex){data=legacy;dataHost.Fail(ex);}
    }

    // ---------------- DATAHOST_MODE=sim bridge ----------------
    bool simSeeded;int drillFightStart=-1;
    readonly Dictionary<string,int> simFlags=new Dictionary<string,int>();
    int[] simPrevHeld,simLastAck;
    readonly List<Tuple<int,int,int,ClientFrame>> counterPresses=new List<Tuple<int,int,int,ClientFrame>>();
    bool[] usesCounter=new bool[6];long unresolvedCounter;int moveLogs;

    // ---------------- client frames (per input message) ----------------
    // Every client message carries up to 25 recent client frames (duration, running end time, input direction, flags,
    // cast slot / client cast counter). NativeTrainingInput keeps only the last one; this decoder (same layout as
    // NativeTrainingInput.Read) queues every new frame (end time > last seen) per seat, so the sim executes the client's
    // own commands (MoveCommand per frame, LastCommandTime = frame end) and no press between two host ticks is lost.
    sealed class ClientFrame{public float Dt,End,AimLength;public MathCore.Vector2 Dir,Aim;public int Flags,CastSlot,CastCounter;}
    List<ClientFrame>[] frameQueue;float[] lastFrameEnd;int[] lastFrameFlags,lastCastCounter;
    static readonly Type CtlType=typeof(Gameplay.GameClient).Assembly.GetType("#vNb.#Obc",true);
    static readonly Type SampleType=typeof(Gameplay.GameClient).Assembly.GetType("#vNb.#E7b+#Xd",true);
    static readonly System.Reflection.MethodInfo CtlRead=CtlType.GetMethod("Deserialize",System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
    static readonly System.Reflection.MethodInfo SampleRead=SampleType.GetMethod("Deserialize",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public);
    static readonly System.Reflection.FieldInfo[] SampleFields=SampleType.GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
    // Controls (#Obc) aim of the message (NativeTrainingInput: #c Vector2 = aim direction, #a float = aim length).
    static readonly System.Reflection.FieldInfo CtlAim=CtlType.GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic).Single(f=>f.Name=="#c" && f.FieldType==typeof(MathCore.Vector2));
    static readonly System.Reflection.FieldInfo CtlAimLength=CtlType.GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic).Single(f=>f.Name=="#a" && f.FieldType==typeof(float));
    long framesDecoded,frameErrors;
    // ---------------- snapshot delivery (acked baselines, feel.md item 7) ----------------
    // The init envelope goes ReliableOrdered (it follows the reliable kit preloads). Later envelopes go UnreliableSequenced once the
    // client has acknowledged the init tick; before that they are dropped (the acked-baseline Worlds resend their content), so an
    // unreliable spawn can never overtake a reliable preload. DATAHOST_SNAPSHOTS=reliable (or a failed mirror) keeps ReliableOrdered.
    int[] clientWorldAck,appliedWorldAck=Enumerable.Repeat(-1,8).ToArray();int snapshotInitTick=-1;
    public long SnapshotsUnreliable,SnapshotsDroppedBeforeInitAck;
    partial void DataSend(int recipient,bool init,ref Lidgren.Network.NetDeliveryMethod method,ref bool send)
    {
        if(dataHost==null || !dataHost.AckedSnapshots || dataHost.Failed)return;
        if(init){snapshotInitTick=tick;return;}
        int ack=clientWorldAck!=null && recipient<clientWorldAck.Length?clientWorldAck[recipient]:-1;
        if(snapshotInitTick<0 || ack<snapshotInitTick){send=false;SnapshotsDroppedBeforeInitAck++;return;}
        method=Lidgren.Network.NetDeliveryMethod.UnreliableSequenced;SnapshotsUnreliable++;
        if(recipient==0 && tick%300==0){
            string rtt="";try{rtt=string.Join(",",peers.Select(p=>p==null?0:Math.Round(p.AverageRoundtripTime*1000)));}catch{}
            dataHost.Log("{\"event\":\"snapshots\",\"tick\":"+tick+",\"unreliable\":"+SnapshotsUnreliable+",\"droppedBeforeInitAck\":"+SnapshotsDroppedBeforeInitAck+",\"ack\":["+string.Join(",",clientWorldAck)+"],\"rttMs\":["+rtt+"]}");
        }
    }
    partial void DataInput(int seat,Lidgren.Network.NetIncomingMessage message)
    {
        if(dataHost==null || dataHost.SimHost==null || seat<0 || seat>=n)return;
        if(frameQueue==null){frameQueue=Enumerable.Range(0,n).Select(i=>new List<ClientFrame>()).ToArray();lastFrameEnd=Enumerable.Repeat(float.NegativeInfinity,n).ToArray();lastFrameFlags=new int[n];lastCastCounter=new int[n];clientWorldAck=Enumerable.Repeat(-1,n).ToArray();}
        try{
            int len=message.LengthBytes;var raw=message.PeekBytes(len);
            if(len<5)return;
            int bits=BitConverter.ToInt32(raw,0);
            if(bits<38 || bits>(len-4)*8)return;
            var envBytes=new byte[(bits+7)/8];Array.Copy(raw,4,envBytes,0,envBytes.Length);
            var env=new StunNetwork.NetBufferIn(envBytes,bits,0);
            if(env.ReadRangedInteger(0,63)!=1)return;
            int size=env.ReadInt32();
            if(size<19 || size>bits-env.Position)return;
            var data=new StunNetwork.NetBufferIn(env.ReadBytes((size+7)/8),size,0);
            int worldAck=data.ReadRangedInteger(-1,108000);
            if(worldAck>clientWorldAck[seat])clientWorldAck[seat]=worldAck;   // newest world tick this client received (acked baselines)
            bool hasActor=data.ReadBoolean(),hasSamples=data.ReadBoolean();
            data.ReadPadBits();
            if(!hasActor || !hasSamples)return;
            object ctl=Activator.CreateInstance(CtlType);object[] a={data};CtlRead.Invoke(ctl,a);data=(StunNetwork.NetBufferIn)a[0];
            var msgAim=(MathCore.Vector2)CtlAim.GetValue(ctl);float msgAimLength=(float)CtlAimLength.GetValue(ctl);
            data.ReadPadBits();
            int count=data.ReadByte();if(count==0 || count>25)return;
            float end=data.ReadFloat();
            object state=Activator.CreateInstance(SampleType);
            for(int i=0;i<count;i++){
                float dt=data.ReadFloat();if(dt<0 || float.IsNaN(dt) || float.IsInfinity(dt))return;
                end+=dt;
                data.ReadRangedInteger(-1,108000);data.ReadPadBits();
                object[] sa={data,state,false};state=SampleRead.Invoke(null,sa);data=(StunNetwork.NetBufferIn)sa[0];data.ReadPadBits();
                if(end<=lastFrameEnd[seat])continue;              // frames are re-sent in later messages
                var f=new ClientFrame{Dt=dt,End=end,Aim=msgAim,AimLength=msgAimLength};var ints=new List<int>();
                foreach(var fi in SampleFields){var v=fi.GetValue(state);
                    if(v is MathCore.Vector2)f.Dir=(MathCore.Vector2)v;else if(v is Gameplay.InputFlags)f.Flags=(int)(Gameplay.InputFlags)v;else if(v is int)ints.Add((int)v);}
                if(ints.Count>2){f.CastSlot=ints[0];f.CastCounter=ints[2];}
                frameQueue[seat].Add(f);lastFrameEnd[seat]=end;framesDecoded++;
            }
        }catch(Exception){frameErrors++;}
    }
#if DATAHOST_INPUT_HOOK
    // Press latch (needs the per-message hook in MixedArenaHost.ReadNetwork, see the report): every decoded client
    // message ORs its Pressed flags and held-button rising edges into the seat's latch; SimInputs consumes it once per tick,
    // so a tap that starts and ends between two host ticks still reaches the sim.
    int[] simLatch,simLatchHeld;
    partial void DataInput(int seat,NativeTrainingInput sample)
    {
        if(dataHost==null || dataHost.SimHost==null)return;
        if(simLatch==null){simLatch=new int[n];simLatchHeld=new int[n];}
        int held=(int)sample.Held;
        simLatch[seat]|=(int)sample.Pressed|(held&~simLatchHeld[seat]);
        simLatchHeld[seat]=held;
    }
#endif
    // The round/match rules stay ArenaMatch; its round world becomes the sim (deaths, vortex, round resets).
    sealed class SimRoundWorld : IArenaRoundWorld
    {
        readonly MixedArenaHost h;public SimRoundWorld(MixedArenaHost host){h=host;}
        public void ResetRound(int round){h.SimResetRound(round);}
        // Drills: deaths never end the round; after the last drill team 2 yields every round so the match finishes normally.
        public bool IsAlive(int seat){var s=h.dataHost.SimHost;if(s.DrillMode)return !s.DrillsDone || h.teams[seat]==1;return s.Alive(seat);}
        public float DistanceSquaredFromVortexCenter(int seat){var p=h.dataHost.SimHost.Position(seat);return p.X*p.X+p.Y*p.Y;}
        public void ApplyVortexDamage(int seat,int amount){if(!h.dataHost.SimHost.DrillMode)h.dataHost.SimHost.VortexDamage(seat,amount);}
    }
    void SimSwapMatch()
    {
        var field=typeof(TeamArenaWorld).GetField("Match",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
        field.SetValue(room,new ArenaMatch(teams,tick+1,new SimRoundWorld(this)));
        Console.WriteLine("DataHost sim: ArenaMatch now driven by MatchSim from tick {0}",tick+1);
    }
    // The host's opening preloads only the types the legacy rules use. MatchSim can spawn any object of the roster's
    // kits, so preload every networked type under each champion's folder (Characters\<Champion>\...) plus the shared
    // Characters\General types; a spawn of an unloaded type throws on the client (EffectAsset lookup) and corrupts
    // later deserialization of that object.
    void SimPreload()
    {
        var cat=dataHost.SimHost.Sim.Data.Catalog;
        var folders=new List<string>{@"Characters\General\"};
        foreach(int t in RealTypes().Distinct()){var ct=cat.Get(t);folders.Add(ct.Path.TrimEnd((char)92)+(char)92);}   // a character's Path is its own folder (Characters\Igniter)
        int count=0;
        foreach(var rt in cat.Types){
            if(rt.Path==null || !folders.Any(f=>rt.Path.StartsWith(f,StringComparison.Ordinal)))continue;
            int w;if(!wire.TryGetValue(rt.Id,out w))continue;
            int bits;var preload=NativeTrainingFrames.PreloadChampion(w,out bits);Broadcast(preload,bits);count++;
        }
        Console.WriteLine("DataHost sim: preloaded {0} kit types from {1}",count,string.Join(", ",folders));
    }
    void SimResetRound(int round)
    {
        int ms=initialMs+(tick-300)*1000/30;
        var sim=dataHost.SimHost;
        if(!simSeeded){
            sim.Seed(tick,ms,n,RealTypes(),teams,spawns,SimRites(),heroes.Select(x=>x.Entity).ToArray());
            simSeeded=true;
        } else {
            room.ResetRound(round);                 // keep the legacy room (HUD / owner kits) in step
            sim.ResetRound(round,tick,ms,spawns);
        }
    }
    int Flag(string name){int v;if(simFlags.TryGetValue(name,out v))return v;try{v=Convert.ToInt32(Enum.Parse(typeof(Gameplay.InputFlags),name));}catch{v=0;}simFlags[name]=v;return v;}
    // Decoded client controls -> SeatInput. Presses: rising edges of the held buttons plus a new message's Pressed flags.
    Dictionary<int,DataHost.Sim.SeatInput> SimInputs()
    {
        if(simPrevHeld==null){simPrevHeld=new int[n];simLastAck=Enumerable.Repeat(-1,n).ToArray();}
        var phase=room.Match.Phase;
        bool fighting=phase==ArenaMatchPhase.Fighting || phase==ArenaMatchPhase.SuddenDeath;
        var result=new Dictionary<int,DataHost.Sim.SeatInput>();
        counterPresses.Clear();
        for(int i=0;i<n;i++){
            var s=input[i];var si=new DataHost.Sim.SeatInput();
            int held=(int)s.Held,pressed=held&~simPrevHeld[i];
            if(s.Ack!=simLastAck[i]){pressed|=(int)s.Pressed;simLastAck[i]=s.Ack;}
#if DATAHOST_INPUT_HOOK
            if(simLatch!=null){pressed|=simLatch[i];simLatch[i]=0;}
#endif
            simPrevHeld[i]=held;
            var frames=frameQueue==null?null:frameQueue[i];
            if(!fighting || !owned[i]){
                // Outside the fight the frames are not executed, but LastCommandTime still acknowledges them: the client
                // keeps every unacknowledged command for reprediction (its _Commands buffer grew to 800+ and the client crashed).
                if(frames!=null){if(frames.Count>0)dataHost.SimHost.AcknowledgeCommands(i,frames[frames.Count-1].End);frames.Clear();}
                result[i]=si;continue;}
            int pressIdx=-1;
            if(frames!=null && lastFrameEnd[i]>float.NegativeInfinity){
                // Client commands: one MoveCommand per client frame; presses = flag rising edges between frames (no lost taps)
                // plus client cast-counter increments (client-predicted casts; stays 0 for scripted observers).
                si.Commands=new List<DataHost.Movement.MoveCommand>();
                foreach(var f in frames){
                    var dir=f.Dir;float l=(float)Math.Sqrt(dir.LengthSquared());if(l>1)dir=new MathCore.Vector2(dir.X/l,dir.Y/l);
                    si.Commands.Add(new DataHost.Movement.MoveCommand(dir,f.Dt,f.End));
                    if(dataHost.SimHost.DrillMode && dir.LengthSquared()>1e-6f && moveLogs++<400)dataHost.Log("{\"event\":\"move-frame\",\"tick\":"+tick+",\"seat\":"+i+",\"dir\":["+dir.X.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+","+dir.Y.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"],\"dt\":"+f.Dt.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"}");
                    pressed|=f.Flags&~lastFrameFlags[i];lastFrameFlags[i]=f.Flags;
                    if(f.CastCounter!=lastCastCounter[i]){if(f.CastCounter>lastCastCounter[i] && f.CastSlot>=0){counterPresses.Add(Tuple.Create(i,f.CastSlot,f.CastCounter,f));if(pressIdx<0)pressIdx=si.Commands.Count-1;}lastCastCounter[i]=f.CastCounter;}
                    held=f.Flags;
                }
                frames.Clear();
            }
            if(si.Commands==null && (held&Flag("Move"))!=0 && s.Movement.LengthSquared()>.001f){var m=s.Movement;float l=(float)Math.Sqrt(m.LengthSquared());si.Move=l>1?new MathCore.Vector2(m.X/l,m.Y/l):m;}
            if(s.Direction.LengthSquared()>.001f)si.Aim=s.Direction;
            if(s.HasAimLength && !float.IsNaN(s.AimLength))si.AimLength=s.AimLength;
            bool ex=((held|pressed)&Flag("EX"))!=0;
            bool selfCast=((held|pressed)&Flag("SelfCast"))!=0;
            if(selfCast)si.AimLength=0f;
            if((pressed&Flag("Interrupt"))!=0)si.Cancel=true;
            var aimDir=s.Direction.LengthSquared()>.001f?s.Direction:new MathCore.Vector2(0,0);
            MathCore.Vector2? cursor=selfCast?(MathCore.Vector2?)dataHost.SimHost.Position(i):null;
            if(!selfCast && s.HasAimLength && !float.IsNaN(s.AimLength) && aimDir.LengthSquared()>.001f)cursor=dataHost.SimHost.Position(i)+aimDir.Normalized*s.AimLength;
            for(int k=1;k<=8;k++){
                int f=Flag("Ability"+k);if(f==0)continue;
                if((pressed&f)==0 && !(k==1 && (held&f)!=0))continue;   // M1 repeats while held (as the legacy room routes it)
                bool inst=dataHost.SimHost.IsInstantCast(i,k,ex);
                si.Presses.Add(new DataHost.Sim.CastPress{Slot=k,Ex=ex,AimDir=inst?aimDir:default(MathCore.Vector2),Cursor=inst||selfCast?cursor:null});
            }
            if((pressed&Flag("EXAbility1"))!=0){bool inst=dataHost.SimHost.IsInstantCast(i,2,true);si.Presses.Add(new DataHost.Sim.CastPress{Slot=2,Ex=true,AimDir=inst?aimDir:default(MathCore.Vector2),Cursor=inst||selfCast?cursor:null});}
            if((pressed&Flag("EXAbility2"))!=0){bool inst=dataHost.SimHost.IsInstantCast(i,3,true);si.Presses.Add(new DataHost.Sim.CastPress{Slot=3,Ex=true,AimDir=inst?aimDir:default(MathCore.Vector2),Cursor=inst||selfCast?cursor:null});}
            // Client-predicted casts: the client's cast slot is the owner AbilityStateSystem ability row; once a seat's client
            // counts casts, the counter is the press source (supersedes button edges, which would double the cast).
            bool counted=false;
            if(Environment.GetEnvironmentVariable("DATAHOST_PRESS_SOURCE")=="edge")counterPresses.Clear();   // drills: server-side presses from button edges
            foreach(var cp in counterPresses){
                if(cp.Item1!=i)continue;
                bool cex;int slot=dataHost.SimHost.ResolveClientCast(i,cp.Item2,dataHost.HostWorld,out cex);
                // Instant casts (CastTime == 0, e.g. Croak FrogLeapRecast) use the cast frame's aim so a same-tick cursor
                // release cannot overwrite them. Windup casts (CastTime > 0) leave AimDir=(0,0) and Cursor=null so MatchSim
                // tracks the player's live aim through the windup and fires at the release-tick aim (retail: 96.1% Projectile,
                // 91.6% TravelBuff, 100% PBAoE).
                var pAim=aimDir;var pCursor=cursor;var fr=cp.Item4;
                if(!selfCast && fr!=null && fr.Aim.LengthSquared()>.001f && !float.IsNaN(fr.AimLength)){pAim=fr.Aim;pCursor=dataHost.SimHost.Position(i)+fr.Aim.Normalized*fr.AimLength;}
                if(slot>0){
                    if(!counted){si.Presses.Clear();counted=true;usesCounter[i]=true;}
                    dataHost.SimHost.NoteCounterPress(i,tick);
                    bool inst=dataHost.SimHost.IsInstantCast(i,slot,cex);
                    si.Presses.Add(new DataHost.Sim.CastPress{Slot=slot,Ex=cex,AimDir=inst?pAim:default(MathCore.Vector2),Cursor=inst||selfCast?pCursor:null});
                    if(inst && fr!=null && !selfCast){si.Aim=pAim;si.AimLength=fr.AimLength;}
                    if(dataHost.SimHost.DrillMode)dataHost.Log("{\"event\":\"counter-press\",\"tick\":"+tick+",\"seat\":"+i+",\"slot\":"+slot+",\"aim\":["+pAim.X.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+","+pAim.Y.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+"],\"len\":"+(fr==null?"null":fr.AimLength.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture))+",\"tickLen\":"+s.AimLength.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+"}");
                    // Retail lockstep: the release makes AbilityCastCount equal to that cast's client counter (v410 owner
                    // recordings: AbilityCastCount == LastClientCastCounter whenever idle; echo on start, count on release).
                    dataHost.SimHost.AlignCastCount(i,cp.Item3-1);}
                else unresolvedCounter++;
            }
            // Retail order inside a client command: cast intake, then that command's movement (MatchSim.SeatInput.PressCommandIndex).
            if(counted && pressIdx>=0 && Environment.GetEnvironmentVariable("DATAHOST_PRESS_ORDER")!="move-first")si.PressCommandIndex=pressIdx;
            if(!counted && usesCounter[i])si.Presses.Clear();   // the client predicts every cast (counter); edges or held buttons would add casts it never predicted
            if(dataHost.SimHost.DrillMode && (si.Presses.Count>0 || pressed!=0))
                dataHost.Log("{\"event\":\"press\",\"tick\":"+tick+",\"seat\":"+i+",\"flags\":"+pressed+",\"held\":"+held+",\"counted\":"+(counted?"true":"false")+",\"presses\":\""+string.Join(" ",si.Presses.Select(x=>x.Slot+(x.Ex?"x":"")))+"\"}");
            result[i]=si;
        }
        if(simScript || (botSeats!=null && botSeats.Any(b=>b)))SimScript(result);
        return result;
    }

    // DATAHOST_SIM_SCRIPT=1: host-side scripted seats (bring-up driver; the stock observers only script legacy kits).
    // DATAHOST_BOT_SEATS=1,2,...: runs the same host-side AI only for the listed 0-based bot seats so solo/partial matches work.
    // Each living champion walks to the nearest living enemy and, once within 6 units, presses its slots in turn
    // (M1, M2, Space, Q, E, R, F, with EX on every fourth press), aiming at the target; client movement is replaced.
    readonly bool simScript=Environment.GetEnvironmentVariable("DATAHOST_SIM_SCRIPT")=="1";
    int[] scriptStep;
    static readonly int[] ScriptSlots={1,2,1,3,4,1,5,2,6,7};
    void SimScript(Dictionary<int,DataHost.Sim.SeatInput> result)
    {
        var phase=room.Match.Phase;
        if(phase!=ArenaMatchPhase.Fighting && phase!=ArenaMatchPhase.SuddenDeath)return;
        var sim=dataHost.SimHost.Sim;
        if(scriptStep==null)scriptStep=new int[n];
        foreach(var c in sim.Champions){
            if(!simScript && (botSeats==null || c.Seat>=botSeats.Length || !botSeats[c.Seat]))continue;
            if(c.Dead)continue;
            DataHost.Sim.SimChampion target=null;float best=float.MaxValue;
            foreach(var o in sim.Champions){if(o.Team==c.Team || o.Dead)continue;var d=o.Position-c.Position;float l=d.LengthSquared();if(l<best){best=l;target=o;}}
            if(target==null)continue;
            var si=new DataHost.Sim.SeatInput();
            var dir=target.Position-c.Position;float dist=(float)Math.Sqrt(dir.LengthSquared());
            var aim=dist>1e-3f?new MathCore.Vector2(dir.X/dist,dir.Y/dist):new MathCore.Vector2(1,0);
            si.Aim=aim;si.AimLength=Math.Min(dist,10);
            if(dist>4.5f)si.Move=aim;
            if(dist<7f && tick%15==c.Seat*3){
                int k=scriptStep[c.Seat]++;
                si.Presses.Add(new DataHost.Sim.CastPress{Slot=ScriptSlots[k%ScriptSlots.Length],Ex=k%4==3,AimDir=aim,Cursor=target.Position});
            }
            result[c.Seat]=si;
        }
    }

    // Real-time world clock (sim mode, feel.md item 6): ms = first stamp + elapsed wall time, monotonic (>= previous + 1).
    // Objects, buffs and projectiles age by world ms, so a host stall no longer slows them in wall time.
    System.Diagnostics.Stopwatch simClock;int simClockBase,simClockLast=int.MinValue,simTick0;
    partial void DataClock(int tick,ref int ms)
    {
        DataRosterSwap();
        if(dataHost!=null && dataHost.SimHost!=null)dataHost.SimHost.TickBegin(tick);
        var tc=Environment.GetEnvironmentVariable("DATAHOST_TICK_CLOCK");
        if(dataHost==null || dataHost.SimHost==null || tc=="1")return;
        // DATAHOST_TICK_CLOCK=34: fixed 34 ms per tick (the offline drill clock), so durations line up with DrillRunner.
        if(tc=="34"){if(simClockLast==int.MinValue){simClockBase=ms;simTick0=tick;}ms=simClockBase+(tick-simTick0)*34;simClockLast=ms;return;}
        if(simClock==null){simClock=System.Diagnostics.Stopwatch.StartNew();simClockBase=ms;}
        int real=simClockBase+(int)simClock.ElapsedMilliseconds;
        ms=Math.Max(real,simClockLast+1);simClockLast=ms;
    }

    static void ReadMs(byte[] packet,out int ms)
    {
        // [65][uint16 bits] hasWorld:1 tick:17 ms:22 (LSB-first)
        long bits=0;for(int i=0;i<6 && 3+i<packet.Length;i++)bits|=(long)packet[3+i]<<(8*i);
        ms=(int)((bits>>18)&((1<<22)-1));
    }

    // Projectile spawn fields (combat/ArenaStockFrames.cs ArenaWriteProjectile, spawn branch).
    HostMirror.ShotState DataHostShot(NativeTrainingFrames.ArenaProjectile cast)
    {
        if(cast.TargetsOnly || cast.Redirect)return null;                       // updates: legacy entries
        if(cast.Pierced!=null){dataHost.SkipShot();return null;}               // Targets list encoding not mirrored yet
        int type=cast.ProjectileType!=0?cast.ProjectileType:cast.Barrage?NativeTrainingFrames.BarrageProjectile:cast.DireThorns?NativeTrainingFrames.ThornProjectile:NativeTrainingFrames.StockBloodAxe;
        int ability=cast.AbilityType!=0?cast.AbilityType:cast.Barrage?NativeTrainingFrames.BarrageAbility:cast.DireThorns?NativeTrainingFrames.ThornVolleyAbility:NativeTrainingFrames.StockBloodAbility;
        var m=dataHost;
        var p=new HostMirror.ShotState{Index=(int)cast.Object.Index,Generation=cast.Object.Generation,TypeId=type};
        p.Add("Range",m.Q(type,"Range",(int)Math.Round(cast.Range*10)));
        p.Add("StartPosition",m.Q2(type,"StartPosition",30000+(int)Math.Round(cast.Start.X*100),30000+(int)Math.Round(cast.Start.Y*100)));
        p.Add("Direction",m.Q2(type,"Direction",(int)Math.Round((Math.Max(-1f,Math.Min(1f,cast.Heading.X))+1)*100),(int)Math.Round((Math.Max(-1f,Math.Min(1f,cast.Heading.Y))+1)*100)));
        p.Add("OriginalOwner",HostMirror.Id(cast.Owner));
        p.Add("Team",m.Q(type,"Team",cast.Team));
        p.Add("ServerCreateTime",m.Q(type,"ServerCreateTime",(int)Math.Round(cast.ServerSeconds*100)));
        p.Add("Owner",HostMirror.Id(cast.Owner));
        p.Add("AbilityType",m.TypeOfWire(wire[ability]));
        if(type==1093610073){
            p.Lists.Add(new KeyValuePair<string,Gameplay.GameValue[]>("Targets",new Gameplay.GameValue[0]));
            p.Lists.Add(new KeyValuePair<string,Gameplay.GameValue[]>("TargetsChilled",new Gameplay.GameValue[0]));
        }
        if(type==NativeTrainingFrames.StockBloodAxe)p.Add("RageOnCast",m.Q(type,"RageOnCast",cast.Charges));
        return p;
    }

    HostMirror.HeroState DataHostHero(int seat,bool init)
    {
        var hero=heroes[seat];var v=vitals[seat];int type=RealType(seat);var m=dataHost;
        var h=new HostMirror.HeroState{Seat=seat,Index=hero.Entity,Generation=hero.Generation,TypeId=type,Wire=hero.WireType,Position=hero.Position};
        // Ashka is the only hero sent as owner state (Local=1) to its own seat.
        if(type==(int)ArenaChampion.Ashka)h.Owner=seat;
        if(init){
            h.Add("Team",m.Q(type,"Team",hero.Team));
            h.Add("Health",m.Q(type,"Health",(int)((v.Health+100)*10)));          // init spawn truncates (legacy)
            if(v.RecoveryCeiling.HasValue)h.Add("MaxRecoveryHealth",m.Q(type,"MaxRecoveryHealth",(int)Math.Round(v.RecoveryCeiling.Value*10)));
            h.Add("AbilityStateSystem",HostMirror.Id(300+3*seat,1));
            h.Add("ItemSystem",HostMirror.Id(301+3*seat,1));
            h.Add("BattleriteStateSystem",HostMirror.Id(302+3*seat,1));
            // ControlledBy (recipient-relative user slot) is projected per recipient in HostMirror.Project.
            return h;
        }
        h.Add("Health",m.Q(type,"Health",(int)Math.Round((v.Health+100)*10)));
        h.Add("Energy",m.Q(type,"Energy",v.Energy));
        var life=v.Life;
        if(life!=null){
            h.Add("IsDead",HostMirror.B(life.Dead));
            h.Add("TimeOfDeath",HostMirror.F(life.Seconds));
            h.Add("DeathForceStrength",m.Q(type,"DeathForceStrength",(int)Math.Round(life.Force*100)));
            h.Add("DeathOriginPosition",m.Q2(type,"DeathOriginPosition",(int)Math.Round((life.Origin.X+1000)*10),(int)Math.Round((life.Origin.Y+1000)*10)));
            h.Add("DeathOwner",HostMirror.Id(life.Killer));
            h.Add("DeathOriginType",m.TypeOfWire(life.OriginWire));
        }
        if(v.RecoveryCeiling.HasValue)h.Add("MaxRecoveryHealth",m.Q(type,"MaxRecoveryHealth",(int)Math.Round(v.RecoveryCeiling.Value*10)));
        if(v.Shield.HasValue)h.Add("Shield",m.Q(type,"Shield",(int)Math.Round(v.Shield.Value*10)));
        if(v.MovementControlled.HasValue)h.Add("IsMovementControlled",HostMirror.B(v.MovementControlled.Value));
        if(v.MovementImpaired.HasValue)h.Add("IsMovementImpaired",HostMirror.B(v.MovementImpaired.Value));
        if(v.Travelling.HasValue || v.SearingFlight.HasValue)h.Add("IsTravelling",HostMirror.B(v.Travelling??v.SearingFlight.Value));
        if(v.OtherSide.HasValue || v.SearingFlight.HasValue){
            bool phased=v.SearingFlight==true || v.OtherSide==true;
            h.Add("IsImmaterial",HostMirror.B(phased));h.Add("IsUnHitable",HostMirror.B(phased));
        }
        if(v.MovementSpeed.HasValue)h.Add("MovementSpeed",m.Q(type,"MovementSpeed",(int)Math.Round(v.MovementSpeed.Value*100)));
        if(v.VisionRange.HasValue)h.Add("VisionRange",m.Q(type,"VisionRange",(int)Math.Round(v.VisionRange.Value*10)));
        if(v.Channel.HasValue){
            h.Add("ChannelObject",HostMirror.Id(v.Channel.Value));
            h.Add("ChannelPercent",m.Q(type,"ChannelPercent",(int)Math.Round(Math.Min(1,v.ChannelPercent)*100)));
        }
        if(v.Charges.HasValue)h.Add("Rage",m.Q(type,"Rage",v.Charges.Value));
        if(v.CommandTime.HasValue)h.Add("LastCommandTime",HostMirror.F(v.CommandTime.Value));
        if(v.Aim.HasValue){
            var a=v.Aim.Value;
            h.Add("AimDirectionOffset",m.Q2(type,"AimDirectionOffset",(int)Math.Round((Math.Max(-1f,Math.Min(1f,a.X))+1)*100),(int)Math.Round((Math.Max(-1f,Math.Min(1f,a.Y))+1)*100)));
        }
        var c=v.Cast;
        if(c!=null){
            bool active=c.Index>=0,windup=active && !c.Post,post=active && c.Post;
            int elapsed=(int)Math.Round(Math.Max(0,Math.Min(10,c.Elapsed))*100);
            h.Add("CastingAbilityIndex",m.Q(type,"CastingAbilityIndex",c.Index+1));
            h.Add("CastingAbilityType",m.TypeOfWire(active?c.AbilityWire:0));
            h.Add("IsCasting",HostMirror.B(active));
            h.Add("CastingAbilityIsCasting",HostMirror.B(windup));
            h.Add("IsPostCasting",HostMirror.B(post));
            h.Add("CastingAbilityIsPostCasting",HostMirror.B(post));
            h.Add("CastingAbilityCastTime",m.Q(type,"CastingAbilityCastTime",windup?elapsed:0));
            h.Add("CastingAbilityPostCastTime",m.Q(type,"CastingAbilityPostCastTime",post?elapsed:0));
            if(h.Owner==seat && c.ClientCastCounter.HasValue)h.Add("LastClientCastCounter",m.Q(type,"LastClientCastCounter",c.ClientCastCounter.Value));
            if(c.CastCount.HasValue)h.Add("AbilityCastCount",m.Q(type,"AbilityCastCount",c.CastCount.Value));
        }
        return h;
    }
}
