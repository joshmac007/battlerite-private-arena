using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

// Only the local private lobby and its map initialization are read. The host
// owns every world tick following the four players' arrival in the arena.
internal static class PrivateArenaOpening
{
    internal sealed class Packet { public byte[] Data; public int Bits; public float Time; }
    internal static Packet[] Read(string path)
    {
        byte[] prefix;
        using(var file=new BinaryReader(File.OpenRead(path))) prefix=file.ReadBytes(9979);
        using(var hash=SHA256.Create())
            if(BitConverter.ToString(hash.ComputeHash(prefix)).Replace("-","")!="45B55CF72A226575D69892F37606B7BC364E0A5A27BFF8C5070CE96CD76A2C14")
                throw new InvalidDataException("Expected the v410 Mount Araz private Arena opening.");
        var packets=new List<Packet>();
        using(var r=new BinaryReader(new MemoryStream(prefix))) {
            int header=r.ReadInt32();r.BaseStream.Position+=(header+7)/8;
            while(r.BaseStream.Position<r.BaseStream.Length) {
                byte category=r.ReadByte();float time=r.ReadSingle();r.ReadSingle();int bits=r.ReadInt32();
                byte[] data=r.ReadBytes((bits+7)/8);
                if(category==2) packets.Add(new Packet{Data=data,Bits=bits,Time=time});
            }
        }
        int tick,ms;
        if((packets[0].Data[0]&63)!=4 || !NativeTrainingFrames.TryReadTick(packets[packets.Count-1].Data,out tick,out ms) || tick!=300)
            throw new InvalidDataException("Unrecognized private Arena opening.");
        return packets.ToArray();
    }
}
