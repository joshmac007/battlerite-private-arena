using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using Lidgren.Network;

// The recording provides Training scene initialization. The local host subsequently
// simulates the private players, skills and dummy at 30 Hz.
internal static class TrainingReferenceHost
{
    private const string Expected = "67D24BCD6C0558F84C20842FA62E84D89885EC7DFD85B9A3DFA29763DFA79B60";
    private sealed class Frame
    {
        public float Time;
        public int Bits;
        public byte[] Data;
        public NetOutgoingMessage Message(NetServer server)
        {
            var outgoing = server.CreateMessage(Data.Length + 4);
            outgoing.Write(Bits);
            outgoing.Write(Data);
            return outgoing;
        }
    }

    private static List<Frame> Load(string replay)
    {
        var bytes = File.ReadAllBytes(replay);
        using (var sha = SHA256.Create())
            if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") != Expected)
                throw new InvalidDataException("This test requires the verified local Training recording.");
        var frames = new List<Frame>();
        using (var r = new BinaryReader(new MemoryStream(bytes)))
        {
            r.BaseStream.Position = 4 + (r.ReadInt32() + 7) / 8;
            while (r.BaseStream.Position < r.BaseStream.Length)
            {
                int kind = r.ReadByte();
                float time = r.ReadSingle();
                r.ReadSingle();
                int bits = r.ReadInt32();
                var data = r.ReadBytes((bits + 7) / 8);
                if (kind != 2) continue;
                var message = data[0] & 63;
                if ((frames.Count == 0 && message != 4) || (frames.Count > 0 && message != 1 && message != 3))
                    throw new InvalidDataException("Unexpected record type in the Training fixture.");
                frames.Add(new Frame {Bits=bits, Time=time, Data=data});
            }
        }
        return frames;
    }

    static void SyncInput(NetServer server,NetConnection peer,NativeTrainingInput input,int actor,int tick)
    {
        int bits;
        var sync=new VesperCue{Kind=VesperCue.Action.InputSync,Actor=actor,Tick=tick,Flags=1,Heading=input.LastSequence&65535,
            DurationTicks=input.LastSequence>>16,X=input.Ticket&65535,Y=input.Ticket>>16};
        var payload=NativeTrainingFrames.Presentation(sync,out bits);
        server.SendMessage(new Frame{Bits=bits,Data=payload}.Message(server),peer,NetDeliveryMethod.ReliableOrdered);
    }
    static void SendCue(NetServer server,NetConnection peer,VesperCue cue)
    {
        int bits;
        var payload=NativeTrainingFrames.Presentation(cue,out bits);
        server.SendMessage(new Frame{Bits=bits,Data=payload}.Message(server),peer,NetDeliveryMethod.ReliableOrdered);
    }

