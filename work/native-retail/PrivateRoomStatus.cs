using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using Lidgren.Network;

internal static class PrivateRoomStatus
{
    const int Request=0x31515242, Response=0x31535242, Size=32;

    // Both ends calculate this from the installed, playable client. The host
    // controls balance and loadouts, which need not match the guest's defaults.
    internal static byte[] Fingerprint()
    {
        string client=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"../client");
        string[] files={"Battlerite/Gameplay.go.bin","Battlerite/NetworkStructure.bin",
            "Battlerite_Data/Managed/MergedUnity.dll","Battlerite_Data/Managed/TrainingTrace.dll"};
        using(var sha=SHA256.Create())
        using(var hashes=new MemoryStream()) {
            foreach(string file in files) using(var stream=File.OpenRead(Path.Combine(client,file))) {
                byte[] digest=sha.ComputeHash(stream);
                hashes.Write(digest,0,digest.Length);
            }
            return sha.ComputeHash(hashes.ToArray());
        }
    }
    internal static void Reply(NetServer server,NetIncomingMessage msg,byte[] fingerprint,int admitted)
    {
        if(msg.LengthBytes!=Size || msg.ReadInt32()!=Request) return;
        byte[] answer=new byte[Size];
        Buffer.BlockCopy(BitConverter.GetBytes(Response),0,answer,0,4);
        Buffer.BlockCopy(msg.ReadBytes(8),0,answer,4,8);
        answer[12]=(byte)admitted;
        Buffer.BlockCopy(fingerprint,0,answer,13,16);
        var reply=server.CreateMessage(Size);
        reply.Write(answer);
        server.SendUnconnectedMessage(reply,msg.SenderEndpoint);
    }
    internal static int Check(string address)
    {
        var remote=new IPEndPoint(IPAddress.Parse(address),54322);
        byte[] fingerprint=Fingerprint(), packet=new byte[Size];
        Buffer.BlockCopy(BitConverter.GetBytes(Request),0,packet,0,4);
        Buffer.BlockCopy(Guid.NewGuid().ToByteArray(),0,packet,4,8);
        var config=new NetPeerConfiguration("ProjectH");
        config.EnableMessageType(NetIncomingMessageType.UnconnectedData);
        var peer=new NetClient(config);
        peer.Start();
        try {
            var clock=Stopwatch.StartNew();
            long next=0;
            while(clock.ElapsedMilliseconds<4500) {
                if(clock.ElapsedMilliseconds>=next) {
                    var query=peer.CreateMessage(Size);query.Write(packet);
                    peer.SendUnconnectedMessage(query,remote);
                    next=clock.ElapsedMilliseconds+550;
                }
                NetIncomingMessage received;
                while((received=peer.ReadMessage())!=null) {
                    try {
                        if(received.MessageType!=NetIncomingMessageType.UnconnectedData ||
                           !remote.Equals(received.SenderEndpoint) || received.LengthBytes!=Size) continue;
                        var data=received.ReadBytes(Size);
                        if(BitConverter.ToInt32(data,0)!=Response || BitConverter.ToInt64(data,4)!=BitConverter.ToInt64(packet,4)) continue;
                        if(data[12]>2) continue;
                        for(int i=0;i<16;i++) if(data[13+i]!=fingerprint[i]) {
                            Console.WriteLine("Host reached. Your gameplay files differ. Both players should install or update from the same ZIP.");
                            return 3;
                        }
                        if(data[12]==2) {Console.WriteLine("Host reached. Both seats are occupied.");return 4;}
                        if(data[12]==0) {Console.WriteLine("Host reached. Wait for the host player to enter, then try again.");return 5;}
                        Console.WriteLine("Host reached on UDP 54322. Gameplay files match and a guest seat is open.");
                        return 0;
                    } finally {peer.Recycle(received);}
                }
                Thread.Sleep(15);
            }
            Console.WriteLine("No room reply on UDP 54322. Check that the room is open, the address is reachable from this PC, and the host firewall permits the private server.");
            return 2;
        } finally {peer.Shutdown("Room check complete");}
    }
}
