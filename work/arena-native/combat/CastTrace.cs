using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using StunNetwork;

// Input is composed of length-delimited actor entries extracted from native snapshots.
// Each entry is independent; never carry forward a value after a decoding error.
internal static class CastTrace
{
    static void Main(string[] args)
    {
        GameValue.InitializeConverters();
        var types=args.Skip(2).Select(int.Parse).Distinct().ToArray();
        var schemas=NativeArenaSchemas.Load(args[0],types);
        var json=new JavaScriptSerializer();
        using(var input=new BinaryReader(File.OpenRead(args[1]))) {
            while(input.BaseStream.Position<input.BaseStream.Length) {
                int tick=input.ReadInt32(), actor=input.ReadInt32(), generation=input.ReadInt32(), type=input.ReadInt32();
                int length=input.ReadInt32(), offset=input.ReadInt32();
                byte[] bytes=input.ReadBytes((length+7)/8);
                if(bytes.Length!=(length+7)/8) throw new EndOfStreamException();
                var buffer=new NetBufferIn(bytes,length,0);
                buffer.Position=offset;
                var fields=new Dictionary<string,string>();
                string error=null;
                try {
                    ArenaDeathStudy.Fields(ref buffer,schemas[type],fields);
                    bool hasPosition=false;
                    bool component=buffer.ReadBoolean();
                    if(type==402645651) {
                        // ArenaDummy synchronizes Position through its state table.
                        string value;
                        if(fields.TryGetValue("Position",out value)) {
                            var match=System.Text.RegularExpressions.Regex.Match(value,@"^\{X:(\S+) Y:(\S+)\}$");
                            if(!match.Success)throw new InvalidDataException("Invalid ArenaDummy position");
                            fields["x"]=match.Groups[1].Value;fields["y"]=match.Groups[2].Value;
                        }
                    } else if(component) {
                        // The native transform component reads both flags. The
                        // second flag alone determines whether two floats follow.
                        buffer.ReadBoolean();
                        hasPosition=buffer.ReadBoolean();
                    }
                    if(hasPosition) {
                        float x=buffer.ReadFloat(), y=buffer.ReadFloat();
                        if(float.IsNaN(x)||float.IsNaN(y)||Math.Abs(x)>1000||Math.Abs(y)>1000)
                            throw new InvalidDataException("Invalid arena position");
                        fields["x"]=x.ToString("R",CultureInfo.InvariantCulture);
                        fields["y"]=y.ToString("R",CultureInfo.InvariantCulture);
                    }
                    if(buffer.Position!=length)throw new InvalidDataException("Incomplete actor entry");
                } catch(Exception ex) {error=ex.GetBaseException().Message;fields.Clear();}
                Console.WriteLine(json.Serialize(new{tick,actor,generation,type,fields,error}));
            }
        }
    }
}
