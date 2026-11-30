// ProbeCurve.exe [gameRoot]
// Proves retail curve evaluation outside Unity: decodes Gameplay.go.bin with StunShared.SJSONBinary, rebuilds each
// "Curves" entry via #vNb.#W7b.Deserialize and samples it with #vNb.#W7b.Sample (the very code behind
// GameDataInner.TrySampleCurve). Compares against captured original knockback samples.
using System;using System.IO;using System.Linq;using System.Reflection;using System.Collections;using System.Collections.Generic;
class ProbeCurve{
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static void Main(string[] args){
  string root=args.Length>0?args[0]:@"D:\Steam\steamapps\common\Battlerite";string managed=Path.Combine(root,"Battlerite_Data","Managed");
  AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{var f=Path.Combine(managed,new AssemblyName(e.Name).Name+".dll");return File.Exists(f)?Assembly.LoadFrom(f):null;};
  var shared=Assembly.LoadFrom(Path.Combine(managed,"MergedShared.dll"));var unity=Assembly.LoadFrom(Path.Combine(managed,"MergedUnity.dll"));
  var sj=shared.GetType("StunShared.SJSONBinary");object rootObj;
  using(var r=new BinaryReader(File.OpenRead(Path.Combine(root,"Battlerite","Gameplay.go.bin"))))rootObj=sj.GetMethod("Decode").Invoke(null,new object[]{r});
  var rows=(IEnumerable)((Dictionary<string,object>)rootObj)["GameObjects"];
  var curveT=unity.GetType("#vNb.#W7b");var sample=curveT.GetMethod("Sample");var deser=curveT.GetMethod("Deserialize");
  var curves=new Dictionary<string,object>();int total=0,failed=0;
  foreach(Dictionary<string,object> row in rows.Cast<Dictionary<string,object>>()){
   object cs;if(!row.TryGetValue("Curves",out cs))continue;
   foreach(Dictionary<string,object> c in ((IEnumerable)cs).Cast<Dictionary<string,object>>()){total++;
    try{object box=Activator.CreateInstance(curveT);deser.Invoke(box,new object[]{c,true});curves[(string)c["GUID"]]=box;}catch(Exception e){failed++;}}}
  Console.WriteLine("curves decoded="+curves.Count+" of "+total+" entries, failures="+failed);
  Func<string,float,float> S=(g,t)=>(float)sample.Invoke(curves[g],new object[]{t});
  // 1) Wall knockback ForceCurve (original recorded fractions, duration 0.35 s)
  string kb="103403fe848544d58c2fa7b1a9fe9922";
  Console.WriteLine("ForceCurve "+kb+" t=0,.25,.5,.75,1: "+string.Join(", ",new[]{0f,.25f,.5f,.75f,1f}.Select(t=>S(kb,t).ToString("0.#####"))));
  float[] observed={0.0f,0.22482f,0.41443f,0.57192f,0.69977f,0.80071f,0.87791f,0.93382f,0.97119f,0.99276f,1.00132f};
  Console.WriteLine("replay fraction vs Sample(k*dt/0.35) with dt=1/30 (first 11 ticks):");
  for(int k=0;k<observed.Length;k++){float t=Math.Min(1f,k*(1f/30f)/0.35f);Console.WriteLine("  k="+k+" observed="+observed[k].ToString("0.#####")+" sample="+S(kb,t).ToString("0.#####"));}
  {double best=1e9,bdt=0;for(double dt=0.030;dt<0.0400001;dt+=0.00001){double err=0;for(int k=0;k<observed.Length;k++){float t=(float)Math.Min(1.0,k*dt/0.35);double d=S(kb,t)-observed[k];err+=d*d;}if(err<best){best=err;bdt=dt;}}
   Console.WriteLine("best-fit tick dt="+bdt.ToString("0.#####")+" rmsErr="+Math.Sqrt(best/observed.Length).ToString("0.#####")+" (30 Hz would be 0.03333)");}
  // 2) Projectile PositionCurve template (9b7e69d7...) and a mix of wrap modes
  string pc="9b7e69d7c4174ab3af4bbe9079daad18";
  if(curves.ContainsKey(pc))Console.WriteLine("Projectile PositionCurve t=0,.5,1: "+string.Join(", ",new[]{0f,.5f,1f}.Select(t=>S(pc,t).ToString("0.#####"))));
  // 3) footstep curve with ClampForever/Loop wrap, sampled outside its key range
  string fs="fd4f866c6f18408ea04136219398cb60";
  Console.WriteLine("FootstepRateCurve (linear 0..3.3, slope 1.9->0) t=-1,0,1.65,3.3,5: "+string.Join(", ",new[]{-1f,0f,1.65f,3.3f,5f}.Select(t=>S(fs,t).ToString("0.#####"))));
 }}
