using System;
using System.Collections.Generic;
using MathCore;
using Point=StockBakkoCombat.Point;

internal sealed partial class TeamArenaWorld
{
    internal sealed class RadiantWave
    {
        public int Owner,Count;
        public Point Aim;
        // The five overlapping rays at v410 tick 8930 applied one hit to Ashka.
        public readonly HashSet<int> Targets=new HashSet<int>();
    }
    internal sealed class RadiantRay
    {
        public RadiantWave Wave;
        public int Source;
        public double StartSeconds,Travel,Prior;
        public Point Origin,Heading;
        public int? LastTarget;
    }
    readonly List<RadiantWave> queuedWaves=new List<RadiantWave>();
    readonly List<RadiantRay> radiantRays=new List<RadiantRay>();
    int[] radiantBlindUntil;
    internal event Action<int,int,Point,Point> RadiantRayLaunched;
    internal event Action<RadiantRay> RadiantProjectileCreated;
    internal event Action<RadiantRay,StockBakkoDefense.Reflect,double> RadiantProjectileReflected;
    internal event Action<RadiantRay,double> RadiantProjectileRemoved;
    internal event Action RadiantWavesReset;
    internal float RadiantVisionFraction(int seat,int tick){
        return tick<radiantBlindUntil[seat]?(float)(1-radiantRules.VisionReduction):1f;
    }
    void ResetRadiantWaves(){
        queuedWaves.Clear();radiantRays.Clear();radiantBlindUntil=new int[teams.Length];
        if(RadiantWavesReset!=null)RadiantWavesReset();
    }
    void QueueRadiantWave(int owner,int charges,Vector2 direction){
        int count=charges>=radiantRules.FullCharges?radiantRules.FullCount:
            charges>=radiantRules.MediumCharges?radiantRules.MediumCount:1;
        queuedWaves.Add(new RadiantWave{Owner=owner,Count=count,Aim=FromNative(direction)});
    }
    void LaunchRadiantWave(RadiantWave wave,int tick,double seconds){
        var origin=FromNative(Movement.OriginForPeer(wave.Owner));
        double width=radiantRules.WaveAngle*wave.Count*Math.PI/180;
        for(int i=0;i<wave.Count;i++){
            double angle=wave.Count==1?0:width*((double)i/(wave.Count-1)-.5);
            double cos=Math.Cos(angle),sin=Math.Sin(angle);
            var heading=new Point(wave.Aim.X*cos-wave.Aim.Y*sin,wave.Aim.X*sin+wave.Aim.Y*cos);
            var ray=new RadiantRay{Source=wave.Owner,Origin=origin,Heading=heading,StartSeconds=seconds,Wave=wave};
            radiantRays.Add(ray);
            if(RadiantProjectileCreated!=null)RadiantProjectileCreated(ray);
            if(RadiantRayLaunched!=null)RadiantRayLaunched(wave.Owner,tick,origin,heading);
        }
    }
    void AdvanceRadiantWaves(int tick,double seconds){
        foreach(var wave in queuedWaves)LaunchRadiantWave(wave,tick,seconds);
        queuedWaves.Clear();
        for(int i=radiantRays.Count-1;i>=0;i--)
            if(AdvanceRadiantRay(radiantRays[i],tick,seconds)){
                var ray=radiantRays[i];
                if(RadiantProjectileRemoved!=null)RadiantProjectileRemoved(ray,seconds-ray.StartSeconds);
                radiantRays.RemoveAt(i);
            }
    }
    bool AdvanceRadiantRay(RadiantRay ray,int tick,double seconds){
        double end=Math.Min(radiantRules.Range-ray.Prior,(seconds-ray.StartSeconds)*radiantRules.Speed);
        double span=end-ray.Travel;
        if(span<=0)return ray.Prior+end>=radiantRules.Range;
        var start=ray.Origin+ray.Heading*ray.Travel;
        double wall=Combat.Terrain(start,ray.Heading,span);
        var shield=ProbeShields(ray.Source,start,ray.Heading,span,radiantRules.Radius);
        bool blocked=shield!=null && shield.Along<wall;
        for(int target=0;target<teams.Length;target++){
            if(teams[ray.Source]==teams[target] || !IsAlive(target) || Untargetable(target))continue;
            int key=ray.Source*teams.Length+target;
            if(ray.Wave.Targets.Contains(key))continue;
            double contact=StockBakkoDefense.Contact(start,ray.Heading,span,Combat[target].Radius+radiantRules.Radius,
                FromNative(Movement.OriginForPeer(target)));
            if(double.IsInfinity(contact) || contact>=wall || blocked && contact>=shield.Along)continue;
            ray.Wave.Targets.Add(key);
            ray.LastTarget=target;
            RadiantWaveHit(ray.Source,target,ray.Heading,tick);
        }
        if(blocked){
            if(shield.OnContact!=null)shield.OnContact();
            if(shield.Absorb!=null){shield.Absorb();return true;}
            if(RadiantProjectileReflected!=null)RadiantProjectileReflected(ray,shield,seconds-ray.StartSeconds);
            ray.Prior+=ray.Travel+shield.Along;ray.Travel=0;ray.Origin=shield.Start;
            ray.Heading=shield.Heading;ray.Source=shield.Peer;ray.StartSeconds=seconds;
            return ray.Prior>=radiantRules.Range;
        }
        ray.Travel=end;
        return wall<=span || ray.Prior+end>=radiantRules.Range;
    }
    void RadiantWaveHit(int owner,int target,Point direction,int tick){
        ApplyHit(owner,target,radiantRules.Damage,true,radiantRules.Projectile);
        Vitals.GainEnergy(owner,radiantRules.Energy);
        if(!IsAlive(target))return;
        radiantBlindUntil[target]=Math.Max(radiantBlindUntil[target],tick+LeapTicks(radiantRules.BlindDuration));
        if(AshkaStatus!=null){
            var position=Movement.OriginForPeer(target);
            AshkaStatus(owner,target,radiantRules.HitMarker,radiantRules.Ability,radiantRules.MarkerDuration,position);
            AshkaStatus(owner,target,radiantRules.Blind,radiantRules.Ability,radiantRules.BlindDuration,position);
        }
        AshkaKnockback(owner,target,ToNative(direction),radiantRules.Push,radiantRules.Ability,radiantRules.PushRange,radiantRules.PushDuration);
    }
}
