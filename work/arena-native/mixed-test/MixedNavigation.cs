using System;
using System.Collections.Generic;
using CollisionLibrary;
using CollisionLibrary.SpatialMapCollision;
using MathCore;

// The observer drives ordinary normalized walking input. A route is accepted
// only when the installed map's native moving-circle test gives body clearance.
internal sealed class MixedNavigation
{
    readonly SpatialMapCollision map = new SpatialMapCollision();
    readonly GeometryCollisionFlags ignored = LevelGeometry.NonBlockingCollision | GeometryCollisionFlags.SpawnBlock;
    readonly List<Vector2> points = new List<Vector2>();
    readonly List<List<int>> links = new List<List<int>>();
    Vector2 aim, next;
    int nextReview = -1;

    public MixedNavigation(string clg)
    {
        var geo = StaticCollisionSolver<int>.LoadLevelGeometry(clg, false);
        map.SetMapData(geo.SpatialMapData);
        for (int y = -15; y <= 15; y += 3)
            for (int x = -24; x <= 24; x += 3)
            {
                var p = new Vector2(x, y);
                if (map.CircleInCollision(p, .53f, ignored)) continue;
                var neighbours = new List<int>();
                for (int i = 0; i < points.Count; ++i)
                    if ((points[i]-p).LengthSquared() <= 18.1f && Clear(points[i], p))
                    {
                        links[i].Add(points.Count);
                        neighbours.Add(i);
                    }
                links.Add(neighbours); points.Add(p);
            }
    }

    bool Clear(Vector2 a, Vector2 b)
    {
        return (a-b).LengthSquared()<.0001f || !map.MovingCircleInCollision(a, b, .52f, ignored).IsColliding;
    }
    public Vector2 Heading(int tick, Vector2 start, Vector2 goal)
    {
        var delta = goal-start;
        if (delta.LengthSquared() < .08f) return new Vector2();
        if (Clear(start, goal)) return delta.Normalized;
        if (tick >= nextReview || (aim-goal).LengthSquared() > 1 || (next-start).LengthSquared() < .25f)
        {
            aim = goal; nextReview = tick+15;
            next = Route(start, goal);
        }
        delta = next-start;
        // An intermediate node can be just beyond a corner. Stopping short can leave
        // the next segment obstructed and select the same node on every review.
        return delta.LengthSquared() < .0001f ? new Vector2() : delta.Normalized;
    }

    Vector2 Route(Vector2 start, Vector2 goal)
    {
        var parent = new int[points.Count];
        var queue = new Queue<int>();
        for (int i=0; i<points.Count; ++i)
        {
            parent[i] = -1;
            if ((start-points[i]).LengthSquared()<22 && Clear(start,points[i]))
            {
                parent[i] = i;
                queue.Enqueue(i);
            }
        }
        int closest = -1;
        float best = float.MaxValue;
        while (queue.Count != 0)
        {
            int node=queue.Dequeue();
            float range = (points[node]-goal).LengthSquared();
            if (range < best) { best=range; closest=node; }
            if (Clear(points[node], goal)) { closest=node; break; }
            foreach(int i in links[node])
                if (parent[i]<0) { parent[i]=node; queue.Enqueue(i); }
        }
        if (closest < 0) return start;
        while (parent[closest] != closest && !Clear(start,points[closest])) closest=parent[closest];
        return points[closest];
    }
}
