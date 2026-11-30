using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Gameplay;
using StunNetwork;

// Decodes length-delimited entity entries extracted from replay snapshots (one per record):
//   int tick, int entity, int generation, int type, int lengthBits, int offsetBits, byte[(length+7)/8]
// args: <NetworkStructure.bin> <batch.bin> <type ids...>
// Every state name in Gameplay.go.bin is labeled; vectors print with round-trip precision.
// After the state table an optional transform component follows (actors). Its x/y are reported.
internal static class ProjectileTrace
{
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{var p=Path.Combine(@"D:/Steam/steamapps/common/Battlerite/Battlerite_Data/Managed",new System.Reflection.AssemblyName(e.Name).Name+".dll");return File.Exists(p)?System.Reflection.Assembly.LoadFrom(p):null;};
        Run(args);
    }
    static int offsetBit(byte[] b,int i){return (b[i>>3]>>(i&7))&1;}
    static void Run(string[] args)
    {
        GameValue.InitializeConverters();
        System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        var labels=new Dictionary<int,string>();
        var decode=typeof(StunShared.MurMurHash3).Assembly.GetType("StunShared.SJSONBinary").GetMethod("Decode");
        using(var file=new BinaryReader(File.OpenRead(Path.Combine(Path.GetDirectoryName(args[0]),"Gameplay.go.bin")))){
            var root=(Dictionary<string,object>)decode.Invoke(null,new object[]{file});
            foreach(Dictionary<string,object> row in (List<object>)root["GameObjects"])
                foreach(Dictionary<string,object> field in (List<object>)row["States"]){
                    string name=(string)field["Name"];
                    labels[StunShared.MurMurHash3.Hash(name)]=name;
                }
        }
        var schemas=NativeArenaSchemas.Load(args[0],args.Skip(2).Select(int.Parse).Distinct().ToArray());
        var json=new JavaScriptSerializer();
        using(var input=new BinaryReader(File.OpenRead(args[1])))
        using(var output=File.CreateText(args[1]+".jsonl")){
            while(input.BaseStream.Position<input.BaseStream.Length){
                int tick=input.ReadInt32(),ent=input.ReadInt32(),gen=input.ReadInt32(),type=input.ReadInt32();
                int length=input.ReadInt32(),offset=input.ReadInt32();
                var bytes=input.ReadBytes((length+7)/8);
                if(bytes.Length!=(length+7)/8)throw new EndOfStreamException();
                var buffer=new NetBufferIn(bytes,length,0);
                buffer.Position=offset;
                var fields=new Dictionary<string,string>();
                string error=null;int rest=0;
                try{
                    ArenaDeathStudy.Fields(ref buffer,schemas[type],fields,labels,true);
                    rest=length-buffer.Position;
                }
                catch(Exception ex){error=ex.GetBaseException().Message;}
                string trailing=null,restBits=null;
                if(error==null && rest>0){
                    var sb=new System.Text.StringBuilder();
                    for(int i=0;i<rest && i<512;i++){int bit=offsetBit(bytes,length-rest+i);sb.Append(bit);}
                    restBits=sb.ToString();
                    // Actor transform component: flag, flag, hasPosition, float x, float y.
                    try{
                        if(buffer.ReadBoolean()){
                            buffer.ReadBoolean();
                            if(buffer.ReadBoolean()){
                                float x=buffer.ReadFloat(),y=buffer.ReadFloat();
                                fields["x"]=x.ToString("R",CultureInfo.InvariantCulture);
                                fields["y"]=y.ToString("R",CultureInfo.InvariantCulture);
                            }
                        }
                    }catch(Exception ex){trailing=ex.GetBaseException().Message;}
                }
                output.WriteLine(json.Serialize(new{tick,ent,gen,type,rest,restBits,fields,error,trailing}));
            }
        }
    }
}
