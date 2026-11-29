using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Globalization;
using Gameplay.GameObjects;
using MathCore;
using Lidgren.Network;
internal static class ArenaProbeHost {
    struct Frame {
        internal byte[] Data;internal int Bits;internal float At;
        internal NetOutgoingMessage Wrap(NetServer s){var m=s.CreateMessage(Data.Length+4);m.Write(Bits);m.Write(Data);return m;}
    }
    static List<Frame> Initialize(string path,string map) {
        var checkedPrefix=PrivateArenaOpening.Read(path);
        var selection=new ArenaMapSelection(map);
        var result=new List<Frame>();
        foreach(var packet in checkedPrefix) {
            selection.Select(packet.Data);
            result.Add(new Frame{Data=packet.Data,Bits=packet.Bits,At=packet.Time});
        }
        selection.Complete();
        return result;
    }
    static int Main(string[] argv) {
        string map=argv.Length>4?argv[4]:ArenaMapSelection.Mount;
        var frames=Initialize(argv[0],map);var run=argv[1];var clientData=argv[2];
        bool six=argv.Length>3 && argv[3]=="6"; int n=six?6:4;
        int[] actorIds=six?new[]{20,26,32,38,200,202}:new[]{20,26,32,38};int[] typeIds=six?new[]{1463164578,467463015,1606711539,1,1463164578,467463015}:new[]{1463164578,467463015,1606711539,1};
        var wire=NativeTrainingFrames.ArenaWireTypes(Path.Combine(clientData,"NetworkStructure.bin"));
        var cfg=new NetPeerConfiguration("ProjectH"){LocalAddress=IPAddress.Loopback,Port=54371,MaximumConnections=n,AcceptIncomingConnections=true};
        cfg.EnableMessageType(NetIncomingMessageType.ConnectionApproval);
        var s=new NetServer(cfg);var peers=new List<NetConnection>();var inputs=Enumerable.Range(0,n).Select(i=>new NativeTrainingInput()).ToArray();
        var owned=new HashSet<int>();var play=new Stopwatch();var clock=Stopwatch.StartNew();
        int next=1,tick=0,ms=0,go=-1;double due=0;NativeVesperPlayers players=null;
        ArenaMatch match=null;ArenaHudProjection projection=null;ArenaProbeRound round=null;ArenaMatchPhase lastPhase=ArenaMatchPhase.Elevator;
        bool sourced=false;var roster=new NativeTrainingFrames.ArenaActor[n];bool positions=false;
        s.Start();Console.WriteLine("Waiting on 127.0.0.1:54371 for "+n+" native clients");
        try {
            while(clock.Elapsed.TotalSeconds<200) {
                NetIncomingMessage m;
                while((m=s.ReadMessage())!=null) {
                    int p=peers.IndexOf(m.SenderConnection);
                    if(m.MessageType==NetIncomingMessageType.ConnectionApproval && IPAddress.IsLoopback(m.SenderEndpoint.Address) && peers.Count<n) {
                        peers.Add(m.SenderConnection);m.SenderConnection.Approve(frames[0].Wrap(s));Console.WriteLine("Joined "+peers.Count);
                    } else if(m.MessageType==NetIncomingMessageType.Data && p>=0 && players!=null) {
                        var input=inputs[p];
                        if(input.Read(m) && players.Accept(p,tick,input)) {
                            if(owned.Add(p))Console.WriteLine("Peer "+p+" owns "+input.Actor);
                            if(input.Movement.LengthSquared()>.1f) Console.WriteLine("move "+p+" "+input.Ack+" "+input.Movement);
                        }
                    }
                    s.Recycle(m);
                }
                if(peers.Count==n && peers.All(p=>p.Status==NetConnectionStatus.Connected)) {
                    if(!play.IsRunning)play.Start();
                    while(!sourced && next<frames.Count && frames[next].At-frames[0].At<=play.Elapsed.TotalSeconds) {
                        var f=frames[next++];foreach(var peer in peers)s.SendMessage(f.Wrap(s),peer,NetDeliveryMethod.ReliableOrdered);
                        if(next==frames.Count) {
                            NativeTrainingFrames.TryReadTick(f.Data,out tick,out ms);
                            sourced=true;due=play.Elapsed.TotalSeconds+1.0/30;
                            foreach(int type in new[]{277,7019,7942,8760,8831,1241,6237,4628,7042,8222}){
                                int preloadBits;var packet=NativeTrainingFrames.PreloadChampion(type,out preloadBits);
                                foreach(var client in peers)s.SendMessage(new Frame{Data=packet,Bits=preloadBits}.Wrap(s),client,NetDeliveryMethod.ReliableOrdered);
                            }Console.WriteLine("Static cutoff tick="+tick+" messages="+frames.Count);
                        }
                    }
                    while(sourced && due<=play.Elapsed.TotalSeconds) {
                        tick++;ms+=33;due+=1.0/30;
                        if(players==null && File.Exists(Path.Combine(run,"seats.csv"))) {
                            var rows=File.ReadAllLines(Path.Combine(run,"seats.csv"));var spawns=new Vector2[n];
                            for(int i=0;i<n;i++) {
                                var col=rows[i].Split(',');int id=int.Parse(col[0]);if(id!=actorIds[i])throw new InvalidDataException();
                                spawns[i]=new Vector2(float.Parse(col[2],CultureInfo.InvariantCulture),float.Parse(col[3],CultureInfo.InvariantCulture));
                                roster[i]=new NativeTrainingFrames.ArenaActor{Entity=id,Generation=1,WireType=wire[typeIds[i]],Team=int.Parse(col[1]),Position=spawns[i]};
                            }
                            players=new NativeVesperPlayers(actorIds.Select(id=>new GameObjectId((uint)id,1)).ToArray(),spawns);
                            players.LoadArenaMap(Path.Combine(clientData,"Maps"),map);
                            for(int i=0;i<n;i++)Console.WriteLine("Team "+roster[i].Team+" actor "+actorIds[i]+" spawn "+spawns[i]);
                        }
                        bool assign=players!=null && !positions;
                        if(assign){round=new ArenaProbeRound(roster.Select(a=>a.Team).ToArray());match=new ArenaMatch(round.Teams,tick,round);projection=new ArenaHudProjection(5,1,17,1,n/2,map==ArenaMapSelection.Mount?67:34);}
                        ArenaHudFrame hud=null;
                        if(match!=null){match.Advance(tick,t=>{if(go>0 && t==go+36*n+35) {round.TestWipe();Console.WriteLine("QA scripted wipe of Team 2 at "+t);}});
                            hud=projection.Advance(match,ms);
                            if(lastPhase!=match.Phase || assign){Console.WriteLine("Phase "+tick+" "+match.Phase+" round="+match.Round+" score="+match.Team1Score+"-"+match.Team2Score);lastPhase=match.Phase;}
                        }
                        if(players!=null){positions=true;players.Advance(tick);for(int i=0;i<n;i++)roster[i].Position=players.OriginForPeer(i);}
                        for(int i=0;i<n;i++) {
                            var parts=new List<byte[]>();
                            if(hud!=null && (hud.Entries.Count>0 || hud.Destroyed.Count>0))parts.Add(NativeTrainingFrames.PhaseFrame(tick,ms,hud));
                            if(assign && six)parts.Add(NativeTrainingFrames.AddBenchSeats(tick,ms,roster,i));
                            parts.Add(players==null ? NativeTrainingFrames.World(tick,ms,0,null):NativeTrainingFrames.OwnedArenaWorld(tick,ms,i,roster,assign,positions && tick%2==0,players));
                            byte[] world=NativeTrainingFrames.CombineWorlds(tick,ms,parts);
                            s.SendMessage(new Frame{Data=world,Bits=world.Length*8}.Wrap(s),peers[i],NetDeliveryMethod.ReliableOrdered);
                        }
                        if(owned.Count==n && go<0 && match.Phase==ArenaMatchPhase.Fighting) {go=tick+45;File.WriteAllText(Path.Combine(run,"go.txt"),go.ToString());}
                        if(players!=null && tick%3==0) File.AppendAllText(Path.Combine(run,"host.csv"),tick+","+string.Join(",",roster.SelectMany(a=>new[]{a.Position.X.ToString("R",CultureInfo.InvariantCulture),a.Position.Y.ToString("R",CultureInfo.InvariantCulture)}))+Environment.NewLine);
                        if(match!=null && match.Round==2 && tick>match.PhaseStartTick+65)return 0;
                    }
                }
                Thread.Sleep(1);
            }
            return 2;
        } finally {s.Shutdown("Local private test complete");}
    }
}

