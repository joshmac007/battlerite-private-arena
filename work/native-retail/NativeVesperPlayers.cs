using System;
using System.Collections.Generic;
using System.IO;
using CollisionLibrary;
using CollisionLibrary.SpatialMapCollision;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

internal sealed class NativeVesperPlayers
{
    const int FreshTicks = 9; // 300 ms at the host's 30 Hz.
    const float Speed = 4f;
    const float ArenaLimit = 7f;
    public const string TrainingMapGuid="37bc7bd5353c26b4e93cb844b3c67c12";
    const float BodyRadius=.5f;
    IMapCollision collision;
    float mapSpan;

    sealed class Player
    {
        public Vector2 Position, Movement, LatestMoveInput, WalkStart, WalkEnd;
        public float BaseSpeed=Speed;
        public readonly HashSet<string> Rites=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public int LastInputTick = -1, LastAck = -2, QuickstepUntil, PassingNoteUntil;
        public float LastCommandTime;
    }

    readonly Player[] players;
    readonly GameObjectId[] actors;
    float[] arenaRadii;
    readonly bool arenaTeams;
    bool gatesOpen;
    GeometryCollisionFlags IgnoredGeometry
    {
        get { return gatesOpen ? LevelGeometry.NonBlockingCollision|GeometryCollisionFlags.SpawnBlock : LevelGeometry.NonBlockingCollision; }
    }
    public void OpenArenaGates()
    {
        if(!arenaTeams) throw new InvalidOperationException("Only team arenas have round gates.");
        gatesOpen=true;
    }
    int firstRoundAck=-1;
    int lastStep = -1;

    public NativeVesperPlayers(int count)
    {
        if (count < 1 || count > 2) throw new ArgumentOutOfRangeException("count");
        players = new Player[count];
        actors = new GameObjectId[count];
        for (int peer = 0; peer < count; peer++) {
            actors[peer]=new GameObjectId((uint)(200+peer*2),1);
            players[peer] = new Player { Position = new Vector2(2f * peer, 0f) };
        }
    }

    public NativeVesperPlayers(GameObjectId[] matchActors,Vector2[] spawns)
    {
        if(matchActors==null || (matchActors.Length!=2 && matchActors.Length!=4 && matchActors.Length!=6))
            throw new ArgumentException("Arena requires two, four or six owned actors.");
        ValidateSpawns(spawns,matchActors.Length);
        var ids=new HashSet<uint>();
        actors=(GameObjectId[])matchActors.Clone();
        players=new Player[actors.Length];
        for(int i=0;i<actors.Length;i++) {
            if(actors[i].Index==0 || !ids.Add(actors[i].Index))
                throw new ArgumentException("Arena actor indices must be nonzero and unique.");
            players[i]=new Player{Position=spawns[i]};
        }
        arenaTeams=true;
    }

    static void ValidateSpawns(Vector2[] points,int count)
    {
        if(points==null || points.Length!=count) throw new ArgumentException("One spawn per seat is required.");
        foreach(var p in points)
            if(float.IsNaN(p.X) || float.IsNaN(p.Y) || float.IsInfinity(p.X) || float.IsInfinity(p.Y))
                throw new ArgumentException("Invalid Arena spawn coordinate.");
    }

    public void ResetArenaRound(int tick,Vector2[] spawns)
    {
        if(!arenaTeams || tick<0 || tick<lastStep) throw new InvalidOperationException("Invalid Arena reset tick.");
        ValidateSpawns(spawns,Count);
        firstRoundAck=tick;
        gatesOpen=false;
        lastStep=tick;
        for(int i=0;i<Count;i++) {
            var p=players[i];
            p.Position=spawns[i];p.Movement=new Vector2();
            p.QuickstepUntil=p.PassingNoteUntil=0;
            p.LastInputTick=-1;p.LastCommandTime=0;
        }
    }

    public int Count { get { return players.Length; } }
    public float BaseSpeedForPeer(int peer){return players[peer].BaseSpeed;}
    public void SetArenaSpeed(int peer,float speed)
    {
        if(!arenaTeams || !(speed>0) || float.IsInfinity(speed))throw new ArgumentOutOfRangeException("speed");
        players[peer].BaseSpeed=speed;
    }
    public bool OwnsActor(int peer,GameObjectId actor) { return actors[peer].Equals(actor); }
    public void SetArenaRadii(float[] radii)
    {
        if(!arenaTeams || radii==null || radii.Length!=Count) throw new ArgumentException("One map radius per player is required.");
        foreach(float r in radii) if(!(r>0f && r<=4f)) throw new ArgumentOutOfRangeException("radii");
        arenaRadii=(float[])radii.Clone();
    }
    float Radius(int peer) {return arenaRadii==null?BodyRadius:arenaRadii[peer];}
    public float RadiusForPeer(int peer){return Radius(peer);}

