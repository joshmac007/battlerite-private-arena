using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using Gameplay.GameObjects;
using Lidgren.Network;
using MathCore;

// Private UDP host. Game time starts once all invited seats have joined.
internal sealed partial class MixedArenaHost
{
    const int Bakko=1422481252,Illaoi=1937802518;
    const string Map="37bc7bd5353c26b4e93cb844b3c67c12";
    readonly int n;
    readonly int[][] equippedRites;
    bool RagingRam(int seat){return Array.IndexOf(equippedRites[seat],StockBakkoRules.RagingRamRite)>=0;}
    readonly NetServer net;
    readonly List<NetConnection> peers=new List<NetConnection>();
    readonly bool[] botSeats;
    readonly string[] reservedIps;
    bool matchStarted;
    readonly PrivateArenaOpening.Packet[] opening;
    readonly bool generatedOpening;
    readonly NativeTrainingInput[] input;
    readonly int[] sequence,types,teams,ownerPrimary,ownerThornPrimary;
    readonly bool[] ownerRiposte;
    readonly bool[] ready,owned;
    readonly Vector2[] spawns,aim;
    readonly bool[] alternate;
    readonly int[] castBegin,castCount,lastSwing;
    readonly GameObjectId[] ids;
    readonly NativeTrainingFrames.ArenaActor[] heroes;
    readonly NativeTrainingFrames.ArenaVitals[] vitals;
    readonly Dictionary<int,int> wire;
    readonly NativeArenaSchemas schemas;
    readonly ArenaOwnerKits ownerKits;
    readonly Dictionary<int,int>[] previousDeadlines;
    readonly int[] previousPotionCharges;
    readonly StockBakkoRules rules;
    readonly StockThornRules thornRules;
    readonly StockAshkaRules ashkaRules;
    readonly TeamArenaWorld.UlricRules ulricRules;
    readonly TeamArenaWorld.MirrorRules mirrorRules;
    readonly TeamArenaWorld.SwordRules swordRules;
    readonly TeamArenaWorld.PotionRules potionRules;
    readonly TeamArenaWorld.FrostBoltRules frostRules;
    readonly TeamArenaWorld.ElectricRules electricRules;
    readonly TeamArenaWorld.SoulRules soulRules;
    readonly TeamArenaWorld.SunriseRules sunriseRules;
    readonly float[] baseVision;
    readonly string maps;
    readonly Queue<VesperCue> cues=new Queue<VesperCue>();
    readonly List<NativeTrainingFrames.ArenaSwing> swings=new List<NativeTrainingFrames.ArenaSwing>();
    readonly Dictionary<int,NativeTrainingFrames.ArenaSwing> bySeat=new Dictionary<int,NativeTrainingFrames.ArenaSwing>();
    readonly Dictionary<int,List<GameObjectId>> expires=new Dictionary<int,List<GameObjectId>>();
    readonly Dictionary<GameObjectId,int> expiryTick=new Dictionary<GameObjectId,int>();
    readonly Dictionary<TeamArenaWorld.DeadTrail,GameObjectId> deadLineObjects=new Dictionary<TeamArenaWorld.DeadTrail,GameObjectId>();
    readonly Dictionary<int,GameObjectId> thornStatus=new Dictionary<int,GameObjectId>();
    readonly List<NativeTrainingFrames.ArenaProjectile> launched=new List<NativeTrainingFrames.ArenaProjectile>();
    readonly Dictionary<int,NativeTrainingFrames.ArenaProjectile> flying=new Dictionary<int,NativeTrainingFrames.ArenaProjectile>();
    readonly List<NativeTrainingFrames.ArenaProjectileStop> stopped=new List<NativeTrainingFrames.ArenaProjectileStop>();
    readonly List<NativeTrainingFrames.ArenaProjectileStop> nextStops=new List<NativeTrainingFrames.ArenaProjectileStop>();
    int serial,tick=300,initialMs,roundFirst=-1,roundEnd=-1;
    TeamArenaWorld room;
    ArenaHudProjection hud;

