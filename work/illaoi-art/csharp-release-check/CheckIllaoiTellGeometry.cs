using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;

class CheckIllaoiTellGeometry {
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    static float At(object vertex,string axis) {return (float)vertex.GetType().GetField(axis).GetValue(vertex);}
    static void Near(float measured,float expected,string detail) {
        if(Math.Abs(measured-expected)>.001f) throw new Exception(detail+": "+measured+" versus "+expected);
    }
    static int Main(string[] args) {
        var refs=Path.GetFullPath(args[1]);
        AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs e) {
            var f=Path.Combine(refs,new AssemblyName(e.Name).Name+".dll");
            return File.Exists(f)?Assembly.LoadFrom(f):null;
        };
        var asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));var type=asm.GetType("VesperCastFx",true);
        var draw=type.GetMethod("DrawConditionalLane",Flags);
        foreach(int style in new[]{1,2}) {
            int ticks=style==1?18:12;
            var fx=FormatterServices.GetUninitializedObject(type);
            foreach(string list in new[]{"positions","colors","indices"}) {
                var field=type.GetField(list,Flags);field.SetValue(fx,Activator.CreateInstance(field.FieldType));
            }
            var vertices=(IList)type.GetField("positions",Flags).GetValue(fx);
            var indices=(IList)type.GetField("indices",Flags).GetValue(fx);
            var colors=(IList)type.GetField("colors",Flags).GetValue(fx);
            type.GetField("Variant",Flags).SetValue(fx,style);type.GetField("LaneLength",Flags).SetValue(fx,4.6f);
            type.GetField("CueDuration",Flags).SetValue(fx,ticks);
            var kind=type.GetField("kind",Flags);kind.SetValue(fx,Enum.Parse(kind.FieldType,"LessonCall"));
            float duration=ticks/30f;
            foreach(float u in new[]{0f,.25f,.5f,.9f}) {
                vertices.Clear();indices.Clear();colors.Clear();
                bool active=(bool)draw.Invoke(fx,new object[]{u*duration,false,0f});
                var body=type.GetField("tentacleSkin",Flags).GetValue(fx);
                var skin=(IList)body.GetType().GetField("Points",Flags).GetValue(body);
                var faces=(IList)body.GetType().GetField("Faces",Flags).GetValue(body);
                if(!active || indices.Count<42 || vertices.Count!=colors.Count || faces.Count<1000) throw new Exception("Missing telegraph or opaque body");
                Near((At(vertices[0],"x")+At(vertices[1],"x"))*.5f,-.6f,"left rail");
                Near((At(vertices[8],"x")+At(vertices[9],"x"))*.5f,.6f,"right rail");
                Near(At(vertices[2],"z"),4.6f,"lane extent");
                Near((At(vertices[20],"z")+At(vertices[21],"z"))*.5f,4.6f*u,"timed crest world position");
                foreach(object v in vertices) foreach(string axis in new[]{"x","y","z"}) {
                    float x=At(v,axis);if(float.IsNaN(x)||float.IsInfinity(x)) throw new Exception("invalid vertex");
                }
                var uv=(IList)body.GetType().GetField("UV",Flags).GetValue(body);
                if(uv.Count!=skin.Count) throw new Exception("missing body shading coordinates");
                int[] counts=new int[7];
                foreach(object coord in uv) {
                    float at=At(coord,"x");if(at<0 || at>1 || float.IsNaN(at))throw new Exception("bad ramp lookup");
                    counts[(int)(At(coord,"y")*counts.Length)]++;
                }
                if(counts[0]!=416 || counts[2]!=104 || counts[style==1?3:4]!=192 || counts[5]!=130 || counts[6]!=26) throw new Exception("skin, cup or ridge palette missing");
                var swatch=body.GetType().GetMethod("Swatch",BindingFlags.Static|BindingFlags.NonPublic);
                for(int j=0;j<counts.Length;j++) for(int k=0;k<=47;k++) {
                    object color=swatch.Invoke(null,new object[]{j,k/47f});
                    foreach(string channel in new[]{"r","g","b"})
                        if(At(color,channel)>.65f)throw new Exception("bloom-prone palette");
                    if(j==0 && At(color,"g")<At(color,"r")*2)throw new Exception("lost verdigris hue");
                }
            }
            if((bool)draw.Invoke(fx,new object[]{duration,false,0f})) throw new Exception("warning survived host impact");
            if(!(bool)draw.Invoke(fx,new object[]{.02f,true,0f})) throw new Exception("missing lock-point impact");
            Console.WriteLine("PASS style "+style+" actual client mesh, 1.2 x 4.6 rails; halfway crest z=2.3; warning ends at tick "+ticks);
        }
        return 0;
    }
}
