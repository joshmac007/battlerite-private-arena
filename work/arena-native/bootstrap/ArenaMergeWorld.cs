using System;
using System.Collections.Generic;
internal static partial class NativeTrainingFrames {
    sealed class FrameReader {
        readonly byte[] bytes;
        int offset;
        public FrameReader(byte[] data){bytes=data;}
        public int Take(int width) {if(offset+width>bytes.Length*8)throw new FormatException("Truncated native envelope.");
            int v=0;for(int i=0;i<width;i++,offset++)v|=((bytes[offset>>3]>>(offset&7))&1)<<i;return v;}
    }
    internal static byte[] CombineWorlds(int tick,int millis,List<byte[]> frames) {
        if(frames.Count==1)return frames[0];
        var destroy=new List<int>();var entries=new List<KeyValuePair<int,byte[]>>();
        foreach(var frame in frames) {
            var r=new FrameReader(frame);
            if(r.Take(8)!=65)throw new FormatException("Expected native world.");
            r.Take(16);
            if(r.Take(1)!=1||r.Take(17)!=tick||r.Take(22)!=millis)throw new FormatException("Combined updates have different tick or time.");
            int nd=r.Take(6);for(int i=0;i<nd;i++)destroy.Add(r.Take(19));
            int n=r.Take(10);
            for(int i=0;i<n;i++){
                int bits=r.Take(14);var bytes=new byte[(bits+7)/8];
                for(int j=0;j<bytes.Length;j++)bytes[j]=(byte)r.Take(8);
                entries.Add(new KeyValuePair<int,byte[]>(bits,bytes));
            }
        }
        var w=new Bits();w.Write(1,1);w.Write(tick,17);w.Write(millis,22);w.Write(destroy.Count,6);
        foreach(int id in destroy)w.Write(id,19);
        w.Write(entries.Count,10);foreach(var e in entries){w.Write(e.Key,14);w.Append(e.Value);}
        var packet=new Bits();packet.Write(65,8);packet.Write(w.Length,16);packet.Append(w.Bytes());return packet.Bytes();
    }
}
