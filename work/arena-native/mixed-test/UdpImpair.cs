// UDP impairment relay for local network tests (the game's Lidgren build has no SimulatedLoss/SimulatedMinimumLatency).
// Clients connect to the relay port; each client endpoint gets its own upstream socket to the host, so the host sees one
// peer per client. Every datagram in both directions is delayed by the one-way latency (plus optional uniform jitter) and
// dropped with the given probability. Seeded RNG, so a run's drop pattern is reproducible.
//
//   UdpImpair.exe <listen ip:port> <host ip:port> <one-way latency ms> <loss %> [--jitter ms] [--seed n] [--stats file]
//
// Build: csc /out:UdpImpair.exe UdpImpair.cs   (any .NET Framework 4.x csc)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

static class UdpImpair
{
    sealed class Item{public long Due;public Socket Via;public byte[] Data;public EndPoint To;public long Order;}
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    static IPEndPoint Parse(string s){int k=s.LastIndexOf(':');return new IPEndPoint(IPAddress.Parse(s.Substring(0,k)),int.Parse(s.Substring(k+1)));}
    static string Arg(string[] a,string k){int i=Array.IndexOf(a,k);return i>=0 && i+1<a.Length?a[i+1]:null;}

    static int Main(string[] args)
    {
        if(args.Length<4){Console.Error.WriteLine("UdpImpair.exe <listen ip:port> <host ip:port> <one-way latency ms> <loss %> [--jitter ms] [--seed n] [--stats file]");return 2;}
        var listen=Parse(args[0]);var host=Parse(args[1]);
        double latency=double.Parse(args[2],System.Globalization.CultureInfo.InvariantCulture);
        double loss=double.Parse(args[3],System.Globalization.CultureInfo.InvariantCulture)/100.0;
        double jitter=double.Parse(Arg(args,"--jitter")??"0",System.Globalization.CultureInfo.InvariantCulture);
        var rng=new Random(int.Parse(Arg(args,"--seed")??"12345"));
        string statsFile=Arg(args,"--stats");
        timeBeginPeriod(1);
        var front=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
        front.Bind(listen);
        try{front.IOControl(-1744830452,new byte[]{0,0,0,0},null);}catch{}   // SIO_UDP_CONNRESET off (ICMP resets would throw)
        var upstream=new Dictionary<string,Socket>();var clientOf=new Dictionary<Socket,EndPoint>();
        var queue=new List<Item>();long order=0;
        var clock=Stopwatch.StartNew();
        long[] fwd=new long[3],back=new long[3];   // received, dropped, delivered
        long lastStats=0;var buf=new byte[65536];
        Console.WriteLine("UdpImpair {0} -> {1}: one-way {2} ms (+0..{3} jitter), loss {4:P1}",listen,host,latency,jitter,loss);
        while(true){
            var read=new List<Socket>{front};read.AddRange(clientOf.Keys);
            long nextDue=long.MaxValue;foreach(var q in queue)if(q.Due<nextDue)nextDue=q.Due;
            int waitUs=nextDue==long.MaxValue?5000:(int)Math.Max(0,Math.Min(5000,(nextDue-clock.ElapsedTicks)*1000000/Stopwatch.Frequency));
            Socket.Select(read,null,null,Math.Max(waitUs,200));
            foreach(var s in read){
                EndPoint from=new IPEndPoint(IPAddress.Any,0);int n;
                try{n=s.ReceiveFrom(buf,ref from);}catch(SocketException){continue;}
                var data=new byte[n];Buffer.BlockCopy(buf,0,data,0,n);
                Socket via;EndPoint to;long[] st;
                if(s==front){
                    string key=from.ToString();
                    if(!upstream.TryGetValue(key,out via)){
                        via=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp);
                        via.Bind(new IPEndPoint(listen.Address,0));
                        try{via.IOControl(-1744830452,new byte[]{0,0,0,0},null);}catch{}
                        upstream[key]=via;clientOf[via]=from;
                        Console.WriteLine("client {0} via {1}",key,via.LocalEndPoint);
                    }
                    to=host;st=fwd;
                }else{via=front;to=clientOf[s];st=back;}
                st[0]++;
                if(rng.NextDouble()<loss){st[1]++;continue;}
                double ms=latency+(jitter>0?rng.NextDouble()*jitter:0);
                queue.Add(new Item{Due=clock.ElapsedTicks+(long)(ms*Stopwatch.Frequency/1000.0),Via=via,Data=data,To=to,Order=order++});
            }
            long now=clock.ElapsedTicks;
            if(queue.Count>0){
                var due=queue.FindAll(q=>q.Due<=now);
                if(due.Count>0){
                    due.Sort((a,b)=>a.Due!=b.Due?a.Due.CompareTo(b.Due):a.Order.CompareTo(b.Order));
                    foreach(var q in due){try{q.Via.SendTo(q.Data,q.To);(q.Via==front?back:fwd)[2]++;}catch(SocketException){}}
                    queue.RemoveAll(q=>q.Due<=now);
                }
            }
            if(now-lastStats>Stopwatch.Frequency*5){
                lastStats=now;
                string line=string.Format("t={0:0}s clients={1} toHost recv={2} drop={3} sent={4} toClients recv={5} drop={6} sent={7} queued={8}",
                    clock.Elapsed.TotalSeconds,clientOf.Count,fwd[0],fwd[1],fwd[2],back[0],back[1],back[2],queue.Count);
                Console.WriteLine(line);
                if(statsFile!=null)try{File.WriteAllText(statsFile,line+Environment.NewLine);}catch{}
            }
        }
    }
}