    public int ActorForPeer(int peer)
    {
        if (peer < 0 || peer >= Count) throw new ArgumentOutOfRangeException("peer");
        return (int)actors[peer].Index;
    }

    public Vector2 OriginForPeer(int peer) { return players[peer].Position; }
    public Vector2 MoveInputForPeer(int peer,int tick){
        var player=players[peer];
        return player.LastInputTick>=0 && tick-player.LastInputTick<=FreshTicks?player.LatestMoveInput:new Vector2();
    }
    public Vector2? WalkStartForContact(int peer){
        var p=players[peer];
        return p.WalkEnd.Equals(p.Position) && !p.WalkStart.Equals(p.WalkEnd)?(Vector2?)p.WalkStart:null;
    }
    public float CommandTimeForPeer(int peer) { return players[peer].LastCommandTime; }
    public Vector2 TravelEndpoint(int peer,Vector2 destination)
    {
        var start=players[peer].Position;
        float radius=Radius(peer);
        if(collision!=null && !collision.CircleInCollision(destination,radius,IgnoredGeometry)){
            var flightMask=IgnoredGeometry|GeometryCollisionFlags.LowBlock|GeometryCollisionFlags.HighBlock;
            int geometry;
            if(!collision.MovingCircleInCollision(start,destination,radius,flightMask).IsColliding &&
               collision.LineCollidesWithLineCount(start,destination,IgnoredGeometry,out geometry)%2==0)
                return destination;
        }
        return Move(start,destination,false,radius);
    }
    public Vector2 AdvanceFlight(int peer,Vector2 origin,Vector2 endpoint,float fraction)
    {
        return players[peer].Position=origin+(endpoint-origin)*Math.Max(0,Math.Min(1,fraction));
    }

    public Vector2 DisplaceTo(int peer, Vector2 destination)
    {
        var player=players[peer];
        if(!float.IsNaN(destination.X) && !float.IsNaN(destination.Y) &&
           !float.IsInfinity(destination.X) && !float.IsInfinity(destination.Y))
            player.Position=Move(player.Position,destination,false,Radius(peer));
        return player.Position;
    }

    // A dash can pass through the other champion, but cannot finish inside it.
    // The attack still sweeps the original terrain-limited segment.
    public Vector2 DashPastOpponent(int peer,int opponent,Vector2 destination,out Vector2 attackEnd)
    {
        return DashPastActors(peer,new[]{opponent},destination,out attackEnd);
    }

    public Vector2 DashPastActors(int peer,IEnumerable<int> others,Vector2 destination,out Vector2 attackEnd)
    {
        var player=players[peer];
        var start=player.Position;
        var requested=destination-start;
        var requestedLength=requested.Length();
        attackEnd=start;
        if(!(requestedLength>.0001f) || float.IsInfinity(requestedLength)) return start;
        var heading=requested.Normalized;
        var terrainEnd=Move(start,destination,false,Radius(peer));
        float length=Math.Max(0f,Math.Min(requestedLength,Vector2.Dot(terrainEnd-start,heading)));
        attackEnd=start+heading*length;
        // A small margin keeps both clients clear after position quantization.
        float safeTravel=length;
        // Back out of an occupied landing spot. A shortened landing can
        // overlap a second actor that the original destination passed.
        for(int pass=0;pass<Count;pass++) {
            float previous=safeTravel;
            foreach(int other in others) {
                float separation=Radius(peer)+Radius(other)+.02f;
                var enemy=players[other].Position;
                if((start+heading*safeTravel-enemy).Length()>=separation-.00001f) continue;
                var toward=enemy-start;
                float projection=Vector2.Dot(toward,heading);
                var perpendicular=toward-heading*projection;
                float chord=(float)Math.Sqrt(Math.Max(0f,separation*separation-Vector2.Dot(perpendicular,perpendicular)));
                safeTravel=Math.Max(0f,Math.Min(safeTravel,projection-chord));
            }
            if(previous==safeTravel) break;
        }
        return DisplaceTo(peer,start+heading*safeTravel);
    }

    public void SetRites(int peer, params string[] rites)
    {
        var loadout=players[peer].Rites;
        loadout.Clear();
        if(rites!=null) foreach(string rite in rites)
            if(!string.IsNullOrEmpty(rite)) loadout.Add(rite);
    }

    public bool HasRite(int peer,string name)
    {
        return players[peer].Rites.Contains(name);
    }

