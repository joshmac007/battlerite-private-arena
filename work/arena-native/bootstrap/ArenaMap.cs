using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Web.Script.Serialization;
internal static class ArenaMap {
    const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
    static object Field(object o,string type,string name="#a"){return o.GetType().GetFields(All).Single(f=>f.Name==name&&f.FieldType.FullName==type).GetValue(o);}
    static int Main(string[] args) {
        bool allObjects=args.Length==3 && args[2]=="--objects";
        if(args.Length!=2 && !allObjects)return 2;
        var dir=Path.Combine(args[0],"Battlerite_Data","Managed");
        if(args[1]=="--champions") {
            var codec=Assembly.LoadFrom(Path.Combine(dir,"MergedShared.dll")).GetType("StunShared.SJSONBinary").GetMethod("Decode");
            using(var inputData=new BinaryReader(File.OpenRead(Path.Combine(args[0],"Battlerite","Gameplay.go.bin")))){
                var defs=(Dictionary<string,object>)codec.Invoke(null,new object[]{inputData});
                var champions=((System.Collections.IEnumerable)defs["GameObjects"]).Cast<Dictionary<string,object>>()
                    .Where(row=>((System.Collections.IEnumerable)row["Tags"]).Cast<object>().Any(tag=>tag.ToString()=="Playable") &&
                        ((System.Collections.IEnumerable)row["BaseTypes"]).Cast<object>().Any(id=>id.ToString()=="27"))
                    .Select(row=>Convert.ToInt32(row["Id"])).OrderBy(id=>id).ToArray();
                Console.WriteLine(new JavaScriptSerializer().Serialize(champions));return 0;
            }
        }
        var asm=Assembly.LoadFrom(Path.Combine(dir,"MergedUnity.dll"));
        var guid=Guid.ParseExact(args[1],"N").ToString("N");
        object[] input={Path.Combine(args[0],"Battlerite","Maps",guid+".smo"),null};
        asm.GetType("#0ic.#knc",true).GetMethod("Load",All).Invoke(null,input);
        object[] read={input[1],null};asm.GetType("#0ic.#mnc",true).GetMethod("#lnc",All).Invoke(null,read);
        var rows=(Array)Field(read[1],"#0ic.#nnc[]");var result=new List<Dictionary<string,object>>();
        var unique=new HashSet<string>();
        for(int i=0;i<rows.Length;i++){
            var row=rows.GetValue(i);string type=Field(row,"Gameplay.GameObjects.GameObjectTypeId").ToString();
            if(!allObjects && type!="{1487779406}" && type!="{1124727148}")continue;
            string group=(string)Field(row,"System.String");
            var names=(string[])Field(row,"System.String[]");var values=(Array)Field(row,"Gameplay.GameValue[]");
            var position=Field(row,"MathCore.Vector2");var point=new[]{Convert.ToSingle(position.GetType().GetField("X").GetValue(position)),Convert.ToSingle(position.GetType().GetField("Y").GetValue(position))};
            var entry=new Dictionary<string,object>{{"objectIndex",i},{"group",group},{"position",point}};
            if(allObjects)entry["type"]=type.Trim('{','}');
            if(type=="{1487779406}"){
                if(group!="SpawnPoint")throw new InvalidDataException(group);
                foreach(string key in new[]{"Team","Member"})entry[key.ToLowerInvariant()]=int.Parse(values.GetValue(Array.IndexOf(names,key)).ToString());
                if(!unique.Add(entry["team"]+"/"+entry["member"]))throw new InvalidDataException("Duplicate spawn assignment.");
            }
            result.Add(entry);
        }
        if(unique.Count!=6) throw new InvalidDataException("Six native spawns expected.");
        Console.WriteLine(new JavaScriptSerializer().Serialize(result));return 0;
    }
}
