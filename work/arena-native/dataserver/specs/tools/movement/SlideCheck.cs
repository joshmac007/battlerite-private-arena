// SlideCheck.exe <map.clg> < queries > results
// Query line: id ax ay bx by radius ignoreMask   (ignoreMask: GeometryCollisionFlags int; -1 = host default NonBlocking|SpawnBlock)
// Output line: id colliding slideX slideY freeX freeY normalX normalY
//   slide = StaticCollisionSolver.SolveSlideCollision(a, b, r, CheckThickLineCollision(a, b, r, ignore))
//   free  = CollisionResponse.GetFreePosition(r, point, normal) of MovingCircleInCollision(a, b, r, ignore) (stop at the wall)
// First output line lists the GeometryCollisionFlags enum.
using System; using System.IO; using System.Linq; using System.Globalization;
using CollisionLibrary; using CollisionLibrary.SpatialMapCollision; using MathCore;
class SlideCheck{
  static void Main(string[] a){
    string managed=@"D:\Steam\steamapps\common\Battlerite\Battlerite_Data\Managed";
    AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{var p=Path.Combine(managed,new System.Reflection.AssemblyName(e.Name).Name+".dll");return File.Exists(p)?System.Reflection.Assembly.LoadFrom(p):null;};
    Run(a[0]);
  }
  static string F(float v){return v.ToString("R",CultureInfo.InvariantCulture);}
  static void Run(string clg){
    var inv=CultureInfo.InvariantCulture;
    var geo=StaticCollisionSolver<int>.LoadLevelGeometry(clg,false);
    var map=new SpatialMapCollision(); map.SetMapData(geo.SpatialMapData);
    var solver=new StaticCollisionSolver<int>(new PhysicsEntityContainer<int>(8)); solver.SetLevelGeometry(geo);
    var def=LevelGeometry.NonBlockingCollision|GeometryCollisionFlags.SpawnBlock;
    var stdout=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=false};
    stdout.WriteLine("#flags "+string.Join(",",Enum.GetValues(typeof(GeometryCollisionFlags)).Cast<object>().Select(v=>v+"="+Convert.ToInt32(v)))+" default="+(int)def);
    string line;
    while((line=Console.In.ReadLine())!=null){
      var p=line.Split(' '); if(p.Length<7)continue;
      var A=new Vector2(float.Parse(p[1],inv),float.Parse(p[2],inv)); var B=new Vector2(float.Parse(p[3],inv),float.Parse(p[4],inv));
      float r=float.Parse(p[5],inv); int m=int.Parse(p[6]); var ign=m<0?def:(GeometryCollisionFlags)m;
      var thick=solver.CheckThickLineCollision(A,B,r,ign);
      var slid=solver.SolveSlideCollision(A,B,r,thick);
      var cd=map.MovingCircleInCollision(A,B,r,ign);
      var free=cd.IsColliding?CollisionResponse.GetFreePosition(r,cd.CollisionPoint,cd.CollisionNormal):B;
      stdout.WriteLine(p[0]+" "+(thick.IsColliding||cd.IsColliding?1:0)+" "+F(slid.X)+" "+F(slid.Y)+" "+F(free.X)+" "+F(free.Y)+" "+F(cd.CollisionNormal.X)+" "+F(cd.CollisionNormal.Y));
    }
    stdout.Flush();
  }
}