    public void GrantQuickstep(int peer,int untilTick)
    {
        var player=players[peer];
        player.QuickstepUntil=Math.Max(player.QuickstepUntil,untilTick);
    }

    public void GrantPassingNote(int peer,int untilTick)
    {
        players[peer].PassingNoteUntil=Math.Max(players[peer].PassingNoteUntil,untilTick);
    }

    public bool Accept(int peer, int tick, NativeTrainingInput input)
    {
        if (peer < 0 || peer >= Count || !input.Actor.Equals(actors[peer]) || input.Ack<firstRoundAck)
            return false;
        var player = players[peer];
        if (input.Ack < player.LastAck || tick < player.LastInputTick) return false;
        if (input.Ack > player.LastAck) {
            player.LastAck = input.Ack;
            player.LastInputTick = tick;
        }
        float x = input.Movement.X, y = input.Movement.Y;
        if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y) ||
            (input.Held & InputFlags.Stop) != 0) {
            player.LatestMoveInput = player.Movement = new Vector2(0f, 0f);
            return true;
        }
        double length = Math.Sqrt((double)x*x + (double)y*y);
        player.LatestMoveInput = player.Movement = length > 1.0 ? new Vector2((float)(x/length), (float)(y/length)) : input.Movement;
        player.LastCommandTime=Math.Max(player.LastCommandTime,input.CommandEndTime);
        return true;
    }

    static float ClampPosition(float coordinate)
    {
        return Math.Max(-ArenaLimit, Math.Min(ArenaLimit, coordinate));
    }

    public void LoadTrainingMap(string mapDirectory)
    {
        LoadCollision(mapDirectory,TrainingMapGuid);
    }

    public void LoadArenaMap(string mapDirectory,string mapGuid)
    {
        Guid parsed;
        if(!arenaTeams || !Guid.TryParseExact(mapGuid,"N",out parsed) || parsed==Guid.Empty)
            throw new ArgumentException("A team Arena map GUID is required.");
        LoadCollision(mapDirectory,parsed.ToString("N"));
    }

    void LoadCollision(string mapDirectory,string mapGuid)
    {
        string path=Path.Combine(mapDirectory,mapGuid+".clg");
        if(!File.Exists(path)) throw new FileNotFoundException("Map collision file is missing.",path);
        var geometry=StaticCollisionSolver<int>.LoadLevelGeometry(path,false);
        if(geometry==null || geometry.SpatialMapData==null || geometry.VerticesData.List.Length==0)
            throw new InvalidDataException("Invalid map collision data: "+path);
        var spatial=new SpatialMapCollision();
        spatial.SetMapData(geometry.SpatialMapData);
        var points=geometry.VerticesData.List;
        Vector2 lo=points[0],hi=lo;
        foreach(var p in points) {
            lo=new Vector2(Math.Min(lo.X,p.X),Math.Min(lo.Y,p.Y));
            hi=new Vector2(Math.Max(hi.X,p.X),Math.Max(hi.Y,p.Y));
        }
        mapSpan=(hi-lo).Length()+2*BodyRadius;
        collision=spatial;
    }

    public float ProjectileWallDistance(Vector2 origin,Vector2 heading,float range,float radius,out Vector2 normal)
    {
        normal=new Vector2();
        if(collision==null)return FirstWallDistance(origin,heading,range);
        var direction=heading.Normalized;
        var hit=collision.MovingCircleInCollision(origin,origin+direction*range,radius,IgnoredGeometry);
        if(!hit.IsColliding)return float.PositiveInfinity;
        normal=hit.CollisionNormal;
        var center=hit.CollisionPoint+normal*radius;
        return Math.Max(0,Math.Min(range,Vector2.Dot(center-origin,direction)));
    }

    public float WallDistance(Vector2 origin,Vector2 heading,float range)
    {
        if(collision==null) return FirstWallDistance(origin,heading,range);
        double length=Math.Sqrt((double)heading.X*heading.X + (double)heading.Y*heading.Y);
        if(double.IsNaN(length) || double.IsInfinity(length) || float.IsNaN(range) || range<0f ||
           float.IsNaN(origin.X) || float.IsNaN(origin.Y) || float.IsInfinity(origin.X) || float.IsInfinity(origin.Y)) return 0;
        if(length==0 || range==0) return float.PositiveInfinity;
        var direction=new Vector2((float)(heading.X/length),(float)(heading.Y/length));
        // Include contact exactly at the tip, including when the native line
        // solver treats a shared endpoint as belonging to the following segment.
        var end=origin+direction*Math.Min(range+.0001f,mapSpan);
        var hit=collision.LineInCollisionClosest(origin,end,IgnoredGeometry);
        if(!hit.IsColliding) return float.PositiveInfinity;
        float distance=(hit.CollisionPoint-origin).Length();
        return distance<=range+.00001f ? Math.Min(distance,range) : float.PositiveInfinity;
    }

    Vector2 Move(Vector2 start,Vector2 destination,bool slide,float radius=BodyRadius)
    {
        bool ignored;
        return Move(start,destination,slide,radius,double.PositiveInfinity,out ignored);
    }

    public Vector2 AdvanceDash(int peer,Vector2 delta,double minimumImpactAngle,out bool stopped)
    {
        var player=players[peer];
        player.Position=Move(player.Position,player.Position+delta,true,Radius(peer),Math.Sin(minimumImpactAngle*Math.PI/180),out stopped);
        return player.Position;
    }

    Vector2 Move(Vector2 start,Vector2 destination,bool slide,float radius,double stopNormalFraction,out bool stopped)
    {
        stopped=false;
        if(collision==null) return new Vector2(ClampPosition(destination.X),ClampPosition(destination.Y));
        var delta=destination-start;
        double length=Math.Sqrt((double)delta.X*delta.X + (double)delta.Y*delta.Y);
        if(length<.000001 || double.IsNaN(length) || double.IsInfinity(length)) return start;
        var direction=new Vector2((float)(delta.X/length),(float)(delta.Y/length));
        if(length>mapSpan) destination=start+direction*mapSpan;
        var hit=collision.MovingCircleInCollision(start,destination,radius,IgnoredGeometry);
        if(!hit.IsColliding) return destination;
        var at=hit.CollisionPoint+hit.CollisionNormal*radius-direction*.0005f;
        if(collision.CircleInCollision(at,radius,IgnoredGeometry)) at=start;
        stopped=-Vector2.Dot(direction,hit.CollisionNormal)>=stopNormalFraction;
        if(!slide || stopped) return at;
        var remaining=destination-at;
        var tangent=remaining-hit.CollisionNormal*Vector2.Dot(remaining,hit.CollisionNormal);
        if(tangent.Length()<.00001f) return at;
        return Move(at,at+tangent,false,radius);
    }

    public bool CanWalkSegment(Vector2 start,Vector2 end,float radius=BodyRadius)
    {
        return (Move(start,end,false,radius)-end).Length()<.001f;
    }

    public static float FirstWallDistance(Vector2 origin, Vector2 heading, float range)
    {
        if (float.IsNaN(origin.X) || float.IsNaN(origin.Y) ||
            Math.Abs(origin.X)>ArenaLimit || Math.Abs(origin.Y)>ArenaLimit ||
            float.IsNaN(range) || range<0f) return 0f;
        double length=Math.Sqrt((double)heading.X*heading.X + (double)heading.Y*heading.Y);
        if (double.IsNaN(length) || double.IsInfinity(length)) return 0f;
        if (length==0) return float.PositiveInfinity;
        double dx=heading.X/length, dy=heading.Y/length;
        double xHit=dx==0 ? double.PositiveInfinity : ((dx>0 ? ArenaLimit : -ArenaLimit)-origin.X)/dx;
        double yHit=dy==0 ? double.PositiveInfinity : ((dy>0 ? ArenaLimit : -ArenaLimit)-origin.Y)/dy;
        float hit=(float)Math.Min(xHit,yHit);
        return hit<=range ? hit : float.PositiveInfinity;
    }

    public void Advance(int tick)
    {
        Advance(tick,null);
    }

    public void Advance(int tick,Func<int,bool> mayMove)
    {
        Advance(tick,mayMove,null);
    }

    public void Advance(int tick,Func<int,bool> mayMove,Func<int,float> castMovement)
    {
        if (tick <= lastStep) return;
        lastStep = tick;
        for(int i=0;i<Count;i++) {
            var player=players[i];
            player.WalkStart=player.WalkEnd=player.Position;
            if(mayMove!=null && !mayMove(i)) {player.Movement=new Vector2();continue;}
            if (player.LastInputTick < 0 || tick - player.LastInputTick > FreshTicks) continue;
            float speed=player.BaseSpeed;
            if(castMovement!=null) speed*=castMovement(i);
            if(tick<player.QuickstepUntil) speed*=1.25f;
            else if(tick<player.PassingNoteUntil) speed*=1.20f;
            var proposed = player.Position + player.Movement * (speed / 30f);
            player.WalkEnd=player.Position=Move(player.Position,proposed,true,Radius(i));
        }
    }
}
