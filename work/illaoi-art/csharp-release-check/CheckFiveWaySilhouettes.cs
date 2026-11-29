using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;

class CheckFiveWaySilhouettes {
    const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    static float Axis(object v,string name){return (float)v.GetType().GetField(name).GetValue(v);}
    static void Main(string[] args) {
        string refs=Path.GetFullPath(args[1]);
        AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs e) {
            var file=Path.Combine(refs,new AssemblyName(e.Name).Name+".dll");
            return File.Exists(file)?Assembly.LoadFrom(file):null;
        };
        var asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var skin=asm.GetType("IllaoiTentacleSkin",true);
        var mesh=Activator.CreateInstance(skin,true);
        var build=skin.GetMethod("Build",flags);
        float lastHeight=0;
        foreach(float rise in new[]{.055f,.28f,.66f,1.23f}) {
            build.Invoke(mesh,new object[]{5.3f,rise,0f,0f,1});
            var centers=(Array)skin.GetField("centers",flags).GetValue(mesh);
            float peak=0;foreach(object center in centers) peak=Math.Max(peak,Axis(center,"y"));
            if(peak<=lastHeight || (rise==.28f && peak>1f)) throw new Exception("lost low idle or rising coil");
            lastHeight=peak;Console.WriteLine("rise {0:F3}: peak {1:F3} units",rise,peak);
        }
        float previous=0;
        foreach(float lash in new[]{0f,.25f,.50f,.75f,1f}) {
            build.Invoke(mesh,new object[]{5.3f,1.23f,lash,0f,1});
            var centers=(Array)skin.GetField("centers",flags).GetValue(mesh);
            float tip=Axis(centers.GetValue(25),"z");
            if(lash==.25f && Math.Abs(tip-previous)>.001f) throw new Exception("tip lacks lag");
            if(lash==1f && Math.Abs(tip-5.3f)>.001f) throw new Exception("wrong impact reach");
            Console.WriteLine("lash {0:F2}: tip z {1:F3}; shoulder z {2:F3}",lash,tip,Axis(centers.GetValue(5),"z"));
            previous=tip;
        }
        var type=asm.GetType("VesperCastFx",true);
        var fx=FormatterServices.GetUninitializedObject(type);
        var peel=type.GetMethod("SpiritPeel",flags);
        foreach(float t in new[]{0f,.10f,.20f,.32f,.54f}) {
            object v=peel.Invoke(fx,new object[]{t});float z=Axis(v,"z"),y=Axis(v,"y");
            if(t==.20f && !(z<-.30f && y>.30f)) throw new Exception("invisible peel");
            if(t==.54f && Math.Abs(z)+Math.Abs(y)>.001f) throw new Exception("likeness never settles onto hit marker");
            Console.WriteLine("spirit +{0:F2}s: pull {1:F3}, lift {2:F3}",t,-z,y);
        }
    }
}
