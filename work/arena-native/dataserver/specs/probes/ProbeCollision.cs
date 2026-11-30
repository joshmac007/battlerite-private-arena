// ProbeCollision.exe [gameRoot] [mapGuidHex]
// Exercises the retail shared collision stack outside Unity: MathCore.GeometryMath, CollisionLibrary.DynamicSpatialDetection<T>,
// CollisionLibrary.CircleCollisions, and real arena geometry through LevelGeometryIO / SpatialMapCollision / StaticCollisionSolver.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using CollisionLibrary;
using CollisionLibrary.SpatialMapCollision;
using MathCore;

class ProbeCollision
{
    static string F(float v) { return v.ToString("0.###"); }
    static string V(Vector2 v) { return F(v.X) + "," + F(v.Y); }
    static void Main(string[] a)
    {
        string root = a.Length > 0 ? a[0] : @"D:\Steam\steamapps\common\Battlerite";
        string managed = Path.Combine(root, "Battlerite_Data", "Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var f = Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(f) ? Assembly.LoadFrom(f) : null;
        };
        Run(root, a.Length > 1 ? a[1] : "037fef0229571e24f81a9bc09463dd00");
    }

    static void Run(string root, string guid)
    {
        float deg = (float)(Math.PI / 180);
        Console.WriteLine("-- GeometryMath.CircleVsCone(conePos,radius,dir,angleRad,circlePos,circleRadius): cone at origin, dir +X, radius 1.9, angle param 90deg");
        foreach (float off in new[] { 30f, 44f, 46f, 60f })
        {
            var p = new Vector2((float)Math.Cos(off * deg), (float)Math.Sin(off * deg)) * 1.5f;
            Console.WriteLine("   target " + off + "deg off axis, dist 1.5, r=0 -> " + GeometryMath.CircleVsCone(new Vector2(0, 0), 1.9f, new Vector2(1, 0), 90 * deg, p, 0f));
        }
        Console.WriteLine("   circle r=.4 on axis at dist 2.2 -> " + GeometryMath.CircleVsCone(new Vector2(0, 0), 1.9f, new Vector2(1, 0), 90 * deg, new Vector2(2.2f, 0), .4f)
            + "; at dist 2.4 -> " + GeometryMath.CircleVsCone(new Vector2(0, 0), 1.9f, new Vector2(1, 0), 90 * deg, new Vector2(2.4f, 0), .4f));

        Console.WriteLine("-- GeometryMath.CircleVsThickLine(pos,r,p1,p2,thickness,flatA): line (0,0)->(10,0), thickness 1");
        foreach (float y in new[] { .4f, .6f, 1.1f, 1.3f })
            Console.WriteLine("   target y=" + y + " r=.3 -> " + GeometryMath.CircleVsThickLine(new Vector2(5, y), .3f, new Vector2(0, 0), new Vector2(10, 0), 1f, true));
        Console.WriteLine("   behind start x=-.2 r=.1: flatA=true -> " + GeometryMath.CircleVsThickLine(new Vector2(-.2f, 0), .1f, new Vector2(0, 0), new Vector2(10, 0), 1f, true)
            + ", flatA=false -> " + GeometryMath.CircleVsThickLine(new Vector2(-.2f, 0), .1f, new Vector2(0, 0), new Vector2(10, 0), 1f, false));

        Console.WriteLine("-- DynamicSpatialDetection<int>: team-masked overlap queries");
        var det = new DynamicSpatialDetection<int>(-30, 30, -20, 20, 2f);
        det.AddEntity(1, new Vector2(1.0f, 0.0f), .5f, 1);
        det.AddEntity(2, new Vector2(2.0f, 1.0f), .5f, 2);
        det.AddEntity(3, new Vector2(0.0f, -1.2f), .5f, 2);
        det.AddEntity(4, new Vector2(-3f, 0), .5f, 2);
        det.AddEntity(5, new Vector2(8f, 0.1f), .5f, 2);
        det.InsertAddedEntitiesToGrid();
        long t2 = 1L << (2 & 63), t1 = 1L << (1 & 63), both = t1 | t2; // ConvertTeamToTeamFlag is private: 1L<<(team&63)
        Console.WriteLine("   teamFlag(1)=" + t1 + " teamFlag(2)=" + t2 + "; entities 1(team1)@(1,0) 2@(2,1) 3@(0,-1.2) 4@(-3,0) 5@(8,.1), r=.5");
        var res = new List<int>();
        det.OverlappingCircle(new Vector2(0, 0), 2.2f, t2, res, false);
        Console.WriteLine("   OverlappingCircle (0,0) r2.2 mask=team2, radius-aware: [" + string.Join(",", res) + "]");
        res.Clear(); det.OverlappingCircle(new Vector2(0, 0), 2.2f, both, res, true);
        Console.WriteLine("   OverlappingCircle r2.2 mask=both, ignoreEntityRadius: [" + string.Join(",", res) + "]");
        res.Clear(); det.OverlappingClosestCircle(new Vector2(0, 0), 2.2f, both, res, false);
        Console.WriteLine("   OverlappingClosestCircle r2.2 mask=both (distance sorted): [" + string.Join(",", res) + "]");
        res.Clear(); det.OverlappingCone(new Vector2(0, 0), new Vector2(1, 0), 3f, 90 * deg, t2, res);
        Console.WriteLine("   OverlappingCone r3 90deg dir+X team2: [" + string.Join(",", res) + "]");
        res.Clear(); det.OverlappingThickLine(new Vector2(0, 0), new Vector2(10, 0), 1f, true, t2, res);
        Console.WriteLine("   OverlappingThickLine (0,0)->(10,0) w1 team2: [" + string.Join(",", res) + "]");
        res.Clear(); det.OverlappingRectangle(new Vector2(0, 0), new Vector2(1, 0), 10f, 2f, t2, res);
        Console.WriteLine("   OverlappingRectangle len10 w2 dir+X team2: [" + string.Join(",", res) + "]");

        Console.WriteLine("-- CircleCollisions: projectile sweep vs body");
        Vector2 cp, cn, rp;
        bool hit = CircleCollisions.CheckMovingCircleToStaticCircleCollision(new Vector2(0, 0), new Vector2(10, 0), .4f, new Vector2(5, .3f), .5f, false, false, out cp, out cn, out rp);
        Console.WriteLine("   sweep (0,0)->(10,0) r.4 vs static (5,.3) r.5: hit=" + hit + " point=" + V(cp) + " normal=" + V(cn) + " resolved=" + V(rp));
        Console.WriteLine("   SimpleIsInMovingCircle vs (5,.8) r.5 = " + CircleCollisions.SimpleIsInMovingCircle(new Vector2(0, 0), new Vector2(10, 0), .4f, new Vector2(5, .8f), .5f)
            + "; vs (5,1.0) r.5 = " + CircleCollisions.SimpleIsInMovingCircle(new Vector2(0, 0), new Vector2(10, 0), .4f, new Vector2(5, 1.0f), .5f));

        Console.WriteLine("-- Real arena geometry " + guid + ".clg via StaticCollisionSolver<int>.LoadLevelGeometry");
        string clg = Path.Combine(root, "Battlerite", "Maps", guid + ".clg");
        var geo = StaticCollisionSolver<int>.LoadLevelGeometry(clg, false);
        var d = geo.SpatialMapData;
        float minx = 1e9f, maxx = -1e9f, miny = 1e9f, maxy = -1e9f;
        foreach (var e in d.RuntimeEdges)
        {
            minx = Math.Min(minx, Math.Min(e.Pos1.X, e.Pos2.X)); maxx = Math.Max(maxx, Math.Max(e.Pos1.X, e.Pos2.X));
            miny = Math.Min(miny, Math.Min(e.Pos1.Y, e.Pos2.Y)); maxy = Math.Max(maxy, Math.Max(e.Pos1.Y, e.Pos2.Y));
        }
        Console.WriteLine("   edges=" + d.RuntimeEdges.Length + " cell=" + d.CellSize + " grid=" + d.GridSizeX + "x" + d.GridSizeY
            + " bounds x[" + F(minx) + "," + F(maxx) + "] y[" + F(miny) + "," + F(maxy) + "] polygons=" + geo.Polygons.Length
            + " edgeFlags=" + string.Join("|", d.RuntimeEdges.Select(e => e.Flags.ToString()).Distinct()));
        var map = new SpatialMapCollision();
        map.SetMapData(d);
        var ign = LevelGeometry.NonBlockingCollision | GeometryCollisionFlags.SpawnBlock;
        Console.WriteLine("   (0,0) r=.5 in collision? " + map.CircleInCollision(new Vector2(0, 0), .5f, ign));
        var cd = map.MovingCircleInCollision(new Vector2(0, 0), new Vector2(maxx + 5, 0), .5f, ign);
        Console.WriteLine("   MovingCircleInCollision (0,0)->(+X, past bounds) r=.5: colliding=" + cd.IsColliding + " point=" + V(cd.CollisionPoint)
            + " normal=" + V(cd.CollisionNormal) + " flags=" + cd.CollisionFlags + " geoId=" + cd.GeometryId);
        var free = CollisionResponse.GetFreePosition(.5f, cd.CollisionPoint, cd.CollisionNormal);
        Console.WriteLine("   CollisionResponse.GetFreePosition(r=.5, point, normal) -> " + V(free));
        var slide = CollisionResponse.GetSlidePosition(new Vector2(0, 0), new Vector2(maxx + 5, 3f), free, cd.CollisionNormal);
        Console.WriteLine("   CollisionResponse.GetSlidePosition(old(0,0), new(+X,+3), resolved, normal) -> " + V(slide));
        var lc = map.LineInCollisionClosest(new Vector2(0, 0), new Vector2(0, maxy + 5), ign);
        Console.WriteLine("   LineInCollisionClosest (0,0)->(0,+Y past bounds): colliding=" + lc.IsColliding + " point=" + V(lc.CollisionPoint));
        var ents = new PhysicsEntityContainer<int>(8);
        var solver = new StaticCollisionSolver<int>(ents);
        solver.SetLevelGeometry(geo);
        Console.WriteLine("   StaticCollisionSolver: CheckCircleCollision(0,0,.5)=" + solver.CheckCircleCollision(new Vector2(0, 0), .5f, ign)
            + " CheckLineCollision((0,0)->+X)=" + solver.CheckLineCollision(new Vector2(0, 0), new Vector2(maxx + 5, 0), ign));
        var aim = new AimAssistance<int>(new Random(1), solver);
        Console.WriteLine("-- AimAssistance<int>.GetValidPositionAlongLine (server/client cast-target clamp used by AimPreview scripts)");
        foreach (var tgt in new[] { new Vector2(5, 0), new Vector2(maxx + 4, 0), new Vector2(20, 0) })
            Console.WriteLine("   start(0,0) target(" + V(tgt) + ") r=.5 maxRange=12 -> " + V(aim.GetValidPositionAlongLine(new Vector2(0, 0), tgt, .5f, 12f, .1f, .1f)));
        var thick = solver.CheckThickLineCollision(new Vector2(0, 0), new Vector2(maxx + 5, 3f), .5f, ign);
        var slid = solver.SolveSlideCollision(new Vector2(0, 0), new Vector2(maxx + 5, 3f), .5f, thick);
        Console.WriteLine("   CheckThickLineCollision colliding=" + thick.IsColliding + " point=" + V(thick.CollisionPoint) + "; SolveSlideCollision((0,0)->(+X,+3), r=.5) -> " + V(slid));
    }
}
