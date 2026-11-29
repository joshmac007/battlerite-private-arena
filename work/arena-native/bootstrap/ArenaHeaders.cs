using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;

// Read only the header written by the retail client, using its shipped
// deserializer. Player names, user identifiers, and replay frames are omitted.
internal static class ArenaHeaders
{
    const BindingFlags Fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static object Get(object value,string key) {return value.GetType().GetField(key).GetValue(value);}
    static int Main(string[] args)
    {
        if(args.Length<2) return 2;
        var assembly=Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[0]),"MergedUnity.dll"));
        var buffer=assembly.GetType("StunNetwork.NetBufferIn",true);
        var reader=assembly.GetType("StunNetwork.ReplayHeaders",true).GetMethod("Deserialize");
        var json=new JavaScriptSerializer();
        foreach(var file in args.Skip(1).SelectMany(p=>Directory.Exists(p)?
                    Directory.EnumerateFiles(p,"*.clientreplay"):new[]{p}).OrderBy(p=>p)) {
            try {
                using(var input=new BinaryReader(File.OpenRead(file))) {
                    int bits=input.ReadInt32();
                    if(bits<200 || bits>128*1024*1024 || (bits+7)/8>input.BaseStream.Length-4)
                        throw new InvalidDataException("Header length exceeds file");
                    var bytes=input.ReadBytes((bits+7)/8);
                    var b=Activator.CreateInstance(buffer,Fields,null,new object[]{bytes,bits,0},null);
                    var result=new object[]{b,null};
                    if(!(bool)reader.Invoke(null,result)) throw new InvalidDataException("Unsupported header");
                    var h=result[1];
                    var map=Get(Get(h,"Map"),"GUID");
                    var guid=(Guid)map.GetType().GetMethod("ToGuid").Invoke(map,null);
                    var users=((System.Collections.IEnumerable)Get(h,"Users")).Cast<object>();
                    var heroes=users.Select(user=>{
                        var hero=user.GetType().GetFields(Fields).Single(f=>f.FieldType.Name=="GameObjectTypeId").GetValue(user);
                        return (int)Get(hero,"Id");
                    }).ToArray();
                    Console.WriteLine(json.Serialize(new {file=Path.GetFullPath(file),version=Get(h,"GameplayVersion"),
                        assetRevision=Get(h,"AssetsRevision"),matchType=Get(h,"MatchType").ToString(),
                        map=guid.ToString("N"),mapText=map.ToString(),teamSize=Get(h,"TeamSize"),
                        roundsToWin=Get(h,"RoundsToWin"),complete=Get(h,"CompletelyRecorded"),
                        championIds=heroes,preloadCount=((System.Collections.ICollection)Get(h,"BaseTypesToLoad")).Count}));
                }
            } catch(Exception e) {Console.WriteLine(json.Serialize(new {file=Path.GetFullPath(file),error=e.GetBaseException().Message}));}
        }
        return 0;
    }
}
