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
    int team=player==null?-1:(int)player.GetType().GetFields(flags).Single(f=>f.FieldType==typeof(int)&&f.Name=="#a").GetValue(player);
    Func<object,int> squad=u=>(int)u.GetType().GetFields(flags).Single(f=>f.FieldType==typeof(int)&&f.Name=="#a").GetValue(u);
    if(p.Contains("261124-055058") || roster.Any(u=>hero(u)==1422481252))
      Console.WriteLine("{0} local={1} team={2} nick={3} teams={4}",Path.GetFileName(p),player==null?0:hero(player),team,player==null?"":value(player,"String"),string.Join(",",roster.Select(u=>hero(u)+"@"+squad(u)+"("+value(u,"String")+")")));

   }
  }catch(Exception e){Console.WriteLine(e.GetBaseException());return;}
 }
}