    MixedArenaHost(string[] args)
    {
        DataArgs(args);
        n=int.Parse(args[3]);if(n!=2 && n!=4 && n!=6) throw new ArgumentException("Expected two, four or six seats.");
        generatedOpening=args[2]=="--local-opening";
        string data=Path.Combine(args[0],"Battlerite");
        maps=Path.Combine(data,"Maps");
        string registry=Path.Combine(data,"NetworkStructure.bin");
        wire=NativeTrainingFrames.ArenaWireTypes(registry);
        ownerKits=ArenaOwnerKits.Load(args[1],wire);
        previousPotionCharges=Enumerable.Repeat(-1,n).ToArray();
        previousDeadlines=Enumerable.Range(0,n).Select(i=>new Dictionary<int,int>()).ToArray();
        rules=StockBakkoRules.Load(args[1]);
        schemas=NativeArenaSchemas.Load(registry,new[]{StockBakkoRules.RuneSpawner,rules.RuneType,Bakko,Illaoi,(int)ArenaChampion.Ashka,46,1054338869,1468608445,1196096488,645237674,417957450,408290768,1749434834,29,30,1653942488,340051398,1913660326,26,39,StockThornRules.Champion,78542358,1936423581,1326854118,2103673506,1283697503,1652247682,707127349,1437508189,692164397,1428281328,458408128,1525394220,447911521,1347852319,NativeTrainingFrames.StockWarAxe,
            NativeTrainingFrames.StockWarAxeSecond,NativeTrainingFrames.StockBloodAxe,NativeTrainingFrames.ThornChannel,
            NativeTrainingFrames.ThornProjectile,NativeTrainingFrames.ThornBarbs,NativeTrainingFrames.BarrageChannel,NativeTrainingFrames.BarrageProjectile,rules.GuardObject,rules.DashObject,rules.StunObject,
            rules.CarryObject,rules.RagingObject,rules.DizzyingSnare,rules.SlamObject,rules.SlamPushObject,rules.SlamSlowObject,rules.SlamStunObject,
            rules.ShoutObject,rules.ShoutShield,rules.Leap.Object,rules.Stomp.Object,rules.LeapPush,rules.StompIncapacitate,rules.ChargeObject,84456417,988562417,1198274961,833934912,37,1599299060,801468163,1718959440,256798756,400055458,555071340,TeamArenaWorld.OtherSideEntry,34,1979824997,1627967686,37,
            (int)ArenaChampion.Alysia,205791846,1093610073,366582494,588792919,716903160,2025831158,1641118681,(int)ArenaChampion.Lucie,815068150,1559217305,23556941,658871020,1708536024,450504391,(int)ArenaChampion.Freya,859341576,1688825829,1541276971,162111521,1010504468,879400155,1714635524,1287632814,930103120,1990146786,988283489,1241403055,1365266133,1092904491,(int)ArenaChampion.Raigon,946779441,441688232,1956698054,2103673506,34,511296024,975022037,1211004004,2046833332,2019991535,839715930,1270733915,1776987221,37028856,2096162807,149552258,2102786788,(int)ArenaChampion.Poloma,574221259,1178645011,941011687,1112644163,871644270,218763730,618024029,54921853,602658307,(int)ArenaChampion.Zander,54369833,234661287,1648421667,1247743968,1790910122,1254354767,1719313351,840760244,624923570,1782236708,465423928,1154414637,1610903509,100153,524050210,1344667619,342726782,1736058159,1115567793,1988960424,629318720,780270201,1542592337,(int)ArenaChampion.Sirius,614983830,1381280837,818600880,1576996439,222924065,876099280,(int)ArenaChampion.Ulric,1313325511,584792349,1333700447,1286767198,1712573697,290039574,7318554,1883293537,1558748051,2134445770}.Concat(NativeTrainingFrames.ThornEffects).Distinct().ToArray());
        var config=new NetPeerConfiguration("ProjectH"){LocalAddress=IPAddress.Parse(args[4]),Port=int.Parse(args[5]),
            MaximumConnections=n,AcceptIncomingConnections=true};
        config.EnableMessageType(NetIncomingMessageType.ConnectionApproval);
        net=new NetServer(config);
        botSeats=new bool[n];
        for(int i=0;i<n;i++)peers.Add(null);
        var botEnv=Environment.GetEnvironmentVariable("DATAHOST_BOT_SEATS");
        if(!string.IsNullOrWhiteSpace(botEnv)){
            foreach(var part in botEnv.Split(',')){
                int idx;
                if(int.TryParse(part.Trim(),out idx) && idx>=0 && idx<n) botSeats[idx]=true;
            }
        }
        var ipEnv=Environment.GetEnvironmentVariable("DATAHOST_SEAT_IPS");
        if(!string.IsNullOrWhiteSpace(ipEnv)){
            var parts=ipEnv.Split(',');
            reservedIps=new string[n];
            for(int i=0;i<n;i++) reservedIps[i]=i<parts.Length?parts[i].Trim():"*";
        }
        heroes=new NativeTrainingFrames.ArenaActor[n];vitals=new NativeTrainingFrames.ArenaVitals[n];
        input=new NativeTrainingInput[n];ready=new bool[n];owned=new bool[n];sequence=new int[n];
        for(int i=0;i<n;i++) if(botSeats[i]){ready[i]=true;owned[i]=true;}
        alternate=new bool[n];castBegin=new int[n];castCount=new int[n];lastSwing=new int[n];
        types=new int[n];teams=new int[n];ownerPrimary=new int[n];spawns=new Vector2[n];ids=new GameObjectId[n];aim=new Vector2[n];
        var selected=args.Length>=7?args[6].Split(','):null;
        if(selected!=null && selected.Length!=n)
            throw new ArgumentException("Choose one champion per seat.");
        equippedRites=new int[n][];
        ownerRiposte=new bool[n];ownerThornPrimary=new int[n];
        for(int i=0;i<n;i++) {
            var selection=(selected==null?(i==0?"Illaoi":"Bakko"):selected[i]).Split('+');
            if(!Enum.IsDefined(typeof(ArenaChampion),selection[0]))throw new ArgumentException("Unknown Arena champion: "+selection[0]);
            if(i!=0 && selection[0]=="Illaoi")throw new ArgumentException("The custom Illaoi client presentation uses the first seat.");
            types[i]=(int)(ArenaChampion)Enum.Parse(typeof(ArenaChampion),selection[0]);teams[i]=1+i%2;
            var rites=new List<int>();
            foreach(string name in selection.Skip(1)){
                int rite=name=="Snowstorm"?TeamArenaWorld.Snowstorm:name=="ArcticCloak"?TeamArenaWorld.ArcticCloak:name=="CrystallineLattice"?TeamArenaWorld.CrystallineLattice:name=="FigureSkating"?TeamArenaWorld.FigureSkating:name=="ArcticBlast"?TeamArenaWorld.ArcticBlast:
                    name=="BranchOut"?StockThornRules.BranchOut:name=="NoEscape"?TeamArenaWorld.NoEscape:name=="Lurker"?TeamArenaWorld.Lurker:name=="Subterranean"?TeamArenaWorld.Subterranean:name=="Acupuncture"?TeamArenaWorld.Acupuncture:name=="Whiplash"?StockThornRules.WhiplashRite:name=="StranglingGrasp"?StockThornRules.StranglingGrasp:name=="CreepingRoots"?StockThornRules.CreepingRoots:name=="SinisterSap"?StockThornRules.SinisterSap:name=="Potency"?TeamArenaWorld.Potency:name=="WeakeningToxic"?TeamArenaWorld.WeakeningToxic:name=="VampiricToxic"?TeamArenaWorld.VampiricToxic:name=="Alacrity"?TeamArenaWorld.Alacrity:name=="SiegeBarrier"?TeamArenaWorld.SiegeBarrier:name=="BlastShield"?TeamArenaWorld.BlastShield:name=="CompanionPotion"?TeamArenaWorld.CompanionPotion:name=="Stimulant"?TeamArenaWorld.Stimulant:name=="ElectricConduction"?TeamArenaWorld.ElectricConduction:name=="LightningRod"?TeamArenaWorld.LightningRod:name=="HammerTime"?TeamArenaWorld.HammerTime:name=="Thunderbolt"?TeamArenaWorld.Thunderbolt:name=="PositiveCharge"?TeamArenaWorld.PositiveCharge:name=="Riposte"?TeamArenaWorld.RiposteRite:name=="Invigorate"?TeamArenaWorld.Invigorate:name=="Duelist"?TeamArenaWorld.Duelist:name=="BindingLight"?TeamArenaWorld.BindingLight:name=="HeadlongRush"?TeamArenaWorld.HeadlongRush:name=="RoyalDescent"?TeamArenaWorld.RoyalDescent:name=="OverflowingPower"?TeamArenaWorld.OverflowingPower:name=="SarosSlash"?TeamArenaWorld.SarosSlash:name=="DebilitatingSlash"?TeamArenaWorld.DebilitatingSlash:name=="Showdown"?TeamArenaWorld.ShowdownRite:name=="GhostlyStrike"?TeamArenaWorld.GhostlyStrikeRite:name=="SpiritWalker"?TeamArenaWorld.SpiritWalkerRite:name=="ArcaneShenanigans"?TeamArenaWorld.ArcaneShenanigans:name=="StackedDeck"?TeamArenaWorld.StackedDeckRite:name=="Penitence"?TeamArenaWorld.InterveneRules.PenitenceRite:name=="EnchantedWeapon"?TeamArenaWorld.HammerKit.EnchantedWeapon:name=="Heat"?StockAshkaRules.HeatRite:name=="Wildfire"?StockAshkaRules.WildfireRite:name=="MoltenCore"?StockAshkaRules.MoltenCoreRite:name=="Blaze"?StockAshkaRules.BlazeRite:name=="FireWard"?StockAshkaRules.FireWardRite:name=="ParasiticStems"?StockThornRules.ParasiticStemsRite:name=="DizzyingDash"?StockBakkoRules.DizzyingDashRite:name=="RagingRam"?StockBakkoRules.RagingRamRite:name=="MammothStomp"?StockBakkoRules.MammothStompRite:0;
                if(!TeamArenaWorld.SupportsRite((ArenaChampion)types[i],rite) || rites.Contains(rite))throw new ArgumentException("Invalid battlerite in "+selection[0]+" loadout.");
                rites.Add(rite);
            }
            equippedRites[i]=rites.ToArray();
            int id=i==0?200:208+2*i;
            ids[i]=new GameObjectId((uint)id,1);
            spawns[i]=new Vector2((teams[i]==1?-1:1)*(i/2==2?21.5f:19.25f),i/2==0?-1.5f:i/2==1?1.5f:0);
            heroes[i]=new NativeTrainingFrames.ArenaActor{Entity=id,Generation=1,WireType=wire[types[i]],Team=teams[i],Position=spawns[i]};
            if(types[i]!=Illaoi)heroes[i].EquippedRiteWires=rites.Select(idValue=>wire[idValue]).ToArray();
            vitals[i]=new NativeTrainingFrames.ArenaVitals{Type=types[i]};
            input[i]=new NativeTrainingInput();aim[i]=new Vector2(i%2==0?1:-1,0);
        }
        if(types.Contains((int)ArenaChampion.Ashka))ashkaRules=StockAshkaRules.Load(args[1]);
        if(types.Contains((int)ArenaChampion.Alysia))frostRules=TeamArenaWorld.FrostBoltRules.Load(args[1]);
        if(types.Contains((int)ArenaChampion.Lucie))potionRules=TeamArenaWorld.PotionRules.Load(args[1]);
        if(types.Contains((int)ArenaChampion.Freya))electricRules=TeamArenaWorld.ElectricRules.Load(args[1]);
        if(types.Contains((int)ArenaChampion.Raigon))swordRules=TeamArenaWorld.SwordRules.Load(args[1]);
        if(types.Contains((int)ArenaChampion.Poloma))soulRules=TeamArenaWorld.SoulRules.Load(args[1]);
        if(types.Contains((int)ArenaChampion.Zander))mirrorRules=TeamArenaWorld.MirrorRules.Load(args[1]);
        if(types.Contains((int)ArenaChampion.Sirius))sunriseRules=TeamArenaWorld.SunriseRules.Load(args[1]);
        if(types.Contains((int)ArenaChampion.Ulric)){
            ulricRules=TeamArenaWorld.UlricRules.Load(args[1]);
            baseVision=types.Select(type=>{
                var row=schemas[type];
                return (float)(Gameplay.GameValue)NativeArenaSchemas.Field(row.Descriptors[row.Slot("VisionRange")],"Gameplay.GameValue","#a");
            }).ToArray();
        }
        if(types.Contains(StockThornRules.Champion))thornRules=StockThornRules.Load(args[1]);
        DataSeats(args[0],registry);
        opening=generatedOpening?NativeTrainingFrames.GenerateArenaOpening(registry,Map,wire,types):PrivateArenaOpening.Read(args[2]);
        NativeTrainingFrames.TryReadTick(opening[opening.Length-1].Data,out tick,out initialMs);
    }
    // Data-driven World hook (dataserver/Host/DataHostHook.cs, built only by dataserver/build_data_host.ps1).
    partial void DataEnvelope(int recipient,bool init,ref byte[] data);
    partial void DataInput(int seat,NetIncomingMessage message);
    partial void DataClock(int tick,ref int ms);
    // Sim-mode roster from retail data (DataHostHook): seats outside the ArenaChampion enum (erased in the default build).
    partial void DataArgs(string[] args);
    partial void DataSeats(string game,string registry);
    // Sim-mode snapshot delivery (DataHostHook): per-recipient world envelope channel; send=false drops the envelope
    // (acked-baseline snapshots resend what a dropped envelope carried). Erased in the default build (ReliableOrdered).
    partial void DataSend(int recipient,bool init,ref NetDeliveryMethod method,ref bool send);
    NetOutgoingMessage Wrap(byte[] bytes,int bits)
    {
        var m=net.CreateMessage(4+bytes.Length);m.Write(bits);m.Write(bytes);return m;
    }
    void Broadcast(byte[] bytes,int bits)
    {
        foreach(var c in peers) if(c!=null) net.SendMessage(Wrap(bytes,bits),c,NetDeliveryMethod.ReliableOrdered);
    }
    void SyncInput(int seat)
    {
        if(peers[seat]==null) return;
        var sample=input[seat];
        var sync=new VesperCue{Kind=VesperCue.Action.InputSync,Actor=heroes[seat].Entity,Tick=tick,
            Heading=sample.LastSequence&65535,DurationTicks=sample.LastSequence>>16,
            X=sample.Ticket&65535,Y=sample.Ticket>>16};
        int bits;byte[] data=NativeTrainingFrames.Presentation(sync,out bits);
        net.SendMessage(Wrap(data,bits),peers[seat],NetDeliveryMethod.ReliableOrdered);
    }
    int AssignSeat(string remoteIp)
    {
        if(reservedIps!=null){
            for(int i=0;i<n;i++){
                if(!botSeats[i] && peers[i]==null && string.Equals(reservedIps[i],remoteIp,StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }
        for(int i=0;i<n;i++){
            if(!botSeats[i] && peers[i]==null && (reservedIps==null || string.IsNullOrEmpty(reservedIps[i]) || reservedIps[i]=="*"))
                return i;
        }
        return -1;
    }
    bool AllSeatsConnected()
    {
        for(int i=0;i<n;i++) if(!botSeats[i] && (peers[i]==null || peers[i].Status!=NetConnectionStatus.Connected)) return false;
        return true;
    }
    void ReadNetwork()
    {
        NetIncomingMessage msg;
        while((msg=net.ReadMessage())!=null) try {
            var c=msg.SenderConnection;int seat=peers.IndexOf(c);
            if(msg.MessageType==NetIncomingMessageType.ConnectionApproval) {
                string remoteIp=c.RemoteEndpoint!=null && c.RemoteEndpoint.Address!=null?c.RemoteEndpoint.Address.ToString():"";
                int assigned=seat<0?AssignSeat(remoteIp):-1;
                if(assigned>=0) {
                    peers[assigned]=c;c.Approve(Wrap(opening[0].Data,opening[0].Bits));
                    Console.WriteLine("Seat {0}/{1} joined ({2})",assigned+1,n,remoteIp);
                } else c.Deny("Private arena full");
            }
            if(msg.MessageType==NetIncomingMessageType.StatusChanged && seat>=0 && c.Status==NetConnectionStatus.Disconnected) {
                if(!matchStarted) { peers[seat]=null; Console.WriteLine("Seat {0}/{1} left before start",seat+1,n); continue; }
                throw new IOException("A private player disconnected: seat "+(seat+1));
            }
            if(msg.MessageType!=NetIncomingMessageType.Data || seat<0) continue;
            var sample=input[seat];
            DataInput(seat,msg);
            try {
                bool controls=sample.Read(msg);
                if(generatedOpening && seat==0 && room!=null && !owned[seat] && tick%90==0)
                    Console.WriteLine("Waiting for controls at {0}: world={1}, actor={2}, sample={3}, decoded={4}, id={5}",tick,sample.WorldAck,sample.ActorAck,sample.SampleAck,controls,sample.Actor);
                if(generatedOpening && sample.WorldAck>=294)ready[seat]=true;
                if(!controls)continue;
            }
            catch(InvalidDataException){continue;}
            catch(EndOfStreamException){continue;}
            if(sample.Ack>=294) ready[seat]=true;
            if(room==null || !sample.Actor.Equals(ids[seat])) continue;
            if(!owned[seat]) {owned[seat]=true;Console.WriteLine("Client {0} controls {1} (type {2}, team {3})",seat,ids[seat],types[seat],teams[seat]);}
            if(types[seat]==Illaoi && sample.Ticket==0){
                sample.Ticket=(Guid.NewGuid().GetHashCode()&int.MaxValue)|1;SyncInput(seat);
            }
            if(room.Submit(seat,++sequence[seat],sample)) {
                if(sample.Direction.LengthSquared()>.001f) aim[seat]=sample.Direction.Normalized;
                if(sample.Pressed!=0) Console.WriteLine("Input tick={0} seat={1} pressed={2}",tick,seat,sample.Pressed);
            }
            if(sample.UsesIntent){
                int ack=sample.LastSequence;
                sample.DispatchEdges(seat,heroes[seat].Entity,tick,edge=>{
                    edge.Movement=sample.Movement;room.Submit(seat,++sequence[seat],edge);
                });
                if(ack!=sample.LastSequence) SyncInput(seat);
            }
        } finally {net.Recycle(msg);}
    }
    void StartRoom()
    {
        room=new TeamArenaWorld(teams,ids,spawns,maps,Map,new Vector2(.0414238f,.03016353f),rules,
            rules.MaxHealth,rules.SpellRadius,tick,types.Select(t=>(ArenaChampion)t).ToArray(),thornRules,equippedRites,ashkaRules,ulricRules,sunriseRules,mirrorRules,soulRules,swordRules,electricRules,potionRules,frostRules);
        if(potionRules!=null){
            var flights=new Dictionary<TeamArenaWorld.PotionFlight,GameObjectId>();
            room.PotionThrown+=shot=>{
                var id=NextEffect();flights.Add(shot,id);
                swings.Add(new NativeTrainingFrames.ArenaGroundArea{Object=id,Type=shot.Clarity?potionRules.Clarity.Throw:potionRules.Throw,Ability=shot.Clarity?potionRules.Clarity.Ability:potionRules.Ability,
                    Owner=ids[shot.Source],Team=teams[shot.Source],Origin=shot.Origin,Endpoint=shot.Endpoint,
                    Duration=shot.Lifetime,FlightTime=!shot.Clarity,ServerSeconds=ServerSeconds});
                ExpireAfter(id,(int)Math.Ceiling(shot.Lifetime*30)+5);
            };
            room.ClarityDispelled+=(shot,type,target,barbOwner)=>{
                GameObjectId status;
                if(barbOwner>=0){
                    int key=barbOwner*16+target+1;
                    if(!thornStatus.TryGetValue(key,out status))return;
                    thornStatus.Remove(key);
                }else{
                    long key=StatusKey(type,target);
                    if(!defensiveEffects.TryGetValue(key,out status))return;
                    defensiveEffects.Remove(key);
                }
                int expiry;
                if(!expiryTick.TryGetValue(status,out expiry))return;
                naturalExpiries.Remove(status);
                if(swings.RemoveAll(s=>s.Object==status)>0){
                    expires[expiry].Remove(status);expiryTick.Remove(status);return;
                }
                dispels[status]=new NativeTrainingFrames.Dispel{Source=flights[shot],Level=potionRules.Clarity.Level,
                    Mode=teams[target]==teams[shot.Source]?1:2};
                ExpireAfter(status,0);
            };
            room.PotionLanded+=shot=>{ExpireAfter(flights[shot],0);flights.Remove(shot);};
            room.BarrierEnded+=(target,reason)=>{
                GameObjectId id;
                if(!defensiveEffects.TryGetValue(StatusKey(potionRules.Barrier.Buff,target),out id))return;
                EndStatus(potionRules.Barrier.Buff,target);
                if(reason!=0 && expiryTick.ContainsKey(id))naturalExpiries[id]=reason;
            };
            room.PotionExpired+=(type,target)=>{
                GameObjectId id;
                if(!defensiveEffects.TryGetValue(StatusKey(type,target),out id))return;
                EndStatus(type,target);if(expiryTick.ContainsKey(id))naturalExpiries[id]=-1711836732;
            };
        }
        if(thornRules!=null)BindClutches();
        if(frostRules!=null){
            BindChill();
            BindFlashFreeze();
            room.PrismEnded+=(target,reason)=>{
                GameObjectId id;
                if(!defensiveEffects.TryGetValue(StatusKey(frostRules.Prism.Buff,target),out id))return;
                EndStatus(frostRules.Prism.Buff,target);
                if(reason!=0 && expiryTick.ContainsKey(id))naturalExpiries[id]=reason;
            };
        }
        if(frostRules!=null || thornRules!=null || mirrorRules!=null || soulRules!=null || electricRules!=null || potionRules!=null)BindBolts();
        room.RootStatusEnded+=(target,type,reason)=>{
            long key=StatusKey(type,target);GameObjectId id;
            if(!defensiveEffects.TryGetValue(key,out id))return;
            EndStatus(type,target);
            if(reason!=0 && expiryTick.ContainsKey(id))naturalExpiries[id]=reason;
        };
        BindRune();if(swordRules!=null){BindHeavenly();BindRetribution();BindParry();}
        if(soulRules!=null){BindPixie();BindGuide();}
        if(mirrorRules!=null){BindMirror();BindGrand();BindPortal();}
        if(ulricRules!=null)BindRadiantWaves();
        var roster=Enumerable.Range(1,2).Select(team=>heroes.Where(h=>h.Team==team)
            .Select(h=>new ArenaHudId(h.Entity,h.Generation)).ToArray()).ToArray();
        hud=new ArenaHudProjection(5,1,17,1,n/2,67,roster);
        room.LeapStatus+=(owner,target,type,ability,ticks,seconds,endpoint,dir)=>
            NewStatus(owner,target,type,ability,ticks,endpoint,seconds,
                thornRules!=null && (ability==thornRules.Network.Ability || type==thornRules.Dead.Effect) || electricRules!=null && (type==electricRules.Clap.Cast.Object || type==electricRules.Spring.Cast.Object || type==electricRules.Vault.Cast.Object) || type==rules.Leap.Object || type==rules.Stomp.Object || swordRules!=null && type==swordRules.Heavenly.Leap.Object || sunriseRules!=null && type==sunriseRules.Flight || ashkaRules!=null && (type==ashkaRules.Searing.Object || type==ashkaRules.SearingFire.Object || type==ashkaRules.FistLaunch)?(Vector2?)dir:null);
        room.FistDashEnded+=(seat,contact)=>{
            var id=defensiveEffects[StatusKey(ashkaRules.Fist.Object,seat)];
            ExpireAfter(id,0);
            if(contact)fistContacts.Add(id);
        };
        room.SearingDestination+=(seat,remaining,endpoint,direction)=>{
            var leap=room.Leaps[seat];
            var skill=leap.Skill;
            var id=defensiveEffects[StatusKey(skill.Object,seat)];
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=skill.Object,Ability=skill.Ability,
                Update=true,HasEndpoint=true,Endpoint=endpoint,LeapDirection=direction,
                TravelDurationHundredths=leap.TravelDurationHundredths!=(int)Math.Round(skill.Flight*100)?(int?)leap.TravelDurationHundredths:null});
            ExpireAfter(id,remaining);
        };
        room.SunriseDestination+=(seat,remaining,seconds,endpoint,direction)=>{
            var id=defensiveEffects[StatusKey(sunriseRules.Flight,seat)];
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=sunriseRules.Flight,Ability=sunriseRules.Ability,
                Update=true,HasEndpoint=true,Endpoint=endpoint,LeapDirection=direction,TravelDurationHundredths=(int)Math.Floor(seconds*100+.00001)});
            ExpireAfter(id,remaining);
        };
        room.InterveneStopped+=(seat,remaining)=>ExpireAfter(defensiveEffects[StatusKey(ulricRules.Intervene.Dash.Object,seat)],remaining);
        room.LeapStatusEnded+=EndStatus;
        room.BindRefreshed+=(target,started,remaining)=>{
            var id=defensiveEffects[StatusKey(soulRules.Bind,target)];
            var created=swings.OfType<NativeTrainingFrames.ArenaBakkoStatus>().FirstOrDefault(s=>s.Object==id && !s.Update);
            if(created==null){
                swings.RemoveAll(s=>s.Object==id);
                swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=soulRules.Bind,Update=true,
                    TravelDurationHundredths=(int)Math.Floor((tick-started+remaining)*100.0/30+.000001)});
            }
            ExpireAfter(id,remaining);
        };
        if(thornRules!=null){
            room.DeadTrailPosition+=(trail,create)=>{
                if(create)deadLineObjects[trail]=NextEffect();
                swings.Add(new NativeTrainingFrames.DeadRootLine{Object=deadLineObjects[trail],Owner=ids[trail.Owner],Team=teams[trail.Owner],
                    Type=thornRules.Dead.Trail,Ability=thornRules.Dead.Ability,Create=create,Start=trail.Origin,Tip=trail.Tip,
                    Heading=trail.Heading,Seconds=ServerSeconds});
            };
            room.DeadTrailGone+=trail=>{
                var id=deadLineObjects[trail];deadLineObjects.Remove(trail);ExpireAfter(id,0);naturalExpiries[id]=-1711836732;
            };
            room.DeadSlowExtended+=(target,total)=>{
                GameObjectId id;if(!defensiveEffects.TryGetValue(StatusKey(thornRules.Dead.Snare,target),out id))return;
                swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=thornRules.Dead.Snare,Update=true,
                    TravelDurationHundredths=(int)Math.Floor(total*100+.00001)});
                ExpireAfter(id,(int)Math.Ceiling(thornRules.Dead.SlowTime*30));
            };
            room.DeadImpact+=(trail,target,asset,position)=>{
                var id=NextEffect();
                bool blocked=asset==thornRules.Dead.BlockAsset;
                swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Owner=ids[trail.Owner],Target=target<0?room.Orb.NetworkId:ids[target],Type=84456417,
                    EffectCode=Array.IndexOf(schemas[84456417].EffectAssets,asset),ImpactHeading=trail.Heading,TrailImpact=true,
                    ImpactPosition=blocked?(Vector2?)position:null,ServerSeconds=ServerSeconds});
                ExpireAfter(id,2);
            };
            int impact=Array.IndexOf(schemas[84456417].EffectAssets,thornRules.Husk.ImpactAsset);
            if(impact<0)throw new InvalidDataException("Barbed Husk impact asset is missing");
            room.BurrowShortened+=(seat,seconds)=>{
                var id=defensiveEffects[StatusKey(thornRules.Burrow.Effect,seat)];
                swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=thornRules.Burrow.Effect,Update=true,
                    TravelDurationHundredths=(int)Math.Floor(seconds*100+.00001)});
            };
            room.BurrowDispelled+=(seat,type)=>{
                long key=StatusKey(type,seat);GameObjectId status;
                if(!defensiveEffects.TryGetValue(key,out status))return;
                defensiveEffects.Remove(key);naturalExpiries.Remove(status);
                if(!expiryTick.ContainsKey(status))return;
                dispels[status]=new NativeTrainingFrames.Dispel{Source=defensiveEffects[StatusKey(thornRules.Burrow.Effect,seat)],Level=4,Mode=0};
                ExpireAfter(status,0);
            };
            room.BurrowEnded+=(seat,reason)=>{
                var key=StatusKey(thornRules.Burrow.Effect,seat);GameObjectId id;
                if(!defensiveEffects.TryGetValue(key,out id))return;
                EndStatus(thornRules.Burrow.Effect,seat);
                if(reason!=0 && expiryTick.ContainsKey(id))naturalExpiries[id]=reason;
            };
            room.HuskImpact+=(source,target)=>{
                var id=NextEffect();
                swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=84456417,Owner=ids[source],Target=ids[target],
                    EffectCode=impact,TargetOnlyImpact=true,ServerSeconds=ServerSeconds});
                ExpireAfter(id,1);
            };
            room.HuskEnded+=(target,reason)=>{
                GameObjectId id;
                if(!defensiveEffects.TryGetValue(StatusKey(thornRules.Husk.Buff,target),out id))return;
                EndStatus(thornRules.Husk.Buff,target);
                if(reason!=0 && expiryTick.ContainsKey(id))naturalExpiries[id]=reason;
            };
        }
        room.AshkaStatus+=(source,target,type,ability,seconds,end)=>{
            long key=StatusKey(type,target);
            GameObjectId old;int expiry;
            bool replacing=defensiveEffects.TryGetValue(key,out old) && expiryTick.ContainsKey(old) &&
                (ashkaRules!=null && type==ashkaRules.Ignite || soulRules!=null && type==soulRules.Link || potionRules!=null && (type==potionRules.Buff || type==potionRules.Toxic.Debuff));
            NewStatus(source,target,type,ability,(int)Math.Ceiling(seconds*30-1e-7),end,seconds);
            var electric=room.Electric[source];
            if(electric!=null && electric.SpringBashTick==tick &&
               (type==electricRules.Shield || type==electric.Jump.Push))
                naturalExpiries[defensiveEffects[key]]=-1194366619;
            if(thornRules!=null && ability==thornRules.Whiplash.Ability && type==thornRules.Whiplash.Knockback){
                if(expiryTick.ContainsKey(old))ExpireAfter(old,0);
                naturalExpiries[defensiveEffects[key]]=-1194366619;
            }
            if(replacing){
                var replacement=defensiveEffects[key];
                if(swings.RemoveAll(s=>s.Object==old)>0){
                    if(expiryTick.TryGetValue(old,out expiry)){expires[expiry].Remove(old);expiryTick.Remove(old);}
                    foreach(var prior in statusReplacements.Where(p=>p.Value==old).Select(p=>p.Key).ToArray())statusReplacements[prior]=replacement;
                }else{ExpireAfter(old,0);statusReplacements[old]=replacement;}
            }
        };
        room.ChargeGrabbed+=(owner,target)=>{
            var id=defensiveEffects[StatusKey(rules.ChargeObject,owner)];
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=rules.ChargeObject,Update=true,Companion=ids[target]});
        };
        room.ChargeStopped+=(owner,remaining,age)=>{
            var id=defensiveEffects[StatusKey(rules.ChargeObject,owner)];
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=rules.ChargeObject,Update=true,StoppedAge=age});
            ExpireAfter(id,remaining);
        };
        room.Hit+=(owner,target,slot,amount)=>{
            NativeTrainingFrames.ArenaSwing swing;
            if(slot==StockBakkoCombat.Slot.WarAxe && bySeat.TryGetValue(owner,out swing))
                swing.Targets=swing.Targets.Concat(new[]{ids[target]}).ToArray();
            Console.WriteLine("Hit tick={0} attacker={1} target={2} slot={3} loss={4}",tick,owner,target,slot,amount);
        };
        room.ChampionCue+=cue=>{cues.Enqueue(cue);Console.WriteLine("Illaoi tick={0} event={1} flags={2}",tick,cue.Kind,cue.Flags);};
        room.Killed+=(target,source,type,origin)=>{
            if(ashkaRules!=null)EndStatus(ashkaRules.Ignite,target);
            int effect;
            if(!wire.TryGetValue(type,out effect)) effect=0;
            vitals[target].Life=NativeTrainingFrames.ArenaDeathState.Killed(
                (initialMs+(tick-300)*1000/30)/1000f,origin,source<0?new GameObjectId():ids[source],effect,0);
        };
        room.SwordReleased+=(seat,skill,victim,orb,image)=>{
            var targets=victim>=0?new[]{ids[victim]}:orb!=null?new[]{orb.NetworkId}:image!=null?new[]{image.NetworkId}:new GameObjectId[0];
            var swing=new NativeTrainingFrames.ArenaMeleeSwing{Object=NextEffect(),Type=skill.Object,Ability=skill.Ability,
                Owner=ids[seat],Team=teams[seat],ServerSeconds=ServerSeconds,Targets=targets,IncludeEmptyTargets=true};
            swings.Add(swing);ExpireAfter(swing.Object,9);
        };
        room.HammerReleased+=(seat,skill,targets)=>{
            var swing=new NativeTrainingFrames.ArenaMeleeSwing{Object=NextEffect(),Type=skill.Object,Ability=skill.Ability,
                Owner=ids[seat],Team=teams[seat],ServerSeconds=ServerSeconds,Targets=targets.Select(t=>ids[t]).ToArray(),IncludeEmptyTargets=true};
            swings.Add(swing);ExpireAfter(swing.Object,9);
        };
        var activeGrips=new Dictionary<int,GameObjectId>();
        room.GripStarted+=(source,target,grip)=>{
            var id=NextEffect();activeGrips.Add(target,id);
            swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=id,Type=thornRules.GripKnockback,Ability=room.Thorn[source].Current.Ability,
                Owner=ids[source],Target=ids[target],Team=teams[source],Duration=grip.Duration,ServerSeconds=ServerSeconds,
                HasEndpoint=true,Endpoint=grip.End,PullBlend=grip.Blend});
        };
        room.GripEnded+=(target,natural)=>{
            var id=activeGrips[target];activeGrips.Remove(target);
            if(natural)naturalExpiries[id]=-1194366619;
            ExpireAfter(id,swings.Any(s=>s.Object==id)?1:0);
        };
        room.ThornReleased+=(seat,r)=>{
            var hero=room.Thorn[seat];
            var targets=r.Targets.Select(p=>ids[p]).ToList();
            if(r.HitOrb)targets.Add(room.Orb.NetworkId);
            var claw=new NativeTrainingFrames.ArenaMeleeSwing{Object=NextEffect(),Owner=ids[seat],Team=teams[seat],
                Type=hero.Current.Effect,Ability=hero.Current.Ability,
                ServerSeconds=ServerSeconds,Targets=targets.ToArray(),
                GrippedTarget=r.GrippedOrb?room.Orb.NetworkId:r.GrippedPeer.HasValue?ids[r.GrippedPeer.Value]:(GameObjectId?)null};
            int lifetime=Math.Max(1,(int)Math.Ceiling(hero.Current.Lifetime*30));
            swings.Add(claw);ExpireAfter(claw.Object,lifetime);
            if(r.GrippedOrb && room.Orb.Health>0 || r.GrippedPeer.HasValue && room.BeingGripped(r.GrippedPeer.Value)){
                var control=NextEffect();var aim=hero.Heading;
                swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=control,Type=hero.Current.GripController,Ability=hero.Current.Ability,
                    Owner=ids[seat],Target=ids[seat],Team=teams[seat],Duration=hero.Current.Lifetime,ServerSeconds=ServerSeconds,
                    ClawTarget=claw.GrippedTarget,ClawStart=r.GrippedOrb?room.Orb.Position:room.Movement.OriginForPeer(r.GrippedPeer.Value),
                    ImpactHeading=new Vector2((float)aim.X,(float)aim.Y)});
                ExpireAfter(control,lifetime);
            }
            Console.WriteLine("Thorn tick={0} owner={1} phase={2} hits={3} grip={4}",tick,seat,r.Phase,r.Targets.Count,r.GrippedPeer);
        };
    }
    void OnCast(int seat,StockBakkoCombat.Slot slot,StockBakkoCombat.Stage stage,double value)
    {
        if(slot!=StockBakkoCombat.Slot.WarAxe) return;
        if(stage==StockBakkoCombat.Stage.Windup) {
            if(tick-lastSwing[seat]>=rules.ChainReset*30) alternate[seat]=false;
            castBegin[seat]=tick;
            vitals[seat].Cast=new NativeTrainingFrames.ArenaCastState{
                Index=alternate[seat]?1:0, AbilityWire=wire[alternate[seat]?NativeTrainingFrames.StockWarSecondAbility:NativeTrainingFrames.StockWarAbility]};
            return;
        }
        if(stage==StockBakkoCombat.Stage.Cancelled){vitals[seat].Cast=new NativeTrainingFrames.ArenaCastState();return;}
        if(stage!=StockBakkoCombat.Stage.Release) return;
        castBegin[seat]=tick;
        lastSwing[seat]=tick;
        var cast=vitals[seat].Cast;
        if(cast!=null){cast.Post=true;cast.CastCount=++castCount[seat]%2048;}
        var swing=new NativeTrainingFrames.ArenaSwing{Object=NextEffect(),Owner=ids[seat],
            Team=teams[seat],Alternate=alternate[seat]};
        alternate[seat]=!alternate[seat];
        bySeat[seat]=swing;swings.Add(swing);
        ExpireAfter(swing.Object,18);
    }
    void ExpireAfter(GameObjectId id,int ticks)
    {
        int previous;
        if(expiryTick.TryGetValue(id,out previous)) expires[previous].Remove(id);
        int at=tick+Math.Max(0,ticks);
        List<GameObjectId> batch;
        if(!expires.TryGetValue(at,out batch)) expires.Add(at,batch=new List<GameObjectId>());
        batch.Add(id);expiryTick[id]=at;
    }
    GameObjectId NextEffect()
    {
        if(activeRune.HasValue && activeRune.Value.Index==500+serial%380)serial++;
        int index=500+serial%380,gen=1+(serial/380)%255;serial++;
        return new GameObjectId((uint)index,(byte)gen);
    }
    void BindBloodAxe(int seat)
    {
        var bakko=room.Combat[seat].Combat;
        bakko.BloodLaunched=(origin,direction,charges)=>{
            var shot=new NativeTrainingFrames.ArenaProjectile{Object=NextEffect(),Owner=ids[seat],Team=teams[seat],
                Charges=charges,Range=rules.BloodRange,ServerSeconds=(initialMs+(tick-300)*1000/30)/1000.0,
                Start=new Vector2((float)origin.X,(float)origin.Y),Heading=new Vector2((float)direction.X,(float)direction.Y)};
            flying.Add(seat,shot);launched.Add(shot);
        };
        bakko.BloodStopped=(target,seconds)=>{
            var shot=flying[seat];flying.Remove(seat);
            var stop=new NativeTrainingFrames.ArenaProjectileStop{Object=shot.Object,
                Target=target.HasValue?ids[target.Value]:(GameObjectId?)null,FlightSeconds=(float)seconds};
            (launched.Contains(shot)?nextStops:stopped).Add(stop);
        };
        bakko.BloodRedirected=(guard,seconds)=>Redirect(flying[seat],guard,seconds);
    }
    void BindAshka(int seat)
    {
        var caster=room.Ashka[seat];
        caster.AreaReleased=(origin,endpoint)=>{
            var skill=ashkaRules.Flamestrike;var id=NextEffect();
            swings.Add(new NativeTrainingFrames.ArenaGroundArea{Object=id,Owner=ids[seat],Team=teams[seat],
                Type=skill.Area,Ability=skill.Ability,Duration=skill.Delay,ServerSeconds=ServerSeconds,
                Origin=new Vector2((float)origin.X,(float)origin.Y),Endpoint=new Vector2((float)endpoint.X,(float)endpoint.Y)});
            ExpireAfter(id,(int)Math.Ceiling(skill.Delay*30));
        };
        caster.WardBroken=()=>{
            GameObjectId ward;
            if(defensiveEffects.TryGetValue(StatusKey(ashkaRules.WardBuff,seat),out ward) && expiryTick.ContainsKey(ward))
                ExpireAfter(ward,swings.Any(s=>s.Object==ward)?1:0);
        };
        caster.ChannelChanged=started=>{
            if(started)NewStatus(seat,seat,caster.Storm.Channel,caster.Storm.Ability,
                (int)Math.Ceiling(caster.Storm.Duration*30),new Vector2(),caster.Storm.Duration);
            else{
                long key=StatusKey(caster.Storm.Channel,seat);GameObjectId id;
                if(defensiveEffects.TryGetValue(key,out id) && expiryTick.ContainsKey(id))ExpireAfter(id,0);
                defensiveEffects.Remove(key);
            }
        };
        var shots=new Dictionary<StockAshkaCombat.Flight,NativeTrainingFrames.ArenaProjectile>();
        caster.Launched=flight=>{
            var shot=new NativeTrainingFrames.ArenaProjectile{Object=NextEffect(),Owner=ids[seat],Team=teams[seat],
                ProjectileType=flight.Skill.Projectile,AbilityType=flight.Skill.Ability,Range=flight.Skill.Range,
                ServerSeconds=(initialMs+(tick-300)*1000/30)/1000.0,
                Start=new Vector2((float)flight.Start.X,(float)flight.Start.Y),Heading=new Vector2((float)flight.Heading.X,(float)flight.Heading.Y)};
            shots.Add(flight,shot);launched.Add(shot);
            ExpireAfter(shot.Object,(int)Math.Ceiling(flight.Skill.Range/flight.Skill.Speed*30)+4);
        };
        caster.Redirected=(flight,guard,seconds)=>Redirect(shots[flight],guard,seconds);
        caster.Stopped=(flight,target,seconds)=>{
            var shot=shots[flight];shots.Remove(flight);
            int at;
            if(expiryTick.TryGetValue(shot.Object,out at)){expires[at].Remove(shot.Object);expiryTick.Remove(shot.Object);}
            var removal=new NativeTrainingFrames.ArenaProjectileStop{Object=shot.Object,
                Target=target.HasValue?ids[target.Value]:(GameObjectId?)null,FlightSeconds=(tick-flight.StartTick)/30f,
                TargetOnly=target.HasValue && flight.Skill==ashkaRules.Blaze};
            if(flight.WallPoint.HasValue && flight.WallNormal.HasValue){
                removal.WallContact=new Vector2((float)flight.WallPoint.Value.X,(float)flight.WallPoint.Value.Y);
                removal.WallNormal=new Vector2((float)flight.WallNormal.Value.X,(float)flight.WallNormal.Value.Y);
            }
            (launched.Contains(shot)?nextStops:stopped).Add(removal);
        };
    }
    void BindThorn(int seat)
    {
        var thorn=room.Thorn[seat];
        var active=new Dictionary<int,NativeTrainingFrames.ArenaProjectile>();
        thorn.Launched=flight=>{
            var shot=new NativeTrainingFrames.ArenaProjectile{Object=NextEffect(),Owner=ids[seat],Team=teams[seat],
                DireThorns=true,Barrage=flight.Skill==thornRules.Barrage,Range=flight.Skill.Range,ServerSeconds=(initialMs+(tick-300)*1000/30)/1000.0,
                Start=new Vector2((float)flight.Start.X,(float)flight.Start.Y),Heading=new Vector2((float)flight.Heading.X,(float)flight.Heading.Y)};
            active.Add(flight.Id,shot);launched.Add(shot);
            ExpireAfter(shot.Object,Math.Max(2,(int)Math.Ceiling(flight.Skill.Range/flight.Skill.Speed*30)+3));
        };
        thorn.Stopped=(localId,target,seconds)=>{
            var shot=active[localId];active.Remove(localId);
            int at;
            if(expiryTick.TryGetValue(shot.Object,out at)){expires[at].Remove(shot.Object);expiryTick.Remove(shot.Object);}
            var stop=new NativeTrainingFrames.ArenaProjectileStop{Object=shot.Object,Target=target.HasValue?ids[target.Value]:(GameObjectId?)null,FlightSeconds=(float)seconds};
            (launched.Contains(shot)?nextStops:stopped).Add(stop);
        };
        thorn.DireRedirected=(localId,guard,seconds)=>Redirect(active[localId],guard,seconds);
        thorn.ChannelStarted=t=>SetThornStatus(seat,-1,thorn.CurrentVolley.Duration,thorn.CurrentVolley);
        thorn.ChannelStopped=t=>{
            GameObjectId channel;
            if(thornStatus.TryGetValue(seat*16,out channel) && expiryTick.ContainsKey(channel)) ExpireAfter(channel,0);
            thornStatus.Remove(seat*16);
        };
        thorn.BarbsApplied=(source,target,skill)=>SetThornStatus(source,target,thornRules.BarbDuration,skill);
    }
    void SetThornStatus(int seat,int enemy,double duration,StockThornRules.Attack skill)
    {
        int key=seat*16+enemy+1;
        GameObjectId old;
        var id=NextEffect();
        if(thornStatus.TryGetValue(key,out old) && expiryTick.ContainsKey(old)){
            ExpireAfter(old,swings.Any(s=>s.Object==old)?1:0);
            if(enemy>=0){naturalExpiries.Remove(old);statusReplacements[old]=id;}
        }
        thornStatus[key]=id;
        if(enemy>=0)naturalExpiries[id]=-1711836732;
        swings.Add(new NativeTrainingFrames.ArenaThornStatus{Object=id,Owner=ids[seat],Team=teams[seat],Debuff=enemy>=0,Barrage=skill==thornRules.Barrage,SourceAbility=skill.Ability,
            Target=ids[enemy<0?seat:enemy],Duration=duration,ServerSeconds=(initialMs+(tick-300)*1000/30)/1000.0});
        ExpireAfter(id,(int)Math.Ceiling(duration*30));
    }
    void Step(int millis)
    {
        bool init=room==null;
        if(init) StartRoom();
        int previousRound=room.Match.Round;
        var before=room.Match.Phase;
        bySeat.Clear();swings.Clear();launched.Clear();statusReplacements.Clear();fistContacts.Clear();stopped.Clear();stopped.AddRange(nextStops);nextStops.Clear();
        room.Advance(tick);
        if(room.Match.Round!=previousRound) {
            room.Combat.Cue+=OnCast;
            BindTeamShields();
            if(previousRound>0) foreach(var v in vitals) v.Life=NativeTrainingFrames.ArenaDeathState.Living;
            for(int i=0;i<n;i++) {
                if(types[i]==Illaoi)continue;
                if(types[i]==Bakko){BindBloodAxe(i);BindDefenseStatus(i);}
                else if(room.Thorn[i]!=null) BindThorn(i);
                else if(room.Ashka[i]!=null)BindAshka(i);
                else if(room.RadiantShields[i]!=null)BindRadiantShield(i);
                vitals[i].Cast=new NativeTrainingFrames.ArenaCastState();alternate[i]=false;castCount[i]=0;
            }
        }
        if(init || before!=room.Match.Phase)
            Console.WriteLine("Arena tick={0} phase={1} round={2} score={3}-{4}",tick,room.Match.Phase,room.Match.Round,room.Match.Team1Score,room.Match.Team2Score);
        if(room.Match.Phase==ArenaMatchPhase.Finished && roundEnd<0) roundEnd=tick;
        var phases=hud.Advance(room.Match,millis);
        var removed=new List<GameObjectId>();
        if(room.Match.Phase==ArenaMatchPhase.RoundEnding && before!=room.Match.Phase) {
            foreach(var shot in flying.Values) {
                if(launched.Contains(shot)) ExpireAfter(shot.Object,1);
                else removed.Add(shot.Object);
            }
            flying.Clear();
        }
        List<GameObjectId> due;
        if(expires.TryGetValue(tick,out due)){removed.AddRange(due);foreach(var id in due)expiryTick.Remove(id);expires.Remove(tick);}
        for(int i=0;i<n;i++) {
            heroes[i].Position=room.Movement.OriginForPeer(i);
            var v=vitals[i];v.Travelling=null;v.Health=room.Vitals.SnapshotHealth(i);var bakko=room.Combat[i].Combat;
            v.RecoveryCeiling=room.Vitals.RecoveryForPeer(i);
            v.Shield=room.FrozenShield(i)+room.PrismShield(i)+room.HuskShield(i)+room.EntangleShield(i)+room.BarrierShield(i)+(room.Electric[i]==null?0:room.Electric[i].Shield)+room.PortalShield(i)+room.WarShout.Remaining(i)+(room.Ashka[i]==null?0:room.Ashka[i].WardRemaining(tick));
            if(baseVision!=null)v.VisionRange=baseVision[i]*room.RadiantVisionFraction(i,tick);
            if(v.Cast!=null && v.Cast.Index>=0) {
                v.Cast.Elapsed=(tick-castBegin[i])/30.0;
                if(v.Health<=0 || (v.Cast.Post && v.Cast.Elapsed+1e-6>=rules.WarPost))
                    v.Cast=new NativeTrainingFrames.ArenaCastState();
            }
            if(soulRules!=null || frostRules!=null || room.HasFreyaSlowHistory(i) || room.HasDeadSlowHistory(i))v.MovementSpeed=room.Movement.BaseSpeedForPeer(i);
            if(room.Ashka[i]!=null){
                var caster=room.Ashka[i];bool post=caster.Post(tick);
                if(caster.Storm.Mobile)
                    v.MovementSpeed=ashkaRules.MoveSpeed*(caster.Channeling?caster.Storm.ChannelMoveScale:1);
                GameObjectId channel;
                v.Channel=caster.Channeling && defensiveEffects.TryGetValue(StatusKey(caster.Storm.Channel,i),out channel)?channel:new GameObjectId();
                v.ChannelPercent=caster.Channeling?(tick-caster.ReleaseTick)/(30*caster.Storm.Duration):0;
                v.Cast=caster.Winding || post?new NativeTrainingFrames.ArenaCastState{
                    Index=ownerKits.AbilityIndex(types[i],caster.Skill.Ability),AbilityWire=wire[caster.Skill.Ability],
                    Post=post,CastCount=caster.CastCount,ClientCastCounter=caster.ClientCastCounter,Elapsed=post?(tick-caster.ReleaseTick)/30.0:caster.CastElapsed(tick)}:new NativeTrainingFrames.ArenaCastState{CastCount=caster.CastCount,ClientCastCounter=caster.ClientCastCounter};
            }
            if(room.Thorn[i]!=null) {
                var thorn=room.Thorn[i];
                v.Cast=thorn.Active(tick)?new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],thorn.Current.Ability),
                    AbilityWire=wire[thorn.Current.Ability],Post=thorn.Post(tick),CastCount=thorn.CastCount,
                    Elapsed=thorn.Winding && (thorn.Current==thornRules.Dead || thorn.Current==thornRules.Network || thorn.Current==thornRules.Roots || thorn.Current==thornRules.Clutch || thorn.Current==thornRules.Whiplash)?thorn.AimedElapsed(tick/30.0):(tick-(thorn.Post(tick)?thorn.ReleaseTick:thorn.StartTick))/30.0}:new NativeTrainingFrames.ArenaCastState();
            }
            v.Energy=room.Vitals.SnapshotEnergy(i);v.Charges=types[i]==Bakko?bakko.Charges:(int?)null;
            var defense=room.Defense[i];
            var leap=room.Leaps[i];
            var charge=room.Charges[i];
            if(charge.Winding){
                v.Cast=new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(Bakko,rules.ChargeAbility,RagingRam(i)),
                    AbilityWire=wire[rules.ChargeAbility],Elapsed=(tick-charge.Start)/30.0};
            }else if(leap.Winding || leap.Skill!=null && leap.Locked(tick) && tick-leap.Release<leap.Skill.Recovery*30){
                v.Cast=new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],leap.Skill.Ability,RagingRam(i)),
                    AbilityWire=wire[leap.Skill.Ability],Post=!leap.Winding,Elapsed=(tick-(leap.Winding?leap.Start:leap.Release))/30.0};
                if(room.Ashka[i]!=null){
                    v.Cast.CastCount=room.Ashka[i].CastCount;
                    v.Cast.ClientCastCounter=room.Ashka[i].ClientCastCounter;
                    if(leap.Winding && leap.Skill==ashkaRules.Fist)v.Cast.Elapsed=(tick-leap.Start+1)*.05;
                }
            }else if(defense!=null && (defense.Winding || defense.PresentPost(tick))) {
                v.Cast=new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(Bakko,defense.Ability,RagingRam(i)),
                    AbilityWire=wire[defense.Ability],
                    Post=!defense.Winding,Elapsed=(tick-(defense.Winding?defense.StartTick:defense.ReleaseTick))/30.0};
            } else if(v.Cast!=null && (v.Cast.AbilityWire==wire[rules.ChargeAbility] || v.Cast.AbilityWire==wire[rules.Leap.Ability] || v.Cast.AbilityWire==wire[rules.Stomp.Ability] || v.Cast.AbilityWire==wire[rules.GuardAbility] || v.Cast.AbilityWire==wire[rules.DashAbility] || v.Cast.AbilityWire==wire[rules.RagingAbility] || v.Cast.AbilityWire==wire[rules.SlamAbility]))
                v.Cast=new NativeTrainingFrames.ArenaCastState();
            v.Aim=aim[i];v.CommandTime=room.Movement.CommandTimeForPeer(i);
            if(room.RadiantShields[i]!=null){
                var shield=room.RadiantShields[i];
                GameObjectId channel;
                v.Channel=shield.Active && defensiveEffects.TryGetValue(StatusKey(ulricRules.Buff,i),out channel)?channel:new GameObjectId();
                v.ChannelPercent=shield.Active?Math.Min(1,(tick-shield.CastStart-ulricRules.CastTicks)/(double)ulricRules.DurationTicks):0;
                if(!leap.Winding && !(leap.Skill!=null && leap.Locked(tick) && tick-leap.Release<leap.Skill.Recovery*30))v.Cast=shield.Winding?new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],ulricRules.Ability),
                    AbilityWire=wire[ulricRules.Ability],Elapsed=(tick-shield.CastStart)/30.0}:new NativeTrainingFrames.ArenaCastState();
                var hammer=room.Hammers[i];v.Charges=tick>=hammer.ChargedAt?1:0;
                if(hammer.Winding || hammer.InRecovery(tick)){
                    v.Cast=new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],hammer.Skill.Ability),
                        AbilityWire=wire[hammer.Skill.Ability],CastCount=hammer.CastCount,Post=!hammer.Winding,
                        Elapsed=hammer.Winding?(tick-hammer.Start+1)*hammer.Skill.Cast/(hammer.Release-hammer.Start+1):(tick-hammer.Release)/30.0};
                }
            }
            if(room.Frost[i]!=null){
                var c=room.Frost[i];bool post=c.Recovering;
                v.Aim=c.Aim;
                v.Cast=c.Winding || post?new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],c.Ability),
                    AbilityWire=wire[c.Ability],CastCount=c.Count,Post=post,Elapsed=c.DisplayElapsed}:new NativeTrainingFrames.ArenaCastState{CastCount=c.Count};
            }
            if(room.Potions[i]!=null){
                var c=room.Potions[i];bool post=c.Count>0 && c.LastClock+.000001<c.PostEnd;
                v.Cast=c.Winding || post?new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],c.LastAbility),
                    AbilityWire=wire[c.LastAbility],CastCount=c.Count,Post=!c.Winding,Elapsed=c.Elapsed(c.LastClock)}:
                    new NativeTrainingFrames.ArenaCastState{CastCount=c.Count};
            }
            if(room.Electric[i]!=null){
                var c=room.Electric[i];GameObjectId channel;
                // The travel object carries the caster's changing facing until landing.
                GameObjectId clap;
                if(tick<c.ClapLand && defensiveEffects.TryGetValue(StatusKey(electricRules.Clap.Cast.Object,i),out clap) &&
                   !swings.Any(effect=>effect.Object==clap) && input[i].Direction.LengthSquared()>.001f){
                    swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=clap,Type=electricRules.Clap.Cast.Object,
                        Update=true,LeapDirection=aim[i]});
                }
                v.Channel=c.Active && defensiveEffects.TryGetValue(StatusKey(electricRules.Guard,i),out channel)?channel:new GameObjectId();
                v.ChannelPercent=c.Active?Math.Min(1,(tick-c.Release)/(30*electricRules.GuardTime)):0;
                bool post=c.CastCount>0 && tick>=c.Release && tick<c.Release+(int)Math.Ceiling(electricRules.Post*30);
                v.Cast=c.Winding || post?new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],electricRules.Ability),AbilityWire=wire[electricRules.Ability],CastCount=room.Swords[i].Count,Post=post,Elapsed=(tick-(post?c.Release:c.Start))/30.0}:new NativeTrainingFrames.ArenaCastState{CastCount=room.Swords[i].Count};
            }
            if(room.Swords[i]!=null && (room.Electric[i]==null || room.Swords[i].Winding || room.Swords[i].HasReleased && room.Swords[i].PriorStep+.000001<room.Swords[i].PostUntil)){
                var sword=room.Swords[i];v.Charges=sword.Rage;
                v.Cast=sword.Winding || sword.HasReleased && sword.PriorStep+.000001<sword.PostUntil?new NativeTrainingFrames.ArenaCastState{
                    Index=ownerKits.AbilityIndex(types[i],sword.Skill.Ability),AbilityWire=wire[sword.Skill.Ability],
                    CastCount=sword.Count,Post=!sword.Winding,Elapsed=sword.Elapsed(sword.PriorStep)}:new NativeTrainingFrames.ArenaCastState();
            }
            if(room.Sunrise[i]!=null){
                var counter=room.Sunrise[i];GameObjectId channel;
                v.Channel=counter.Active && defensiveEffects.TryGetValue(StatusKey(sunriseRules.Trance,i),out channel)?channel:new GameObjectId();
                v.ChannelPercent=counter.Active?Math.Min(1,(tick-counter.Release)/(30*sunriseRules.Duration)):0;
                if(counter.Winding)v.Cast=new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],sunriseRules.Ability),
                    AbilityWire=wire[sunriseRules.Ability],Elapsed=(tick-counter.Start)/30.0};
                v.Charges=counter.Charged?1:0;
                v.Travelling=leap.Flying || counter.AwaitingHeal;
            }
            if(room.Souls[i]!=null){
                var c=room.Souls[i];double clock=tick/30.0;
                bool pixie=c.Active==TeamArenaWorld.SoulCast.Spell.Pixie,realm=c.Active==TeamArenaWorld.SoulCast.Spell.OtherSide;
                bool guide=c.Active==TeamArenaWorld.SoulCast.Spell.Guide,recast=c.Active==TeamArenaWorld.SoulCast.Spell.GuideRecast;
                int ability=guide?soulRules.Guide.Ability:recast?soulRules.Guide.Recast:realm?soulRules.Realm.Ability:pixie?soulRules.Pixie.Ability:soulRules.Ability;
                if(c.Winding || clock<c.PostUntil)v.Cast=new NativeTrainingFrames.ArenaCastState{
                    Index=ownerKits.AbilityIndex(types[i],ability),AbilityWire=wire[ability],CastCount=c.Count,
                    Post=!c.Winding,Elapsed=c.Winding?clock-c.Started:clock-c.PostUntil+(guide?soulRules.Guide.Post:recast?soulRules.Guide.RecastPost:realm?soulRules.Realm.Post:pixie?soulRules.Pixie.Post:soulRules.Post)};
                else v.Cast=new NativeTrainingFrames.ArenaCastState();
            }
            if(room.Mirrors[i]!=null){
                var c=room.Mirrors[i];
                v.Travelling=c.Flying;
                v.Cast=c.Winding?new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],mirrorRules.Ability),AbilityWire=wire[mirrorRules.Ability],Elapsed=(tick-c.Start)/30.0}:new NativeTrainingFrames.ArenaCastState();
                if(c.Portal.Winding || c.Portal.PostUntil>tick/30.0){
                    var p=c.Portal;
                    v.Cast=new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],mirrorRules.Portal.Ability),
                        AbilityWire=wire[mirrorRules.Portal.Ability],CastCount=c.CardCount,Post=!p.Winding,
                        Elapsed=p.Winding?tick/30.0-p.Started:tick/30.0-p.Released};
                }else if(c.Prestige.Winding || c.Prestige.PostUntil>c.LastStepAt){
                    var r=mirrorRules.Prestige;var p=c.Prestige;
                    v.Cast=new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],r.Ability),AbilityWire=wire[r.Ability],
                        CastCount=c.CardCount,Post=!p.Winding,Elapsed=p.Winding?c.LastStepAt-p.Started:r.Post-(p.PostUntil-c.LastStepAt)};
                }else if(c.CardWinding || !c.Winding && !c.Flying && c.CardPostUntil>tick/30.0){
                    int ability=c.GrandCast?mirrorRules.Grand.Ability:mirrorRules.Cards.Ability;
                    v.Cast=new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],ability),AbilityWire=wire[ability],
                        CastCount=c.CardCount,Post=!c.CardWinding,Elapsed=c.CardWinding?c.LastStepAt-c.CardStartedAt:Math.Max(0,(c.GrandCast?mirrorRules.Grand.Post:mirrorRules.Cards.Post)-(c.CardPostUntil-c.LastStepAt))};
                }
            }
            if(soulRules!=null){v.OtherSide=room.OnOtherSide(i);v.MovementSpeed*=room.RealmSpeed(i);}
            v.SearingFlight=room.Mirrors[i]!=null || room.Ashka[i]!=null || room.Hammers[i]!=null || room.Sunrise[i]!=null?(bool?)leap.Flying:room.Souls[i]!=null?(bool?)room.GuideTravelling(i):null;
            if(room.Swords[i]!=null && room.Swords[i].Heavenly!=null){
                var sword=room.Swords[i];var h=sword.Heavenly;v.SearingFlight=leap.Flying;v.Travelling=leap.Flying || h.Recovering || sword.Retribution.Moving;
                if(sword.Parry.Aim.Length>.9)v.Aim=new Vector2((float)sword.Parry.Aim.X,(float)sword.Parry.Aim.Y);
                var retr=sword.Retribution;GameObjectId channel;
                v.Channel=retr.Channeling && defensiveEffects.TryGetValue(StatusKey(swordRules.Retribution.Channel,i),out channel)?channel:new GameObjectId();
                v.ChannelPercent=retr.Channeling?Math.Min(1,(sword.PriorStep-retr.ChannelStart)/swordRules.Retribution.Duration):0;
                if(sword.Parry.Active && defensiveEffects.TryGetValue(StatusKey(swordRules.Parry.Cast.Object,i),out channel)){v.Channel=channel;v.ChannelPercent=Math.Min(1,(sword.PriorStep-sword.Parry.Started)/swordRules.Parry.Duration);}
                if(retr.Channeling && Math.Abs(sword.PriorStep-retr.ChannelStart-1.0/30)<.00001)
                    swings.Add(new NativeTrainingFrames.ArenaBakkoStatus{Object=defensiveEffects[StatusKey(swordRules.Retribution.Channel,i)],Type=swordRules.Retribution.Channel,Update=true,ChannelForceComplete=true});
                if(leap.Winding || (leap.Flying && sword.PriorStep-h.Released<swordRules.Heavenly.Leap.Recovery))v.Cast=new NativeTrainingFrames.ArenaCastState{Index=ownerKits.AbilityIndex(types[i],swordRules.Heavenly.Leap.Ability),AbilityWire=wire[swordRules.Heavenly.Leap.Ability],CastCount=sword.Count,Post=!leap.Winding,Elapsed=sword.PriorStep-(leap.Winding?h.Started:h.Released)};
            }
            if(room.Electric[i]!=null){v.SearingFlight=leap.Flying || tick<room.Electric[i].ClapLand;v.Travelling=leap.Flying || tick<room.Electric[i].ClapEnd;v.MovementSpeed=room.Movement.BaseSpeedForPeer(i)*room.SpringSpeed(i);}
            if(room.Thorn[i]!=null){v.SearingFlight=room.Underground(i);v.Travelling=false;v.MovementSpeed=room.Movement.BaseSpeedForPeer(i)*room.BurrowSpeed(i);}
            if(room.InDeadRoots(i)){v.SearingFlight=true;v.Travelling=true;}
            if(room.InRootNetwork(i)){v.SearingFlight=room.NetworkPhased(i);v.Travelling=true;}
            if(room.HasFreyaSlowHistory(i) || room.DeadSlow(i)>0 || room.HadChill(i))
                v.MovementSpeed=(v.MovementSpeed??room.Movement.BaseSpeedForPeer(i))*(1-Math.Max(room.ChillSlow(i),Math.Max(room.FreyaSlow(i),room.DeadSlow(i))));
            if(room.HadPrismHaste(i))v.MovementSpeed=(v.MovementSpeed??room.Movement.BaseSpeedForPeer(i))+room.Movement.BaseSpeedForPeer(i)*room.PrismHaste(i);
            if(room.ChillSlow(i)>0 || room.HadPrismHaste(i))v.MovementSpeed=Math.Floor(v.MovementSpeed.Value*100+.000001)/100;
            if(room.InPortal(i)){v.SearingFlight=true;v.Travelling=true;}
            else if(mirrorRules!=null && !v.SearingFlight.HasValue){v.SearingFlight=false;v.Travelling=false;}
            if(thornRules!=null){
                bool forced=room.ForcedChampionMovement(i);
                v.Travelling=forced || (v.Travelling??v.SearingFlight??false);
                v.MovementControlled=forced;
            }
            if(thornRules!=null || frostRules!=null)v.MovementImpaired=room.MovementImpaired(i,tick);
        }
        for(int i=0;i<n;i++) {
            var data=NativeTrainingFrames.BattleFrame(tick,millis,heroes,types,vitals,schemas,wire,phases,swings,removed,launched,stopped,i,init,OwnerAbilities(i,millis,init),statusReplacements,generatedOpening,fistContacts,naturalExpiries,destroyedOrbs,dispels);
            DataEnvelope(i,init,ref data);
            var method=NetDeliveryMethod.ReliableOrdered;bool send=true;
            DataSend(i,init,ref method,ref send);
            if(send && peers[i]!=null)net.SendMessage(Wrap(data,data.Length*8),peers[i],method);
        }
        foreach(var id in removed)naturalExpiries.Remove(id);
        destroyedOrbs.Clear();dispels.Clear();
        foreach(var v in vitals) v.Life=null;
        while(cues.Count>0) {int bits;var bytes=NativeTrainingFrames.Presentation(cues.Dequeue(),out bits);Broadcast(bytes,bits);}
    }
    ArenaHudEntry OwnerAbilities(int seat,int milliseconds,bool initialize)
    {
        int type=types[seat],child=300+3*seat;
        if(type==Illaoi)return null;
        if(initialize){
            int? claw=null;
            if(room.Thorn[seat]!=null){
                claw=room.Thorn[seat].SelectedPrimary(tick).Ability;
                ownerThornPrimary[seat]=ownerKits.AbilityIndex(type,claw.Value);
            }
            return ownerKits.Initializer(type,child,heroes[seat].Entity,heroes[seat].Generation,RagingRam(seat),
                type==(int)ArenaChampion.Ashka?room.Ashka[seat].Storm.Ability:(int?)null,claw);
        }
        int? primary=null,parryIndex=null,potionCharges=null,spaceIndex=null;int changedSlot=0;
        var touched=new Dictionary<int,double>();
        Action<int,int> observe=(ability,readyTick)=>{
            int old;previousDeadlines[seat].TryGetValue(ability,out old);
            if(old==readyTick)return;
            previousDeadlines[seat][ability]=readyTick;
            touched[ability]=readyTick==0?0:milliseconds/1000.0+(readyTick-tick)/30.0;
        };
        if(type==Bakko){
            double blood=room.Combat[seat].Combat.BloodReady;
            observe(rules.BloodAbility,blood<=0?0:tick-room.Combat.Tick+(int)Math.Round(blood*30));
            observe(rules.GuardAbility,room.Defense[seat].GuardReadyTick);
            observe(rules.Leap.Ability,room.Leaps[seat].Ready);
            observe(rules.ChargeAbility,room.Charges[seat].Ready);
            observe(room.Defense[seat].DashAbility,room.Defense[seat].DashReadyTick);
            observe(rules.ShoutAbility,room.WarShout.ReadyTick(seat));
        } else if(room.Frost[seat]!=null){
            var c=room.Frost[seat];
            observe(frostRules.First,c.ReadyTick);observe(frostRules.Lance,c.LanceReadyTick);
            observe(frostRules.Prism.Ability,c.PrismReadyTick);
            observe(frostRules.Flash.Ability,c.FlashReadyTick);
            int next=ownerKits.AbilityIndex(type,c.Selected(frostRules));
            if(next!=ownerPrimary[seat]){ownerPrimary[seat]=next;primary=next;}
        } else if(room.Potions[seat]!=null){
            var c=room.Potions[seat];
            observe(potionRules.Clarity.Ability,c.ClarityReady);observe(potionRules.Toxic.Ability,c.ToxicReady);observe(potionRules.Ability,c.Recharge);observe(potionRules.Barrier.Ability,c.BarrierReady);
            if(c.Charges!=previousPotionCharges[seat]){previousPotionCharges[seat]=c.Charges;potionCharges=c.Charges;}
        } else if(room.Ashka[seat]!=null){
            var ashka=room.Ashka[seat];
            observe(ashkaRules.Chain[0].Ability,ashka.ReadyTick);
            observe(ashkaRules.PureChain[0].Ability,ashka.PureReadyTick);
            observe(ashkaRules.Blaze.Ability,ashka.BlazeReadyTick);
            observe(ashka.Storm.Ability,ashka.StormReady);
            observe(ashkaRules.Flamestrike.Ability,ashka.StrikeReady);
            observe(ashkaRules.Fist.Ability,room.Leaps[seat].FistReady);
            observe(ashkaRules.Searing.Ability,room.Leaps[seat].Ready);
            int next=ownerKits.AbilityIndex(type,ashka.SelectedPrimary(tick).Ability);
            if(next!=ownerPrimary[seat]){ownerPrimary[seat]=next;primary=next;}
        }
        else if(room.Thorn[seat]!=null){observe(thornRules.Dire.Ability,room.Thorn[seat].VolleyReadyTick);observe(thornRules.Roots.Ability,room.Thorn[seat].RootReady);observe(thornRules.Clutch.Ability,room.Thorn[seat].ClutchReady);
            observe(thornRules.Burrow.Ability,room.BurrowReady(seat));
            observe(thornRules.Network.Ability,room.BurrowReady(seat));
            observe(thornRules.Dead.Ability,room.Thorn[seat].DeadReady);
            observe(thornRules.Husk.Ability,room.Thorn[seat].HuskReady);observe(thornRules.Whiplash.Ability,room.Thorn[seat].WhiplashReady);
            int next=ownerKits.AbilityIndex(type,room.WhiplashWindow(seat)?thornRules.Whiplash.Ability:thornRules.Clutch.Ability);
            if(next!=ownerPrimary[seat]){ownerPrimary[seat]=next;parryIndex=next;}
            int claw=ownerKits.AbilityIndex(type,room.Thorn[seat].SelectedPrimary(tick).Ability);
            if(claw!=ownerThornPrimary[seat]){ownerThornPrimary[seat]=claw;primary=claw;}
            bool underground=room.Underground(seat);
            if(underground!=ownerRiposte[seat]){
                ownerRiposte[seat]=underground;
                spaceIndex=ownerKits.AbilityIndex(type,underground?thornRules.Burrow.Ascend.Ability:thornRules.Burrow.Ability);
            }
        }
        else if(room.Souls[seat]!=null){observe(soulRules.Ability,room.Souls[seat].Ready);observe(soulRules.Pixie.Ability,room.Souls[seat].PixieReady);observe(soulRules.Realm.Ability,room.Souls[seat].RealmReady);
            var guide=room.Souls[seat].Guide;observe(soulRules.Guide.Ability,guide.Ready);
            int next=ownerKits.AbilityIndex(type,guide.Available(tick)?soulRules.Guide.Recast:soulRules.Guide.Ability);
            if(next!=ownerPrimary[seat]){ownerPrimary[seat]=next;primary=next;changedSlot=2;}
        }
        else if(room.Mirrors[seat]!=null){observe(mirrorRules.Portal.Ability,room.Mirrors[seat].Portal.Ready);observe(mirrorRules.Ability,room.Mirrors[seat].Ready);observe(mirrorRules.Cards.Ability,room.Mirrors[seat].CardReady);observe(mirrorRules.Grand.Ability,room.Mirrors[seat].GrandReady);observe(mirrorRules.Prestige.Ability,room.Mirrors[seat].Prestige.Ready);}
        else if(room.Swords[seat]!=null){
            if(room.Electric[seat]!=null){
                observe(electricRules.Ability,room.Electric[seat].Ready);
                observe(electricRules.Mace.Cast.Ability,room.Electric[seat].MaceReady);
                observe(electricRules.Clap.Cast.Ability,room.Electric[seat].ClapReady);observe(electricRules.Spring.Cast.Ability,room.Leaps[seat].Ready);observe(electricRules.Vault.Cast.Ability,room.Leaps[seat].Ready);
            }
            var parry=room.Swords[seat].Parry;
            bool riposte=parry!=null && parry.RecastUntil>0;
            if(riposte!=ownerRiposte[seat]){
                ownerRiposte[seat]=riposte;
                parryIndex=ownerKits.AbilityIndex(type,riposte?swordRules.Parry.Riposte.Ability:swordRules.Parry.Cast.Ability);
            }
            if(room.Swords[seat].Heavenly!=null){observe(swordRules.Heavenly.Leap.Ability,room.Leaps[seat].Ready);observe(swordRules.Retribution.Cast.Ability,room.Swords[seat].Retribution.Ready);observe(swordRules.Parry.Cast.Ability,room.Swords[seat].Parry.Ready);}
            if(room.Sunrise[seat]!=null)observe(sunriseRules.Ability,room.Sunrise[seat].Ready);
            int next=ownerKits.AbilityIndex(type,room.SelectedSlash(seat).Ability);
            if(next!=ownerPrimary[seat]){ownerPrimary[seat]=next;primary=next;}
        }
        else if(room.RadiantShields[seat]!=null){
            observe(ulricRules.Ability,room.RadiantShields[seat].Ready);
            observe(ulricRules.Intervene.Dash.Ability,room.Leaps[seat].Ready);
            int next=ownerKits.AbilityIndex(type,room.Hammers[seat].Selected(tick).Ability);
            if(next!=ownerPrimary[seat]){ownerPrimary[seat]=next;primary=next;}
        }
        return ownerKits.Cooldowns(type,child,touched,RagingRam(seat),primary,changedSlot,parryIndex,potionCharges,spaceIndex);
    }
    void Run()
    {
        net.Start();
        try {
            int humanCount=botSeats.Count(b=>!b);
            Console.WriteLine("Waiting for {0} private clients on UDP port {1} ({2} seats total)",humanCount,net.Port,n);
            var clock=new Stopwatch();int next=1;double due=0;
            while(roundEnd<0 || tick-roundEnd<90) {
                ReadNetwork();
                if(AllSeatsConnected()) {
                    matchStarted=true;
                    if(!clock.IsRunning) clock.Start();
                    while(next<opening.Length && opening[next].Time-opening[0].Time<=clock.Elapsed.TotalSeconds) {
                        var f=opening[next++];Broadcast(f.Data,f.Bits);
                        if(next==opening.Length) {
                            due=clock.Elapsed.TotalSeconds+1.0/30;
                            foreach(int type in new[]{Bakko,Illaoi,43546204,1274247864,1439488599,1597037275,1607548978,226133157,1124727148,
                                NativeTrainingFrames.StockWarAxe,NativeTrainingFrames.StockWarAxeSecond,NativeTrainingFrames.StockBloodAxe,NativeTrainingFrames.StockBloodAbility,
                                NativeTrainingFrames.StockWarAbility,NativeTrainingFrames.StockWarSecondAbility}.Concat(types)
                                .Concat(ashkaRules==null?new int[0]:ashkaRules.Chain.Concat(ashkaRules.PureChain).SelectMany(a=>new[]{a.Ability,a.Projectile})
                                    .Concat(new[]{ashkaRules.Searing.Ability,ashkaRules.Searing.Object,ashkaRules.SearingFire.Ability,ashkaRules.SearingFire.Object,ashkaRules.PureBuff,ashkaRules.WardBuff,
                                        ashkaRules.Flamestrike.Ability,ashkaRules.Flamestrike.Area,ashkaRules.Flamestrike.Stun,
                                        ashkaRules.Fist.Ability,ashkaRules.Fist.Object,ashkaRules.FistLaunch,ashkaRules.FistPush,ashkaRules.FistSlow,
                                        ashkaRules.Blaze.Ability,ashkaRules.Blaze.Projectile,ashkaRules.BlazeBuff,ashkaRules.BlazePush}))
                                .Concat(ashkaRules==null?new int[0]:new[]{ashkaRules.Storm.Ability,ashkaRules.Storm.Channel,ashkaRules.Wildfire.Ability,ashkaRules.Wildfire.Channel,ashkaRules.Heat.Ability,ashkaRules.Heat.Channel,ashkaRules.HeatWildfire.Ability,ashkaRules.HeatWildfire.Channel,ashkaRules.Storm.Projectile,ashkaRules.Push,ashkaRules.Ignite})
                                .Concat(soulRules==null?new int[0]:new[]{soulRules.Ability,soulRules.Projectile,soulRules.Bind,soulRules.Link,soulRules.Pixie.Ability,soulRules.Pixie.Effect,soulRules.Pixie.Bolt,soulRules.Realm.Ability,TeamArenaWorld.OtherSideEntry,soulRules.Realm.Buff,soulRules.Guide.Ability,soulRules.Guide.Projectile,soulRules.Guide.Recast,soulRules.Guide.Travel,soulRules.Guide.Anchor,soulRules.Guide.Push})
                                .Concat(mirrorRules==null?new int[0]:new[]{mirrorRules.Portal.Ability,mirrorRules.Portal.Throw,mirrorRules.Portal.Area,mirrorRules.Portal.Travel,mirrorRules.Portal.Shield,mirrorRules.Ability,mirrorRules.Travel,mirrorRules.Throw,mirrorRules.Image,mirrorRules.Cards.Ability,mirrorRules.Cards.Left,mirrorRules.Cards.Right,mirrorRules.Cards.Extra,mirrorRules.Cards.ImageLeft,mirrorRules.Cards.ImageRight,mirrorRules.Cards.Single,mirrorRules.Cards.DeckBuff,mirrorRules.Cards.Hearts,mirrorRules.Grand.Ability,mirrorRules.Grand.Projectile,mirrorRules.Grand.ImageProjectile,mirrorRules.Grand.Catalyst,mirrorRules.Prestige.Ability,mirrorRules.Prestige.Throw,mirrorRules.Prestige.Image,mirrorRules.Prestige.Text,mirrorRules.Prestige.Left,mirrorRules.Prestige.Right})
                                .Concat(sunriseRules==null?new int[0]:new[]{sunriseRules.Ability,sunriseRules.Trance,sunriseRules.Flight,sunriseRules.Crescent.First.Ability,sunriseRules.Crescent.Second.Ability,sunriseRules.Crescent.Charged.Ability,sunriseRules.Crescent.First.Object,sunriseRules.Crescent.Second.Object,sunriseRules.Crescent.Charged.Object,sunriseRules.Crescent.Weaken})
                                .Concat(swordRules==null?new int[0]:new[]{swordRules.Heavenly.Leap.Ability,swordRules.Heavenly.Leap.Object,swordRules.Heavenly.FirstWind.Ability,swordRules.Heavenly.SecondWind.Ability,swordRules.Heavenly.FirstWind.Object,swordRules.Heavenly.SecondWind.Object,swordRules.Heavenly.FirstProjectile,swordRules.Heavenly.SecondProjectile,swordRules.Heavenly.FirstBuff,swordRules.Heavenly.SecondBuff,swordRules.Heavenly.Snare,swordRules.Retribution.Cast.Ability,swordRules.Retribution.Cast.Object,swordRules.Retribution.Channel,swordRules.Retribution.Push,swordRules.Parry.Cast.Ability,swordRules.Parry.Cast.Object,swordRules.Parry.Counter,swordRules.Parry.Stun,swordRules.Parry.RecastBuff,swordRules.Parry.Riposte.Ability,swordRules.Parry.Riposte.Object})
                                .Concat(electricRules==null?new int[0]:new[]{electricRules.Vault.Cast.Ability,electricRules.Vault.Cast.Object,electricRules.Vault.Buff,electricRules.Vault.Slow,electricRules.Spring.Cast.Ability,electricRules.Spring.Cast.Object,electricRules.Spring.Buff,electricRules.Clap.Cast.Ability,electricRules.Clap.Cast.Object,electricRules.Ability,electricRules.Guard,electricRules.Shield,electricRules.Slow,electricRules.Static,electricRules.Pull,electricRules.Mace.Cast.Ability,electricRules.Mace.Cast.Object,electricRules.Mace.MarkedPush,electricRules.Mace.WallIncap})
                                .Concat(electricRules==null?new int[0]:new[]{electricRules.Bash.First,electricRules.Bash.Second,electricRules.Bash.Third}.SelectMany(s=>new[]{s.Ability,s.Object}))
                                .Concat(potionRules==null?new int[0]:new[]{potionRules.Clarity.Ability,potionRules.Clarity.Throw,potionRules.Clarity.Push,potionRules.Ability,potionRules.Throw,potionRules.Buff,potionRules.Barrier.Ability,potionRules.Barrier.Buff,potionRules.Barrier.Push,potionRules.Toxic.Projectile,potionRules.Toxic.Ability,potionRules.Toxic.Debuff})
                                .Concat(equippedRites.SelectMany(rites=>rites))
                                .Concat(ulricRules==null?new int[0]:new[]{ulricRules.Ability,ulricRules.Buff,ulricRules.Projectile,ulricRules.Push,ulricRules.Blind,ulricRules.HitMarker,ulricRules.Intervene.Dash.Ability,ulricRules.Intervene.Dash.Object,ulricRules.Intervene.Favor,ulricRules.Intervene.Penitence})
                                .Concat(ulricRules==null?new int[0]:new[]{ulricRules.Hammer.First,ulricRules.Hammer.Second,ulricRules.Hammer.Charged}.SelectMany(h=>new[]{h.Ability,h.Object}))
                                .Concat(new[]{rules.RagingAbility,rules.RagingObject,rules.DizzyingSnare,rules.GuardAbility,rules.GuardObject,rules.DashAbility,rules.DashObject,rules.StunObject,rules.CarryObject,
                                    rules.SlamAbility,rules.SlamObject,rules.SlamPushObject,rules.SlamSlowObject,rules.SlamStunObject,
                                    rules.Leap.Ability,rules.Leap.Object,rules.Stomp.Ability,rules.Stomp.Object,rules.LeapPush,rules.StompIncapacitate,rules.ChargeAbility,rules.ChargeObject,
                                    rules.ShoutAbility,rules.ShoutObject,rules.ShoutShield})
                                .Concat(frostRules==null?new int[0]:new[]{frostRules.First,frostRules.Second,frostRules.Projectile,frostRules.Lance,frostRules.LanceProjectile,frostRules.Chill,frostRules.Prism.Ability,frostRules.Prism.Buff,frostRules.Flash.Ability,frostRules.Flash.Throw,frostRules.Flash.Area,frostRules.Flash.Frozen})
                                .Concat(thornRules==null?new int[0]:NativeTrainingFrames.ThornAbilities.Concat(NativeTrainingFrames.ThornEffects)
                                    .Concat(thornRules.ExtendedChain.SelectMany(skill=>new[]{skill.Ability,skill.Effect,skill.GripController}))
                                    .Concat(new[]{thornRules.Dead.Ability,thornRules.Dead.Effect,thornRules.Dead.Trail,thornRules.Dead.Snare,thornRules.Network.Effect,thornRules.Network.AllyEffect,thornRules.Network.Ability,thornRules.Burrow.Ability,thornRules.Burrow.Effect,thornRules.Burrow.Ascend.Ability,thornRules.Burrow.Flying,thornRules.Husk.Ability,thornRules.Husk.Buff,thornRules.Clutch.Ability,thornRules.Clutch.Effect,thornRules.Clutch.Immobilize,thornRules.Whiplash.Window,thornRules.Whiplash.Ability,thornRules.Whiplash.Effect,thornRules.Roots.Ability,thornRules.Roots.Effect,thornRules.Roots.Debuff,thornRules.LesserRoots.Effect,thornRules.LesserRoots.Debuff,thornRules.GripControl,thornRules.GripKnockback,NativeTrainingFrames.ThornVolleyAbility,NativeTrainingFrames.ThornChannel,NativeTrainingFrames.ThornBarbs,NativeTrainingFrames.ThornProjectile,
                                        NativeTrainingFrames.BarrageAbility,NativeTrainingFrames.BarrageChannel,NativeTrainingFrames.BarrageProjectile})).Distinct()) {
                                int bits;byte[] preload=NativeTrainingFrames.PreloadChampion(wire[type],out bits);Broadcast(preload,bits);
                            }
                        }
                    }
                    if(next==opening.Length && clock.Elapsed.TotalSeconds>=due) {
                        // Bound catch-up bursts so a slow frame can still receive player inputs.
                        int steps=0;
                        while(due<=clock.Elapsed.TotalSeconds && steps++<4) {
                            due+=1.0/30;tick++;int ms=initialMs+(tick-300)*1000/30;DataClock(tick,ref ms);
                            if(roundFirst<0 && ready.All(r=>r)) roundFirst=tick+30;
                            if(roundFirst>=0 && tick>=roundFirst) Step(ms);
                            else {var world=NativeTrainingFrames.World(tick,ms,0,null);Broadcast(world,world.Length*8);}
                        }
                    }
                }
                Thread.Sleep(1);
            }
            if(!owned.All(x=>x)) throw new InvalidDataException("Match ended before each client controlled its assigned champion.");
        } finally {net.Shutdown("Private arena finished");}
    }
    static int Main(string[] args)
    {
        try {
            if(args.Length<6 || args.Length>7) throw new ArgumentException("Supply private game directory, retail directory, Arena opening, seat count, listen IP, UDP port and optional comma-separated roster.");
            new MixedArenaHost(args).Run();return 0;
        } catch(Exception ex) {Console.Error.WriteLine(ex);return 1;}
    }
}
