using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using Lidgren.Network;

// Play a saved match to a single loopback viewer using its recorded game clock.
class StockFilmPlayback
{
    class Sample
    {
        public float time;
        public int bits;
        public byte[] data;
        public NetOutgoingMessage Pack(NetServer host)
        {
            var frame = host.CreateMessage(data.Length + 4);
            frame.Write(bits);
            frame.Write(data);
            return frame;
        }
    }
    static void Main(string[] args)
    {
        var frames = new List<Sample>();
        using (var r = new BinaryReader(File.OpenRead(args[0])))
        {
            r.BaseStream.Position = 4L + (r.ReadInt32() + 7) / 8;
            while (r.BaseStream.Position < r.BaseStream.Length)
            {
                byte kind = r.ReadByte();
                float time = r.ReadSingle();
                r.ReadSingle();
                int bits = r.ReadInt32();
                if (bits <= 0 || bits > 16777216) throw new InvalidDataException();
                var data = r.ReadBytes((bits + 7) / 8);
                if (data.Length != (bits + 7) / 8) throw new EndOfStreamException();
                if (kind == 2) frames.Add(new Sample { time=time,bits=bits,data=data });
            }
        }
        if ((frames[0].data[0] & 63) != 4) throw new InvalidDataException();
        var config = new NetPeerConfiguration("ProjectH") { LocalAddress=IPAddress.Loopback,
            Port=int.Parse(args[1]),MaximumConnections=1,AcceptIncomingConnections=true };
        config.EnableMessageType(NetIncomingMessageType.ConnectionApproval);
        var host = new NetServer(config);
        host.Start();
        var clock = new Stopwatch();
        var timeout = Stopwatch.StartNew();
        NetConnection viewer = null;
        int next = 1, last = -1;
        while (next < frames.Count && timeout.Elapsed.TotalSeconds < 215)
        {
            NetIncomingMessage m;
            while ((m = host.ReadMessage()) != null)
            {
                if (m.MessageType == NetIncomingMessageType.ConnectionApproval && viewer == null &&
                    IPAddress.IsLoopback(m.SenderEndpoint.Address))
                {
                    viewer=m.SenderConnection;
                    viewer.Approve(frames[0].Pack(host));
                }
                host.Recycle(m);
            }
            if (viewer != null && viewer.Status == NetConnectionStatus.Connected)
            {
                if (!clock.IsRunning) clock.Start();
                while (next<frames.Count && frames[next].time-frames[0].time <= clock.Elapsed.TotalSeconds)
                    host.SendMessage(frames[next++].Pack(host),viewer,NetDeliveryMethod.ReliableOrdered);
                if ((int)clock.Elapsed.TotalSeconds != last)
                {
                    last=(int)clock.Elapsed.TotalSeconds;
                    Console.WriteLine("{0} {1:o} {2}",last,DateTime.UtcNow,next);
                }
            }
            Thread.Sleep(2);
        }
        host.Shutdown("Playback finished");
    }
}
