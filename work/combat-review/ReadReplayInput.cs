using System;using System.IO;using System.Linq;using System.Reflection;using System.Collections.Generic;
class ReadReplayInput{
static void Main(string[] args){
var asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));var buffer=asm.GetType("StunNetwork.NetBufferIn");var sample=asm.GetType("#vNb.#E7b+#Xd");
var flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;var parse=sample.GetMethod("Deserialize",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
var net=asm.GetType("#vNb.#e6b");var sf=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;var vec=net.GetMethods(sf).Single(m=>m.Name=="#k5b" && m.GetParameters().Length==3 && m.GetParameters()[0].ParameterType.IsByRef && m.ReturnType.Name=="Vector2");var num=net.GetMethods(sf).Single(m=>m.Name=="#R5b" && m.GetParameters().Length==4 && m.GetParameters()[0].ParameterType.IsByRef && m.ReturnType==typeof(float)); var held=sample.GetFields(flags).Single(x=>x.FieldType.Name=="InputFlags");var ctor=buffer.GetConstructors(flags).Single(x=>x.GetParameters().Length==3);
using(var file=new BinaryReader(File.OpenRead(args[1]))){int hb=file.ReadInt32();file.BaseStream.Position+=(hb+7)/8;int last=0,read=0,error=0,n=0;
while(file.BaseStream.Position<file.BaseStream.Length){int type=file.ReadByte();float t=file.ReadSingle();file.ReadSingle();int bits=file.ReadInt32();var data=file.ReadBytes((bits+7)/8);if(type!=3)continue;n++;
try{var state=new object[]{ctor.Invoke(new object[]{data,bits,113}),Activator.CreateInstance(sample),true};var result=parse.Invoke(null,state);int pressed=(int)held.GetValue(result);object reader=state[0];if((bool)buffer.GetMethod("ReadBoolean").Invoke(reader,null)){
 for(int side=0;side<2;side++){var v=new object[]{reader,12,false};vec.Invoke(null,v);var q=new object[]{v[0],(float?)0f,(float?)200f,2};num.Invoke(null,q);reader=q[0];}
}int consumed=(int)buffer.GetProperty("Position").GetValue(reader,null);
if(consumed!=bits) {if(error++<3)Console.Error.WriteLine("end "+consumed+"/"+bits);continue;}
read++;int rising=(pressed&~last)&1023;last=pressed;if(rising!=0)Console.WriteLine(t.ToString("0.000")+" "+rising);}
catch(Exception e){if(error++<3)Console.Error.WriteLine(e.GetBaseException());}
}
Console.Error.WriteLine("input="+n+" exact="+read+" error="+error);
}}
}
