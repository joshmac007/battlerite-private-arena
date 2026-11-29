using System;
using System.Diagnostics;
using System.Net;
using System.Threading;
using Lidgren.Network;

// Exercise the guest transport during lobby setup. A connected replacement
// still needs a separate in-match test to prove it can resume its own seat.
internal static class ReconnectPeer
{
    static bool JoinAndLeave(int port)
    {
        var peer=new NetClient(new NetPeerConfiguration("ProjectH"));
        peer.Start();
        try{
            peer.Connect(new IPEndPoint(IPAddress.Loopback,port),null);
            var elapsed=Stopwatch.StartNew();
            while(elapsed.ElapsedMilliseconds<4500){
                NetIncomingMessage msg;
                while((msg=peer.ReadMessage())!=null)peer.Recycle(msg);
                if(peer.ConnectionStatus==NetConnectionStatus.Connected){
                    peer.Disconnect("Private lobby reconnect test");
                    Thread.Sleep(300);
                    return true;
                }
                Thread.Sleep(10);
            }
            return false;
        }finally{peer.Shutdown("Private lobby reconnect test complete");}
    }
    static int Main(string[] args)
    {
        int port=int.Parse(args[0]);
        bool initial=JoinAndLeave(port);
        Thread.Sleep(400);
        bool rejoined=initial && JoinAndLeave(port);
        Console.WriteLine("initialJoin={0} rejoin={1}",initial,rejoined);
        return !initial?2:rejoined?0:1;
    }
}
