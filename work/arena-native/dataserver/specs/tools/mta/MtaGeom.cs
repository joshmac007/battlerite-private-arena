// MtaGeom.exe: batch front end to the retail shared geometry (MergedShared.dll MathCore.GeometryMath).
// stdin: one query per line, stdout: one answer per line ("1"/"0", or "x y" for clamp).
//   cone  px py R dx dy angleDeg cx cy cr          -> GeometryMath.CircleVsCone(pos,R,dir,angleRad,c,cr)
//   thick cx cy cr ax ay bx by thickness flatA(0/1) -> GeometryMath.CircleVsThickLine(c,cr,a,b,thickness,flatA)
//   circle ax ay ar bx by br                         -> GeometryMath.CircleVsCircle
//   clamp sx sy tx ty radius maxRange err maxErr     -> AimAssistance<int>.GetValidPositionAlongLine (needs arg0 = .clg path), prints "x y"
//   wall sx sy ex ey r [extraIgnoreFlagNames,...]    -> SpatialMapCollision.MovingCircleInCollision, prints "1 px py nx ny flags" or "0"
//   incolm x y r ignoreMaskInt                       -> StaticCollisionSolver.CheckCircleCollision(pos, r, (GeometryCollisionFlags)mask)
//   inside x y rx ry ignoreMaskInt                   -> StaticCollisionSolver.PointInsideMap(pos, refPoint, mask)
//   incol x y r                                      -> SpatialMapCollision.CircleInCollision (ignore NonBlockingCollision|SpawnBlock)
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using MathCore;
using CollisionLibrary;
using CollisionLibrary.SpatialMapCollision;

class MtaGeom
{
    static void Main(string[] a)
    {
        string managed = @"D:\Steam\steamapps\common\Battlerite\Battlerite_Data\Managed";
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var f = Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(f) ? Assembly.LoadFrom(f) : null;
        };
        Run(a.Length > 0 ? a[0] : null);
    }
    static float P(string s) { return float.Parse(s, CultureInfo.InvariantCulture); }
    static void Run(string clg)
    {
        AimAssistance<int> aim = null; StaticCollisionSolver<int> solver = null; SpatialMapCollision map = null;
        if (clg != null)
        {
            var geo = StaticCollisionSolver<int>.LoadLevelGeometry(clg, false);
            solver = new StaticCollisionSolver<int>(new PhysicsEntityContainer<int>(8));
            solver.SetLevelGeometry(geo);
            aim = new AimAssistance<int>(new Random(1), solver);
            map = new SpatialMapCollision(); map.SetMapData(geo.SpatialMapData);
        }
        var ign = LevelGeometry.NonBlockingCollision | GeometryCollisionFlags.SpawnBlock;
        var circle = typeof(GeometryMath).GetMethod("CircleVsCircle", new[] { typeof(Vector2), typeof(float), typeof(Vector2), typeof(float) });
        string line; var o = Console.Out;
        while ((line = Console.In.ReadLine()) != null)
        {
            var t = line.Split(' ');
            bool r = false;
            if (t[0] == "clamp")
            {
                var v = aim.GetValidPositionAlongLine(new Vector2(P(t[1]), P(t[2])), new Vector2(P(t[3]), P(t[4])), P(t[5]), P(t[6]), P(t[7]), P(t[8]));
                o.WriteLine(v.X.ToString("R", CultureInfo.InvariantCulture) + " " + v.Y.ToString("R", CultureInfo.InvariantCulture));
                continue;
            }
            if (t[0] == "wall")
            {
                var mask = ign;
                if (t.Length > 6) foreach (var n in t[6].Split(',')) mask |= (GeometryCollisionFlags)Enum.Parse(typeof(GeometryCollisionFlags), n);
                var cd = map.MovingCircleInCollision(new Vector2(P(t[1]), P(t[2])), new Vector2(P(t[3]), P(t[4])), P(t[5]), mask);
                o.WriteLine(cd.IsColliding ? "1 " + cd.CollisionPoint.X.ToString("R", CultureInfo.InvariantCulture) + " " + cd.CollisionPoint.Y.ToString("R", CultureInfo.InvariantCulture)
                    + " " + cd.CollisionNormal.X.ToString("R", CultureInfo.InvariantCulture) + " " + cd.CollisionNormal.Y.ToString("R", CultureInfo.InvariantCulture) + " " + cd.CollisionFlags.ToString().Replace(" ", "") : "0");
                continue;
            }
            switch (t[0])
            {
                case "incolm":
                    r = solver.CheckCircleCollision(new Vector2(P(t[1]), P(t[2])), P(t[3]), (GeometryCollisionFlags)int.Parse(t[4]));
                    break;
                case "inside":
                    r = solver.PointInsideMap(new Vector2(P(t[1]), P(t[2])), new Vector2(P(t[3]), P(t[4])), (GeometryCollisionFlags)int.Parse(t[5]));
                    break;
                case "incol":
                    r = solver.CheckCircleCollision(new Vector2(P(t[1]), P(t[2])), P(t[3]), ign);
                    break;
                case "cone":
                    r = GeometryMath.CircleVsCone(new Vector2(P(t[1]), P(t[2])), P(t[3]), new Vector2(P(t[4]), P(t[5])),
                        P(t[6]) * (float)(Math.PI / 180), new Vector2(P(t[7]), P(t[8])), P(t[9]));
                    break;
                case "thick":
                    r = GeometryMath.CircleVsThickLine(new Vector2(P(t[1]), P(t[2])), P(t[3]), new Vector2(P(t[4]), P(t[5])),
                        new Vector2(P(t[6]), P(t[7])), P(t[8]), t[9] == "1");
                    break;
                case "circle":
                    r = (bool)circle.Invoke(null, new object[] { new Vector2(P(t[1]), P(t[2])), P(t[3]), new Vector2(P(t[4]), P(t[5])), P(t[6]) });
                    break;
            }
            o.WriteLine(r ? "1" : "0");
        }
    }
}
