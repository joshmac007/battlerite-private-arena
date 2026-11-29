using System;
using System.Net;
using System.Threading;
using Lidgren.Network;

// The normal launchers are tested one at a time. This peer fills the other
// seat so the private host starts while a single Unity player is running.
internal static class QaCompanion
{
    static int Main(string[] args)
    {
        var client=new NetClient(new NetPeerConfiguration("ProjectH"));
        client.Start();
        try {
            client.Connect(new IPEndPoint(IPAddress.Parse(args[0]),54322),null);
            bool connected=false;
            var end=DateTime.UtcNow.AddMinutes(2);
            while(DateTime.UtcNow<end) {
                NetIncomingMessage message;
                while((message=client.ReadMessage())!=null) client.Recycle(message);
                if(!connected && client.ConnectionStatus==NetConnectionStatus.Connected) {
                    connected=true;
                    Console.WriteLine("Seat connected");
                }
                if(connected && client.ConnectionStatus==NetConnectionStatus.Disconnected) break;
                Thread.Sleep(4);
            }
            return connected?0:1;
        } finally { client.Shutdown("QA session ended"); }
    }
}
