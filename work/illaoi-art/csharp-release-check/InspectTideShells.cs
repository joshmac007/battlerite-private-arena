using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;

class InspectTideShells {
    const BindingFlags Inst=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    const BindingFlags Stat=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static float Field(object v,string f){return (float)v.GetType().GetField(f).GetValue(v);}
    static void Main(string[] args) {
        string refs=Path.GetFullPath(args[1]);
        AppDomain.CurrentDomain.AssemblyResolve+=delegate(object s,ResolveEventArgs e) {
            string f=Path.Combine(refs,new AssemblyName(e.Name).Name+".dll");
            return File.Exists(f)?Assembly.LoadFrom(f):null;
        };
        var asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var type=asm.GetType("IllaoiTentacleSkin",true);
        object skin=Activator.CreateInstance(type,true);
        string mode=args[3];
        if(mode=="front" || mode=="omni") type.GetMethod("BuildGuard",Inst).Invoke(skin,new object[]{mode=="omni",.21f});
        else type.GetMethod("Build",Inst).Invoke(skin,new object[]{5.3f,mode=="idle"?.28f:1.23f,mode=="flat"?1f:0f,0f,1});
        var points=(IList)type.GetField("Points",Inst).GetValue(skin);
        var uv=(IList)type.GetField("UV",Inst).GetValue(skin);
        var faces=(IList)type.GetField("Faces",Inst).GetValue(skin);
        var swatch=type.GetMethod("Swatch",Stat);
        int rows=(int)type.GetField("Rows",Stat).GetRawConstantValue();
        var colors=new object[rows,48];
        for(int row=0;row<rows;row++) for(int c=0;c<48;c++) colors[row,c]=swatch.Invoke(null,new object[]{row,c/47f});
        int front=0,back=0;float extent=0,maxY=0;
        using(var f=new BinaryWriter(File.Create(args[2]))) {
            f.Write(points.Count);f.Write(faces.Count);
            foreach(object v in points) {
                float x=Field(v,"x"),y=Field(v,"y"),z=Field(v,"z");
                if(float.IsNaN(x+y+z)||float.IsInfinity(x+y+z)) throw new Exception("invalid vertex");
                f.Write(x);f.Write(y);f.Write(z);if(z>=-.0001f)front++;if(z<-.0001f)back++;
                extent=Math.Max(extent,Math.Abs(x));maxY=Math.Max(maxY,y);
            }
            foreach(object c in uv) {
                int row=(int)(Field(c,"y")*rows);
                object color=colors[row,Math.Max(0,Math.Min(47,(int)Math.Round(Field(c,"x")*48-.5f)))];
                f.Write(Field(color,"r"));f.Write(Field(color,"g"));f.Write(Field(color,"b"));
            }
            foreach(int i in faces){if(i<0 || i>=points.Count)throw new Exception("bad mesh index");f.Write(i);}
        }
        if(mode=="front" && (back!=0||front!=points.Count || points.Count!=207))throw new Exception("front guard extends behind caster");
        if(mode=="omni" && (back==0||front==0 || points.Count!=441))throw new Exception("omni guard lost rear coverage");
        if(mode=="flat" && extent>.60f) throw new Exception("opaque arm extends outside damage corridor");
        Console.WriteLine("{0}: {1} vertices, {2} triangles, X extent {3:F3}, peak Y {4:F3}, front {5}, back {6}",mode,points.Count,faces.Count/3,extent,maxY,front,back);
    }
}
