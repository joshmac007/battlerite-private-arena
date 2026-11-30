// Game-mode objects and pulse hits for MatchSim.
//
// Pickups (specs/vitals.md H5, T5): health shards (MapObjects\Runes\HealthShardPickUp: HealthGain 12, PickUpRange, RespawnTime 10 s;
// sites are map data supplied by the host), soul orbs (Characters\General\EnergyShare\SoulOrb: dropped where a champion dies, picked
// by a living teammate after Delay 0.5 s within PickUpRange: HealAmount 24 + EnergyAmount) and the center orb (RiteOfBonesObject:
// CenterOrbReward split among the killer team's living members). All heals go through Vitals.PickupHeal (raises the recovery ceiling).
//
// Pulse hits: a buff that lives on its own owner (channel / aura / beam) and has a Ticks component hits on every Tick event:
// shape from its constants (Length or Range with Radius = beam line along the owner's aim; Angle + Radius = cone; Radius = circle
// around the owner); each champion inside goes through Hit() with the buff type as the hitting object, so ApplicationsFor,
// KnockbackRules, damage, heals and energy all apply exactly as for cast objects.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Components;
using DataHost.Effects;
using DataHost.Strikes;
using DataHost.Vitals;
using MathCore;

namespace DataHost.Sim
{
    /// <summary>Static map objects of an arena (Maps/&lt;guid&gt;.smo): header (version, object count n, field-name count m, value count),
    /// n type ids, n bytes (2 x field count per object), m length-prefixed field names, one byte per value (2 x field-name index), then the
    /// tagged values in object order (int32 tag: 5 Vector2, 2 Int, 4 Float, 1 no payload, 0/9 5 bytes, 10/11 9 bytes, 19 8 bytes).
    /// Parsed tags cover 18 of 22 arena files; the arenas of the v409/v410 matches parse completely.</summary>
    public sealed class MapObjectInfo { public int TypeId; public Dictionary<string, object> Fields = new Dictionary<string, object>(); public Vector2? Position { get { object v; return Fields.TryGetValue("Position", out v) && v is Vector2 ? (Vector2?)(Vector2)v : null; } } }
    public static class MapObjects
    {
        static readonly Dictionary<int, int> Sizes = new Dictionary<int, int> { { 0, 5 }, { 1, 0 }, { 2, 4 }, { 4, 4 }, { 5, 8 }, { 9, 5 }, { 10, 9 }, { 11, 9 }, { 19, 8 } };
        /// <summary>Null when the file is missing or uses a value tag the parser does not know.</summary>
        public static List<MapObjectInfo> Load(string gameRoot, string guid)
        {
            var path = System.IO.Path.Combine(gameRoot, "Battlerite", "Maps", guid + ".smo");
            if (!System.IO.File.Exists(path)) return null;
            var f = System.IO.File.ReadAllBytes(path);
            try
            {
                int n = BitConverter.ToInt32(f, 4), m = BitConverter.ToInt32(f, 8), o = 16;
                var res = new List<MapObjectInfo>();
                for (int i = 0; i < n; i++) { res.Add(new MapObjectInfo { TypeId = BitConverter.ToInt32(f, o) }); o += 4; }
                var k = new int[n]; for (int i = 0; i < n; i++) k[i] = f[o + i] / 2; o += n;
                var names = new string[m]; for (int i = 0; i < m; i++) { int L = f[o]; names[i] = System.Text.Encoding.ASCII.GetString(f, o + 1, L); o += 1 + L; }
                int tot = k.Sum(); var idx = new int[tot]; for (int i = 0; i < tot; i++) idx[i] = f[o + i] / 2; o += tot;
                int vi = 0;
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < k[i]; j++, vi++)
                    {
                        int tag = BitConverter.ToInt32(f, o); int size; if (!Sizes.TryGetValue(tag, out size)) return null;
                        object v = null;
                        if (tag == 5) v = new Vector2(BitConverter.ToSingle(f, o + 4), BitConverter.ToSingle(f, o + 8));
                        else if (tag == 2) v = BitConverter.ToInt32(f, o + 4); else if (tag == 4) v = BitConverter.ToSingle(f, o + 4);
                        o += 4 + size;
                        if (idx[vi] < names.Length) res[i].Fields[names[idx[vi]]] = v;
                    }
                return res;
            }
            catch (Exception) { return null; }
        }
    }

    public sealed class PickupSite
    {
        public Vector2 Position; public RetailType Type; public int AvailableAtMs; public float Range, Gain, EnergyGain, RespawnSeconds;
        public int Pickups;
    }

    public sealed class SoulOrbState
    {
        public Vector2 Position; public int Team, AvailableAtMs; public double Energy, Heal; public float Range; public Entity Net; public bool Taken;
    }

    public sealed partial class MatchSim
    {
        public readonly List<PickupSite> PickupSites = new List<PickupSite>();
        public readonly List<SoulOrbState> SoulOrbs = new List<SoulOrbState>();
        /// <summary>Extra pickup reach added to PickUpRange (the champion body); the gate measures it on the replays.</summary>
        public float PickupReach = 0.6f;
        /// <summary>Soul orb energy (SoulOrb.EnergyAmount01..03 = 75/50/25 by an unfitted breakpoint rule; 75 observed 8/8).</summary>
        public double SoulOrbEnergy = -1;
        public bool DropSoulOrbs = true;

        /// <summary>Add a pickup site (map data). type null = HealthShardPickUp. availableAtMs -1 = now + the spawner's SpawnTime
        /// (HealthShard 25 s: v410 first pickups 738-744 ticks after the fight start, never earlier). With CreateSpawnerOnPickup the
        /// next shard comes from a new spawner, so the respawn delay is the spawner's SpawnTime too (gaps >= ~745 ticks + walk time).</summary>
        public PickupSite AddPickupSite(Vector2 pos, RetailType type = null, int availableAtMs = -1)
        {
            type = type ?? Data.Catalog.Find("HealthShardPickUp");
            var spawner = type.TypeRef("Spawner");
            float respawn = type.Bool("CreateSpawnerOnPickup") && spawner != null ? spawner.Single("SpawnTime", 25) : type.Single("RespawnTime", 10);
            var s = new PickupSite { Position = pos, Type = type, AvailableAtMs = availableAtMs >= 0 ? availableAtMs : NowMs + (int)Math.Round(respawn * 1000), Range = type.Single("PickUpRange", 0.2f), Gain = type.Single("HealthGain", 0), EnergyGain = type.Single("EnergyGain", 0), RespawnSeconds = respawn };
            PickupSites.Add(s); return s;
        }

        /// <summary>Pickup sites from the arena's map objects (HealthShard / EnergyShard spawners): the pickup type is the PickUp row whose
        /// Spawner names the map object type. Returns the number added (0 when the map file does not parse).</summary>
        public int AddMapPickups()
        {
            var objs = MapObjects.Load(Data.Config.GameRoot, Data.Config.MapGuid); if (objs == null) return 0;
            int n = 0;
            foreach (var mo in objs)
            {
                if (!mo.Position.HasValue) continue;
                RetailType spawner; if (!Data.Catalog.TryGet(mo.TypeId, out spawner) || !spawner.Is("ShardBase")) continue;
                var pick = Data.Catalog.Types.FirstOrDefault(t => t.Is("PickUp") && t.TypeId("Spawner") == mo.TypeId); if (pick == null) continue;
                AddPickupSite(mo.Position.Value, pick); n++;
            }
            return n;
        }

        /// <summary>Center orb destroyed by team: CenterOrbReward to its living members.</summary>
        public int GrantCenterOrb(int team)
        {
            var orb = Data.Catalog.Find("RiteOfBonesObject"); if (orb == null) return 0;
            var members = Champions.Where(c => c.Team == team && !c.Dead).ToList();
            var before = members.Select(c => c.Health).ToList();
            int n = CenterOrbReward.FromRetail(orb).Apply(members.Select(c => c.V));
            for (int i = 0; i < members.Count; i++) Emit(SimEventKind.Heal, "RiteOfBonesObject", orb.Id, null, members[i], members[i].Health - before[i], "centerOrb", "GameMode");
            return n;
        }

        void DropSoulOrb(SimChampion dead)
        {
            if (!DropSoulOrbs) return;
            var t = Data.Catalog.Find("SoulOrb"); if (t == null) return;
            var o = new SoulOrbState { Position = dead.Position, Team = dead.Team, AvailableAtMs = NowMs + (int)Math.Round(t.Single("Delay", 0.5f) * 1000),
                Energy = SoulOrbEnergy >= 0 ? SoulOrbEnergy : t.Float("EnergyAmount01", 75), Heal = t.Float("HealAmount", 24), Range = t.Single("PickUpRange", 0.5f) };
            o.Net = NewEntity(t, null);
            Put(o.Net, "Position", o.Position); Put(o.Net, "Team", o.Team); Put(o.Net, "EnergyAmount", (float)o.Energy); Put(o.Net, "ServerCreateTime", NowMs / 1000f);
            SoulOrbs.Add(o);
            Emit(SimEventKind.Spawn, "SoulOrb", t.Id, dead, null, o.Energy, null, "GameMode", o.Net);
        }

        /// <summary>After character motion: shard and soul-orb pickups with post-move poses.</summary>
        void StepPickups()
        {
            foreach (var s in PickupSites)
            {
                if (NowMs < s.AvailableAtMs) continue;
                var c = Champions.Where(x => !x.Dead && V2.Dist(x.Position, s.Position) <= s.Range + PickupReach).OrderBy(x => V2.Dist(x.Position, s.Position)).FirstOrDefault();
                if (c == null) continue;
                double h = s.Gain > 0 ? c.V.PickupHeal(s.Gain) : 0; if (s.EnergyGain > 0) c.V.GainEnergy(s.EnergyGain);
                s.AvailableAtMs = NowMs + (int)Math.Round(s.RespawnSeconds * 1000); s.Pickups++;
                Emit(SimEventKind.Heal, s.Type.Name, s.Type.Id, null, c, h, s.Gain > 0 ? "shard" : "energyShard", "GameMode");
            }
            foreach (var o in SoulOrbs)
            {
                if (o.Taken || NowMs < o.AvailableAtMs) continue;
                var c = Champions.Where(x => !x.Dead && x.Team == o.Team && V2.Dist(x.Position, o.Position) <= o.Range + PickupReach).OrderBy(x => V2.Dist(x.Position, o.Position)).FirstOrDefault();
                if (c == null) continue;
                o.Taken = true;
                double h = c.V.PickupHeal(o.Heal); c.V.GainEnergy(o.Energy);
                if (o.Net != null && World != null) World.Remove(o.Net);
                Emit(SimEventKind.Heal, "SoulOrb", 0, null, c, h, "soulOrb", "GameMode");
            }
        }

        // ------------------------------------------------------------------ pulse hits
        readonly Dictionary<BuffInstance, SimObject> pulseObjects = new Dictionary<BuffInstance, SimObject>();

        /// <summary>Shape of a pulsing self-buff, or false when the buff has no hit shape (pure stat buffs).</summary>
        static bool PulseShape(RetailType t, out float radius, out float length, out float angle)
        {
            radius = 0; length = 0; angle = 0;
            // reactive buffs (Trance, DirectionalShield, DirectHitCounter) answer incoming hits; they are not pulses
            if (t.Is("Trance") || t.Is("DirectionalShield") || t.Is("DirectHitCounter")) return false;
            radius = t.Single("Radius", 0); length = t.Single("Length", 0); if (length <= 0 && t.HasConst("Range") && t.Is("Beam")) length = t.Single("Range", 0);
            angle = t.Single("Angle", 0);
            return radius > 0 || length > 0;
        }

        /// <summary>True when the Tick of buff b was handled as a pulse (self/channel buff with a hit shape).</summary>
        bool PulseTick(BuffInstance b) { return PulseHit(b); }

        // Channels without a Ticks component (replay fit, MatchGate "pulseEvidence"):
        //   Beam (AstralBeamBuff): first hit 2 ticks after the spawn, then every 250 ms (same-target Slow intervals: 8 ticks 57x, 6-7 ticks 48x)
        //   other Channeling buffs with a hit shape (PrismaticStrikeChannel life 9 -> hit +6 19/19, RetributionChannel life 4 -> hit +3 13/13):
        //   one hit at round(2/3 * round(30*Duration)) ticks after the spawn.
        readonly Dictionary<BuffInstance, int> channelPulseAt = new Dictionary<BuffInstance, int>();
        /// <summary>Beam direction: Strikes.BeamTiming turns from the cast aim toward the owner's aim at ChannelRotationSpeed.</summary>
        readonly Dictionary<BuffInstance, BeamTiming> beams = new Dictionary<BuffInstance, BeamTiming>();
        public static int BeamPulseMs = 250, BeamFirstPulseTicks = 2;
        void StepChannelPulses()
        {
            foreach (var b in Buffs.Live.ToList())
            {
                if (!b.Alive || !b.Def.Type.Is("Channeling")) continue;
                var owner = b.Owner as SimChampion; if (owner == null || b.Target != owner) continue;
                // channels with DestroyAfterDuration False (AstralBeamBuff) end with the channel: Duration after the spawn (v410 beam life 74 ticks
                // modal for Duration 2.5), earlier when the owner dies or is interrupted (the cast pipeline's ChannelEnded)
                if (!b.Def.DestroyAfterDuration && b.Duration > 0 && (NowMs / 1000.0 >= b.CreateTime + b.Duration - 0.0005 || owner.Dead)) { RemoveBuff(b); continue; }
                if (b.Def.HasTicks) continue;
                float r, l, an; if (!PulseShape(b.Def.Type, out r, out l, out an)) continue;
                int createMs = (int)Math.Round(b.CreateTime * 1000);
                if (b.Def.Type.Is("Beam"))
                {
                    BeamTiming bt; if (!beams.TryGetValue(b, out bt)) { var a0 = V2.Len(owner.CurrentPress.AimDir) > 1e-4f ? owner.CurrentPress.AimDir : owner.Aim; beams[b] = bt = new BeamTiming(b.Def.Type, (float)b.Duration, a0, createMs); }
                    bt.Tick(NowMs, owner.Aim);
                }
                int at;
                if (!channelPulseAt.TryGetValue(b, out at))
                {
                    int lifeTicks = (int)Math.Round(30 * b.Duration);
                    at = b.Def.Type.Is("Beam") ? createMs + (int)Math.Round(BeamFirstPulseTicks * 1000 / 30.0) : createMs + (int)Math.Round(Math.Round(lifeTicks * 2.0 / 3.0) * 1000 / 30.0);
                    channelPulseAt[b] = at;
                }
                if (at < 0 || NowMs + 16 < at) continue;
                PulseHit(b);
                channelPulseAt[b] = b.Def.Type.Is("Beam") ? at + BeamPulseMs : -1;
            }
            foreach (var k in channelPulseAt.Keys.Where(x => !x.Alive).ToList()) channelPulseAt.Remove(k);
            foreach (var k in beams.Keys.Where(x => !x.Alive).ToList()) beams.Remove(k);
        }

        bool PulseHit(BuffInstance b)
        {
            var owner = b.Owner as SimChampion; if (owner == null || b.Target != owner) return false;
            if (KitOwnsBuff(b)) { Gap("pulseSkippedKitOwned:" + b.Def.Name); return true; }   // the kit script hits (RetributionChannel: 210 doubled knockbacks in v409)
            float radius, length, angle; if (!PulseShape(b.Def.Type, out radius, out length, out angle)) return false;
            SimObject po;
            if (!pulseObjects.TryGetValue(b, out po))
                pulseObjects[b] = po = new SimObject { Kind = ObjKind.Buff, Type = b.Def.Type, Eff = owner.Loadout.Effective(b.Def.Type), Owner = owner, AbilityType = b.AbilityType, Category = "Pulse", SpawnMs = NowMs, Buff = b };
            Gap("pulse:" + b.Def.Name);
            var at = owner.Position; var dir = owner.Aim;
            BeamTiming beam; if (beams.TryGetValue(b, out beam)) dir = beam.Direction;
            foreach (var c in Champions)
            {
                if (c == owner || c.Dead || c.IsUnHitable) continue;
                var p = c.PrevPosition; bool inside;
                if (length > 0) inside = RetailGeometry.ThickLine(p, c.SpellRadius, at, at + dir * length, Math.Max(radius, 0.01f), false);
                else if (angle > 0) inside = RetailGeometry.Cone(at, radius, dir, angle, p, c.SpellRadius);
                else inside = RetailGeometry.Circle(at, radius, p, c.SpellRadius);
                if (!inside) continue;
                Hit(po, c, at, c.Team == owner.Team ? Relation.Allies : Relation.Enemies);
            }
            return true;
        }
    }
}
