using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using StunNetwork;

// The per-object component section may describe projectiles, travel or other
// mechanics. This reader only attributes releases from their native state table.
internal static class ReadCastObjects
{
    static void Main(string[] args)
    {
        GameValue.InitializeConverters();
        var labels=new[]{"Owner","OriginalOwner","Target","Team","AbilityType","Duration","ServerCreateTime",
            "Position","LastPosition","Direction","HasStartedMoving","HasMoved","EffectState",
            "TravelingCompanion","RecastBuffSpawned","StartPosition","TargetPosition","Range","Speed","Radius","ReflectTime","WasReapplied","TicksDone","Age","PreviousAge","Stacks",
            "LerpFactor","MovementInfluenceFactor","RecastSlotId","RecastAbility","ResetCooldownOnRecast"}
            .ToDictionary(s=>StunShared.MurMurHash3.Hash(s),s=>s);
        bool all=args.Length>2 && args[2]=="--all-field-names";
        if(all){
            var decode=typeof(StunShared.MurMurHash3).Assembly.GetType("StunShared.SJSONBinary").GetMethod("Decode");
            using(var file=new BinaryReader(File.OpenRead(Path.Combine(Path.GetDirectoryName(args[0]),"Gameplay.go.bin")))){
                var root=(Dictionary<string,object>)decode.Invoke(null,new object[]{file});
                foreach(Dictionary<string,object> row in (List<object>)root["GameObjects"])
                    foreach(Dictionary<string,object> field in (List<object>)row["States"]){
                        string name=(string)field["Name"];
                        labels[StunShared.MurMurHash3.Hash(name)]=name;
                    }
            }
        }
        int firstType=all?3:2;
        bool preciseVectors=args.Length>firstType && args[firstType]=="--precise-vectors";
        var schemas=NativeArenaSchemas.Load(args[0],args.Skip(firstType+(preciseVectors?1:0)).Select(int.Parse).ToArray());
        var json=new JavaScriptSerializer();
        using(var input=new BinaryReader(File.OpenRead(args[1])))
        using(var output=File.CreateText(args[1]+".jsonl")){
            while(input.BaseStream.Position<input.BaseStream.Length){
                int type=input.ReadInt32(),length=input.ReadInt32(),offset=input.ReadInt32();
                var bytes=input.ReadBytes((length+7)/8);
                if(bytes.Length!=(length+7)/8)throw new EndOfStreamException();
                var buffer=new NetBufferIn(bytes,length,0);
                buffer.Position=offset;
                var fields=new Dictionary<string,string>();
                string error=null;
                try{ArenaDeathStudy.Fields(ref buffer,schemas[type],fields,labels,preciseVectors);}
                catch(Exception ex){error=ex.GetBaseException().Message;fields.Clear();}
                output.WriteLine(json.Serialize(new{fields,error}));
            }
        }
    }
}