    public static int Main(string[] args)
    {
        if(args.Length==2 && args[0]=="--check-room") return PrivateRoomStatus.Check(args[1]);
        var frames = Load(args[0]);
        bool manual = Array.IndexOf(args,"--play-vesper") >= 0;
        bool castTest = manual || Array.IndexOf(args,"--check-cast") >= 0;
        bool checkArt = Array.IndexOf(args,"--check-art") >= 0;
        bool illaoiSpar=Array.IndexOf(args,"--illaoi-spar")>=0;
        bool illaoiMatch=illaoiSpar || Array.IndexOf(args,"--illaoi-duel")>=0;
        bool independent = Array.IndexOf(args,"--independent") >= 0 || illaoiMatch;
        bool privateSpawn = Array.IndexOf(args,"--spawn-vesper") >= 0;
        if(privateSpawn) NativeTrainingFrames.DummyTypeIndex=int.Parse(args[Array.IndexOf(args,"--spawn-vesper")+1]);
        string kit = castTest ? args[Array.IndexOf(args,manual ? "--play-vesper" : "--check-cast")+1] : null;
        var combat = castTest ? new NativeVesperCombat(kit,privateSpawn) : null;
        int replicatedHealth=60;
        int clients = !illaoiSpar && (independent || (Array.IndexOf(args,"--single")<0 && ((!manual && castTest) || Array.IndexOf(args, "--check-health-two") >= 0))) ? 2 : 1;
        if(independent && (!castTest || !privateSpawn)) throw new ArgumentException("Independent players require private champion Training.");
        var players=privateSpawn && castTest ? new NativeVesperPlayers(independent ? 2 : 1) : null;
        if(players!=null) {
            int opt=Array.IndexOf(args,"--maps");
            string replayDir=Path.GetDirectoryName(Path.GetFullPath(args[0]));
            string mapDir=opt>=0 ? args[opt+1] : Path.Combine(replayDir,"..","Maps");
            if(opt<0 && !Directory.Exists(mapDir)) mapDir=Path.Combine(replayDir,"..","client","Battlerite","Maps");
            players.LoadTrainingMap(Path.GetFullPath(mapDir));
            Console.WriteLine("Loaded the Training recording's native map collision geometry.");
        }
        var support=players==null ? null : new NativeVesperSupport(players);
        bool duelMode=Array.IndexOf(args,"--duel")>=0 || illaoiMatch;
        if(duelMode && !independent) throw new ArgumentException("Duel needs two independent players.");
        var duel=duelMode ? new NativeVesperDuel(kit,players,support,illaoiMatch) : null;
        int drillArg=Array.IndexOf(args,"--sparring-from");
        var drill=!duelMode && support!=null && (drillArg>=0 || Array.IndexOf(args,"--sparring")>=0) ? new NativeSparringDummy(players,support,combat) : null;
        int refill=Array.IndexOf(args,"--refill-training-energy");
        if(support!=null && refill>=0) support.GainEnergy(0,int.Parse(args[refill+1]));
        if(players!=null) {
            combat.ActorForPeer=i=>players.ActorForPeer(independent ? i : 0);
            combat.OriginForPeer=i=>players.OriginForPeer(independent ? i : 0);
            combat.FirstWallDistance=players.WallDistance;
            combat.DisplaceTo=(peer,destination)=>players.DisplaceTo(independent ? peer : 0,destination);
            combat.HasRite=(peer,rite)=>players.HasRite(independent ? peer : 0,rite);
            combat.GrantQuickstep=(peer,until)=>players.GrantQuickstep(independent ? peer : 0,until);
            combat.TrySpendEnergy=(peer,amount)=>support.TrySpendEnergy(independent ? peer : 0,amount);
            combat.GainEnergy=(peer,amount)=>support.GainEnergy(independent ? peer : 0,amount);
            combat.AliveForPeer=peer=>support.HealthForPeer(independent ? peer : 0)>0;
            for(int i=0;i<players.Count;i++) {
                int opt=Array.IndexOf(args,"--rites-"+(i+1));
                if(opt>=0) players.SetRites(i,args[opt+1].Split(','));
            }
        }
        bool healthTest = castTest || clients == 2 || Array.IndexOf(args, "--check-health") >= 0;
        int reviveAt = 0, completedAt = 0;
        int kitClockArg=Array.IndexOf(args,"--kit-drill-start"), kitEnd=-1;
        int tick = 0, millis = 0, firstLiveTick = 0;
        double nextLiveTime = 0;
        int listenArg=Array.IndexOf(args,"--listen");
        var listen=listenArg<0 ? IPAddress.Loopback : IPAddress.Parse(args[listenArg+1]);
        if(listen.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork ||
            (listenArg>=0 && (!independent || listen.Equals(IPAddress.Any))))
            throw new ArgumentException("A friend match needs a specific IPv4 address on the host.");
        var config = new NetPeerConfiguration("ProjectH") {
            LocalAddress = listen, Port = 54322, MaximumConnections = clients, AcceptIncomingConnections = true
        };
        config.EnableMessageType(NetIncomingMessageType.ConnectionApproval);
        byte[] roomIdentity=null;
        if(manual && independent && clients==2 && Array.IndexOf(args,"--room-status")>=0) {
            roomIdentity=PrivateRoomStatus.Fingerprint();
            config.EnableMessageType(NetIncomingMessageType.UnconnectedData);
        }
        var server = new NetServer(config);
        server.Start();
        var total = Stopwatch.StartNew();
        var playback = new Stopwatch();
        int next = 1, inbound = 0;
        var peers = new List<NetConnection>();
        var inputs = new Dictionary<NetConnection,NativeTrainingInput>();
        int decoded = 0, decodeErrors = 0;
        bool tookControl = false;
        var assignments=new HashSet<int>();
        try
        {
            Console.WriteLine(IPAddress.IsLoopback(listen) ? "Waiting on loopback for a retail client." : "Waiting for two clients at "+listen+":54322.");
            while (manual ? (!playback.IsRunning || (millis < 3599000 && tick<107990)) : total.Elapsed.TotalSeconds < 150)
            {
                NetIncomingMessage msg;
                while ((msg = server.ReadMessage()) != null)
                {
                    if(roomIdentity!=null && msg.MessageType==NetIncomingMessageType.UnconnectedData)
                        PrivateRoomStatus.Reply(server,msg,roomIdentity,peers.Count);
                    else if (msg.MessageType == NetIncomingMessageType.ConnectionApproval)
                    {
                        bool permitted=IPAddress.IsLoopback(listen) ? IPAddress.IsLoopback(msg.SenderEndpoint.Address) :
                            manual || listen.Equals(msg.SenderEndpoint.Address);
                        if (peers.Count < clients && permitted)
                        {
                            peers.Add(msg.SenderConnection);
                            if(roomIdentity!=null && peers.Count==1) Console.WriteLine("First player admitted.");
                            if(castTest) inputs.Add(msg.SenderConnection,new NativeTrainingInput());
                            msg.SenderConnection.Approve(frames[0].Message(server));
                        }
                        else msg.SenderConnection.Deny();
                    }
                    else if (msg.MessageType == NetIncomingMessageType.Data && peers.Contains(msg.SenderConnection)) {
                        inbound++;
                        if (castTest && firstLiveTick != 0) {
                            var input=inputs[msg.SenderConnection];
                            try {
                                if (input.Read(msg)) {
                                    decoded++;
                                    if (!tookControl && input.Actor.Index==200 && input.Actor.Generation==1) {
                                        tookControl=true;
                                        Console.WriteLine("Native input now controls "+(illaoiMatch?"Illaoi":"Vesper")+" 200/1.");
                                    }
                                    if (decoded==1 || input.Pressed != 0)
                                        Console.WriteLine("Input peer=" + peers.IndexOf(msg.SenderConnection) + " ack=" + input.Ack +
                                            " actor=" + input.Actor + " hover=" + input.Hover + " aim=" + input.Direction + " move="+input.Movement+" pressed=" + input.Pressed);
                                    int peerIndex=peers.IndexOf(msg.SenderConnection);
                                    bool accepted=players==null || (!independent && clients>1) || players.Accept(peerIndex,tick,input);
                                    if(independent && accepted && assignments.Add(peerIndex))
                                        Console.WriteLine("Control confirmed peer="+peerIndex+" actor="+input.Actor.Index+"/"+input.Actor.Generation);
                                    if (accepted) {
                                        int actor=players!=null?players.ActorForPeer(independent?peerIndex:0):(int)input.Actor.Index;
                                        bool welcome=input.Ticket==0 && privateSpawn && (independent || clients==1) && input.Actor.Index==actor;
                                        if(welcome) input.Ticket=(Guid.NewGuid().GetHashCode()&int.MaxValue)|1;
                                        Action<NativeTrainingInput> press=sample=>{
                                            if(duelMode) duel.Press(peerIndex,tick,sample);
                                            else {
                                                combat.Press(peerIndex,tick,sample);
                                                if(support!=null) support.Press(independent?peerIndex:0,tick,sample);
                                            }
                                        };
                                        if(input.Pressed!=0) press(input);
                                        int before=input.LastSequence;
                                        if(input.UsesIntent) input.DispatchEdges(peerIndex,actor,tick,press);
                                        if(welcome || before!=input.LastSequence) SyncInput(server,msg.SenderConnection,input,actor,tick);
                                    }
                                }
                            } catch (Exception e) { if (decodeErrors++ < 3) Console.WriteLine("Input decode: " + e.GetBaseException()); }
                        }
                    }
                    server.Recycle(msg);
                }
                if (peers.Count == clients && peers.All(p=>p.Status == NetConnectionStatus.Connected))
                {
                    if (!playback.IsRunning)
                    {
                        Console.WriteLine("Connected peers: " + peers.Count + ". Serving the recorded Training world.");
                        playback.Start();
                    }
                    while (firstLiveTick == 0 && next < frames.Count && frames[next].Time - frames[0].Time <= playback.Elapsed.TotalSeconds)
                    {
                        var frame = frames[next++];
                        foreach(var peer in peers)
                            server.SendMessage(frame.Message(server), peer, NetDeliveryMethod.ReliableOrdered);
                        if (healthTest && NativeTrainingFrames.TryReadTick(frame.Data,out tick,out millis) && tick==300)
                        {
                            firstLiveTick = tick+1;
                            nextLiveTime = playback.Elapsed.TotalSeconds + 1.0/30;
                            Console.WriteLine("Recorded bootstrap ended at tick " + tick + ". Starting authored frames.");
                            if(privateSpawn) {
                                int bitCount;
                                byte[] preload=NativeTrainingFrames.PreloadVesper(out bitCount);
                                foreach(var peer in peers) server.SendMessage(new Frame{Bits=bitCount,Data=preload}.Message(server),peer,NetDeliveryMethod.ReliableOrdered);
                                if(illaoiMatch) {
                                    preload=NativeTrainingFrames.PreloadVesper(out bitCount,true);
                                    foreach(var peer in peers) server.SendMessage(new Frame{Bits=bitCount,Data=preload}.Message(server),peer,NetDeliveryMethod.ReliableOrdered);
                                }
                            }
                        }
                    }
                    while (firstLiveTick != 0 && playback.Elapsed.TotalSeconds >= nextLiveTime)
                    {
                        tick++;
                        millis += 34;
                        int age = tick-firstLiveTick;
                        if(illaoiSpar && age>65 && assignments.Contains(0)) duel.SparInput(tick);
                        if(players!=null && (!duelMode || !duel.Finished)) players.Advance(tick);
                        if(duelMode) duel.Advance(tick);
                        else if(support!=null) support.Advance(tick);
                        if(drill!=null && age>30) {
                            if(drillArg>=0) drill.TryStartFromFile(args[drillArg+1]);
                            else if(age==90) drill.Start(tick);
                            drill.Advance(tick);
                        }
                        if(independent && !manual && tick%15==0)
                            Console.WriteLine("World tick="+tick+" actor200="+players.OriginForPeer(0)+" actor202="+players.OriginForPeer(1));
                        // A host-driven replication test. No player cast is inferred.
                        int? hp = !castTest && age == 90 ? (int?)520 : null;
                        if(castTest && !duelMode) {
                            combat.Advance(tick);
                            if(manual && combat.Health==0) {
                                if(reviveAt==0) reviveAt=tick+90;
                                if(tick>=reviveAt) {
                                    combat.ResetDummy();reviveAt=0;
                                }
                            }
                            if(combat.Health!=replicatedHealth) { replicatedHealth=combat.Health; hp=replicatedHealth*10; }
                        }
                        // Telegraph accepted actions before publishing the same tick's endpoints.
                        if(duelMode) while(duel.Cues.Count>0) combat.Cues.Enqueue(duel.Cues.Dequeue());
                        else if(support!=null) while(support.Cues.Count>0) combat.Cues.Enqueue(support.Cues.Dequeue());
                        if(privateSpawn && combat!=null) while(combat.Cues.Count>0) {
                            var cue=combat.Cues.Dequeue();
                            foreach(var peer in peers) {
                                var input=inputs[peer];
                                SendCue(server,peer,input.Receipts?input.CueWindow.First(cue,tick):cue);
                            }
                        }
                        int targetId=privateSpawn ? 201 : 16;
                        for(int i=0;i<peers.Count;i++) {
                            var data = NativeTrainingFrames.World(tick,millis,targetId,hp,privateSpawn && age==30,
                                privateSpawn && age>30 && age%2==0,players,independent ? i : 0,support,
                                combat!=null ? (MathCore.Vector2?)combat.DummyPosition : null,duelMode,illaoiMatch);
                            var authored = new Frame{Bits=data.Length*8,Data=data};
                            server.SendMessage(authored.Message(server),peers[i],NetDeliveryMethod.ReliableOrdered);
                        }
                        if(privateSpawn && castTest) foreach(var peer in peers) {
                            var input=inputs[peer];
                            if(input.Receipts) input.CueWindow.Retry(tick,cue=>SendCue(server,peer,cue));
                            if(!input.UsesIntent && input.Ticket!=0 && tick%30==0)
                                SyncInput(server,peer,input,players.ActorForPeer(independent?peers.IndexOf(peer):0),tick);
                        }
                        if(hp.HasValue) Console.WriteLine("Authored dummy "+targetId+"/1 health=" + (hp.Value/10) + " at tick " + tick);
                        nextLiveTime += 1.0/30;
                    }
                    if(!manual && illaoiMatch && duel.Finished && completedAt==0) completedAt=tick;
                    if(kitClockArg>=0 && kitEnd<0 && tick%15==0 && File.Exists(args[kitClockArg+1])) {
                        int start;
                        if(int.TryParse(File.ReadAllText(args[kitClockArg+1]),out start)) kitEnd=start+785;
                    }
                    if (!manual && firstLiveTick != 0 &&
                        ((kitClockArg>=0 ? tick>= (kitEnd>=0?kitEnd:firstLiveTick+2600) : tick-firstLiveTick >= (checkArt ? (illaoiMatch ? 1450 : 1100) : 600)) ||
                         (completedAt>0 && tick-completedAt>=60 && tick-firstLiveTick>=600))) break;
                    if (next == frames.Count && playback.Elapsed.TotalSeconds > frames.Last().Time + 4) break;
                }
                if (peers.Any(p=>p.Status == NetConnectionStatus.Disconnected)) break;
                Thread.Sleep(2);
            }
        }
        finally { server.Shutdown("End of local Training reference test."); }
        Console.WriteLine("Recorded world messages sent: " + (next - 1) + ". Inbound messages observed: " + inbound + ".");
        if (castTest) Console.WriteLine("Decoded input batches=" + decoded + " errors=" + decodeErrors);
        if(!manual) for(int i=0;i<peers.Count;i++) {
            NativeTrainingInput received;
            if(inputs.TryGetValue(peers[i],out received) && received.Receipts)
                Console.WriteLine("Private cue receipts peer="+i+" confirmed="+received.CueWindow.Confirmed+" retries="+received.CueWindow.Retried);
        }
        return (manual ? firstLiveTick!=0 : healthTest ? firstLiveTick != 0 && tick-firstLiveTick >= 600 : next > 1) ? 0 : 1;
    }
}
