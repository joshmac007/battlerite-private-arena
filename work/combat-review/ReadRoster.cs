using System;
using System.IO;
using System.Linq;
using System.Reflection;
class ReadRoster {
 static void Main(string[] args){
  string root=Path.GetFullPath(args[0]); var asm=Assembly.LoadFrom(Path.Combine(root,"MergedUnity.dll"));
  var buf=asm.GetType("StunNetwork.NetBufferIn");var header=asm.GetType("StunNetwork.ReplayHeaders");
  foreach(string dir in args.Skip(1)) foreach(var p in Directory.EnumerateFiles(dir,"*.clientreplay")) try{
   using(var r=new BinaryReader(File.OpenRead(p))){
    int bits=r.ReadInt32();if(bits<200 || bits>128*1024*1024)continue;
    var bytes=r.ReadBytes((bits+7)/8);
    var b=Activator.CreateInstance(buf,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{bytes,bits,0},null);
    var prm=new object[]{b,null};
    if(!(bool)header.GetMethod("Deserialize").Invoke(null,prm))continue;
    var h=prm[1];var t=h.GetType();var ids=(System.Collections.IEnumerable)t.GetField("Users").GetValue(h);
    var roster=ids.Cast<object>().ToList();
    var local=t.GetField("LocalUserId").GetValue(h);
    var flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    Func<object,string,object> value=(u,name)=>u.GetType().GetFields(flags).Single(f=>f.FieldType.Name==name).GetValue(u);
    Func<object,int> hero=u=>{var id=value(u,"GameObjectTypeId");return (int)id.GetType().GetField("Id").GetValue(id);};
    var player=roster.FirstOrDefault(u=>value(u,"UserId").Equals(local));
    Console.WriteLine("{0} v{1} {2:0}s local={3} all={4}",p,t.GetField("GameplayVersion").GetValue(h),t.GetField("Length").GetValue(h),player==null?0:hero(player),string.Join(",",roster.Select(hero)));
   }
  }catch(Exception e){Console.Error.WriteLine("skip "+Path.GetFileName(p)+": "+e.GetBaseException().Message);}
 }
}

