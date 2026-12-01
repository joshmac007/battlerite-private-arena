// Kit host for MatchSim (Kits/HOST-CONTRACT.md): runs the per-object scripts registered in the shared DataHost.KitApi KitRegistry and
// applies the KitEffect records they emit with the sim's own libraries (Vitals, BuffSystem, Displacement, cast pipeline).
//   Hooks: OnSpawn (buffs created by a tick's effects run theirs after the emitting script's effects are applied), OnTick before characters
//   move, OnHit instead of the generic hit, OnMoved after motion, OnRemoved with KitRemoveReason names, OnNegated when a direct hit meets a
//   counter buff, OnHolderHit after a direct hit lands on the buff's holder.
//   Queries (IKitWorld): TryCharacter (Vitals), Objects / TryObject (kit objects, scripted buffs and plain objects wrapped once with their
//   synced state), IsCountering (the host's own counter rule), BuffsOn with Stacks.
//   Effects: Damage, Heal, Energy (ScaleByHealed / ScaleByHealed:i:g scaled by the effective heal of the same cause), Shield, ApplyBuff
//   (Stacks, Amount seeds the primary magnitude, Payload), RemoveBuff, Knockback (Payload LerpFactor), Spawn (Payload), RemoveSelf, SwapAbility,
//   ReduceCooldown (legacy "ChargeProgress:" notes mapped), ExtendBuff (cap / Refresh), ModifyState, ChargeProgress, EnergyCost.
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Cast;
using DataHost.Components;
using DataHost.Effects;
using DataHost.Kits;
using DataHost.Movement;
using DataHost.Vitals;
using MathCore;

namespace DataHost.Sim
{
    public sealed partial class MatchSim
    {
        sealed class KitHost : IKitContext, IKitWorld
        {
            readonly MatchSim sim; public readonly List<KitEffect> Out = new List<KitEffect>();
            internal MatchSim Sim { get { return sim; } }
            public KitHost(MatchSim s) { sim = s; }
            public int NowMillis { get { return sim.NowMs; } }
            public IReadOnlyList<CharacterView> Characters { get { return sim.views; } }
            public bool SweepMap(Vector2 a, Vector2 b, float r, int f, out MapHit hit) { return sim.SweepMap(a, b, r, f, out hit); }
            public RetailCatalog Catalog { get { return sim.Data.Catalog; } }
            public bool HasRite(EntityId champion, int riteTypeId) { var c = sim.ChampionOf(champion); return c != null && c.Loadout.Has(riteTypeId); }
            public IEnumerable<KitBuffView> BuffsOn(EntityId target)
            {
                var c = sim.ChampionOf(target); if (c == null) yield break;
                foreach (var b in sim.Buffs.On(c).ToList())
                {
                    SimObject o; sim.buffObjects.TryGetValue(b, out o);
                    var ow = b.Owner as SimChampion;
                    yield return new KitBuffView { Id = o != null ? o.Id : default(EntityId), Owner = ow != null ? sim.IdOf(ow) : default(EntityId), Target = target, TypeId = b.Def.Id,
                        CreateMillis = (int)Math.Round(b.CreateTime * 1000), Duration = (float)b.Duration, Stacks = Math.Max(1, b.Stacks) };
                }
            }
            public bool TryPosition(EntityId id, out Vector2 pos) { var c = sim.ChampionOf(id); pos = c != null ? c.Position : default(Vector2); return c != null; }
            public Vector2? AimOf(EntityId champion) { var c = sim.ChampionOf(champion); return c == null ? (Vector2?)null : c.Aim; }
            public int FrameMillis { get { return sim.frameMs; } }
            public void Emit(KitEffect e) { Out.Add(e); }
            // ---- IKitWorld
            public bool TryCharacter(EntityId id, out KitCharacterInfo info)
            {
                var c = sim.ChampionOf(id); info = default(KitCharacterInfo); if (c == null) return false;
                info = new KitCharacterInfo { Id = id, TypeId = c.Type.Id, Team = c.Team, Health = (float)c.V.Health, MaxHealth = (float)c.V.MaxHealth, MaxRecoveryHealth = (float)c.V.MaxRecoveryHealth,
                    Shield = (float)c.V.Shield, Energy = (float)c.V.Energy, IsDead = c.Dead };
                return true;
            }
            public IEnumerable<KitObject> Objects(EntityId owner, EntityId target, int typeId)
            {
                foreach (var ko in sim.ScriptVisibleObjects())
                {
                    if (!owner.IsNone && ko.Owner != owner) continue;
                    if (!target.IsNone && ko.Target != target) continue;
                    if (typeId != 0 && ko.Type.Id != typeId) continue;
                    yield return ko;
                }
            }
            public bool TryObject(EntityId id, out KitObject obj) { obj = sim.ScriptVisibleObjects().FirstOrDefault(x => x.Id == id); return obj != null; }
            public bool IsCountering(EntityId target, EntityId attacker, int sourceType)
            {
                var t = sim.ChampionOf(target); if (t == null) return false;
                return sim.CounterBuff(t, sim.ChampionOf(attacker)) != null;
            }
        }

        internal static readonly Func<IKitContext, EntityId, int> KitCastingAbility = (ctx, id) =>
        {
            var h = ctx as KitHost;
            var c = h == null ? null : h.Sim.ChampionOf(id);
            return c != null && c.Fields.IsCasting ? c.Fields.CastingAbilityType : 0;
        };
        internal static readonly Func<IKitContext, EntityId, int> KitCastingAbilityNow = (ctx, id) => 0;

        KitHost kitHost;
        /// <summary>Timed shields from kit effects (FireWard): the unabsorbed part is removed when the shield's duration ends.</summary>
        readonly List<KeyValuePair<SimChampion, double[]>> shieldExpiry = new List<KeyValuePair<SimChampion, double[]>>();
        /// <summary>Shields granted by a scripted buff (FireWardBuff): the unabsorbed part leaves with the buff.</summary>
        readonly Dictionary<BuffInstance, KeyValuePair<SimChampion, double>> shieldByBuff = new Dictionary<BuffInstance, KeyValuePair<SimChampion, double>>();
        void StepShields()
        {
            for (int i = shieldExpiry.Count - 1; i >= 0; i--)
            {
                var kv = shieldExpiry[i]; if (NowMs + 0.5 < kv.Value[1]) continue;
                shieldExpiry.RemoveAt(i);
                double left = Math.Min(kv.Value[0], kv.Key.V.Shield); kv.Key.V.SetShield(kv.Key.V.Shield - left);
            }
        }
        readonly Dictionary<SimObject, KitObject> kitObjects = new Dictionary<SimObject, KitObject>();
        readonly Dictionary<BuffInstance, KeyValuePair<SimObject, KitObject>> kitBuffs = new Dictionary<BuffInstance, KeyValuePair<SimObject, KitObject>>();
        /// <summary>Plain (unscripted) objects and buffs as scripts see them; one wrapper per object so Scratch persists.</summary>
        readonly Dictionary<object, KitObject> wrappers = new Dictionary<object, KitObject>();
        KitHost Ctx { get { return kitHost ?? (kitHost = new KitHost(this)); } }

        KitObject NewKitObject(SimObject o, object component)
        {
            var ko = new KitObject { Type = o.Type, Id = o.Id, Owner = o.Owner != null ? IdOf(o.Owner) : default(EntityId), Target = o.Target != null ? IdOf(o.Target) : default(EntityId),
                Team = o.Owner != null ? o.Owner.Team : 0, SpawnMillis = o.SpawnMs, AbilityType = o.AbilityType, State = StateBag.FromDefaults(o.Type), Component = component };
            if (o.Buff != null) { ko.State["Duration"] = (float)o.Buff.Duration; ko.State["Stacks"] = o.Buff.Stacks; if (o.Buff.Def.Type.Is("Slow")) ko.State["SlowFactor"] = (float)o.Buff.SlowFactor; }
            // KitApi: State = type defaults + the synced spawn fields (Spawn writes them before KitSpawn)
            if (o.Net != null)
                foreach (var f in new[] { "Position", "StartPosition", "SpawnPosition", "TargetPosition", "Direction", "AimDirection", "Range", "Duration", "LifeTime", "Radius", "SlowFactor", "Stacks", "TargetHit", "FiredFrom", "LastTargetHit", "OneWayTrip" })
                {
                    if (!o.Net.Has(f)) continue;
                    try
                    {
                        var v = o.Net.Get(f);
                        switch (v.Type)
                        {
                            case Gameplay.GameValueType.Float: { float x = v; ko.State[f] = x; break; }
                            case Gameplay.GameValueType.Int: { int x = v; ko.State[f] = x; break; }
                            case Gameplay.GameValueType.Vector2: { Vector2 x = v; ko.State[f] = x; break; }
                            case Gameplay.GameValueType.Bool: { bool x = v; ko.State[f] = x; break; }
                            case Gameplay.GameValueType.GameObjectId: { Gameplay.GameObjects.GameObjectId g = v; if (g.Index != 0) ko.State[f] = new EntityId((int)g.Index, g.Generation); break; }
                        }
                    }
                    catch (Exception) { }
                }
            else if (o.Kind == ObjKind.Displacement && o.Target != null && o.Target.Motion.Active != null)
            {
                var d = o.Target.Motion.Active;
                ko.State["StartPosition"] = d.StartPosition; ko.State["TargetPosition"] = d.TargetPosition;
                ko.State["Direction"] = d.Direction; ko.State["Duration"] = d.Duration; ko.State["OneWayTrip"] = d.OneWayTrip;
            }
            if (o.P != null) ko.State["Position"] = o.P.Position;
            if (o.D != null) { ko.State["StartPosition"] = o.D.StartPosition; ko.State["TargetPosition"] = o.D.TargetPosition; ko.State["Direction"] = o.D.Direction; }
            return ko;
        }

        IEnumerable<KitObject> ScriptVisibleObjects()
        {
            foreach (var kv in kitObjects) if (!kv.Key.Dead) yield return kv.Value;
            foreach (var kv in kitBuffs) if (kv.Key.Alive) yield return kv.Value.Value;
            foreach (var o in Objects) if (!o.Dead && !kitObjects.ContainsKey(o)) yield return Wrap(o, o);
            foreach (var kv in buffObjects.ToList()) if (kv.Key.Alive && !kitBuffs.ContainsKey(kv.Key)) yield return Wrap(kv.Key, kv.Value);
            foreach (var k in wrappers.Keys.Where(k => k is SimObject ? ((SimObject)k).Dead : k is BuffInstance && !((BuffInstance)k).Alive).ToList()) wrappers.Remove(k);
        }
        KitObject Wrap(object key, SimObject o)
        {
            KitObject ko; if (wrappers.TryGetValue(key, out ko)) { if (o.Buff != null) ko.State["Duration"] = (float)o.Buff.Duration; return ko; }
            ko = NewKitObject(o, (object)o.P ?? (object)o.M ?? (object)o.T ?? (object)o.A ?? (object)o.B ?? (object)o.Buff);
            wrappers[key] = ko; return ko;
        }

        // ------------------------------------------------------------------ counters
        /// <summary>The counter / negate buff on target that stops a direct hit by attacker (v410 Thorn kit evidence: buffs declaring the Triggered
        /// state, Trance, DirectHitCounter; DirectionalShield only when the attacker is inside its Angle around the holder's aim).</summary>
        BuffInstance CounterBuff(SimChampion target, SimChampion attacker)
        {
            foreach (var b in Buffs.On(target))
            {
                var t = b.Def.Type; RetailState st;
                bool counter = t.Is("Trance") || t.Is("DirectHitCounter") || t.TryState("Triggered", out st);
                if (t.Is("DirectionalShield"))
                {
                    if (attacker == null) continue;
                    var to = attacker.Position - target.Position; float half = t.Single("Angle", 180) / 2;
                    if (V2.Len(to) < 1e-4f || DataHost.Strikes.RetailGeometry.AngleDeg(target.Aim, to) <= half) return b;
                    continue;
                }
                if (counter) return b;
            }
            return null;
        }
        static bool IsDirectHit(SimObject o)
        {
            return o.Kind == ObjKind.Projectile || o.Kind == ObjKind.Melee || (o.Kind == ObjKind.Displacement && o.Category != "Knockback") || o.Type.Bool("IsMeleeAttack");
        }
        KitHitInfo HitInfo(SimObject o, double amount, Vector2 at)
        {
            return new KitHitInfo { Source = o.Owner != null ? IdOf(o.Owner) : default(EntityId), SourceObject = o.Id, SourceType = o.Type.Id, AbilityType = o.AbilityType, Amount = (float)amount,
                IsMelee = o.Kind == ObjKind.Melee || o.Type.Bool("IsMeleeAttack"), IsProjectile = o.Kind == ObjKind.Projectile, IsArea = o.Kind == ObjKind.Area || o.Kind == ObjKind.PBAoE || o.Kind == ObjKind.Throw, At = at };
        }
        CharacterView ViewOf(SimChampion c) { var id = c == null ? default(EntityId) : IdOf(c); return views.FirstOrDefault(v => v.Id == id); }

        /// <summary>Direct hit stopped by a counter buff: the buff's script gets OnNegated (else the hit is simply dropped), and
        /// counter/shield-gated recast windows (TimeBenderBuff on projectile negate, Parry+RiposteUpgrade on direct hit negate, etc.) open.</summary>
        void Negate(BuffInstance counter, SimObject o, SimChampion target, Vector2 at)
        {
            Gap("negated:" + counter.Def.Name + "<-" + o.Type.Name);
            Emit(SimEventKind.Hit, o.Type.Name, o.Type.Id, o.Owner, target, 0, "negated:" + counter.Def.Name);
            if (target != null && !target.Dead)
            {
                var ct = counter.Def.Type;
                bool isDirShield = ct.Is("DirectionalShield");
                // DirectionalShield recasts (TimeBenderBuff: 63/63 with enemy projectile removal, 63/63 single recast per buff) open once on a projectile negate.
                if (!isDirShield || o.Kind == ObjKind.Projectile)
                {
                    var ownSpec = RecastSpec.FromObject(ct, counter.AbilityType);
                    if (ownSpec != null && ownSpec.Trigger == RecastTrigger.Counter && ownSpec.BuffType != 0 && counterRecastOpened.Add(counter))
                    {
                        target.Cast.OpenRecastWindow(ownSpec, Tick, null, 0, NowMs);
                        DrainCastEvents(target);
                    }
                    foreach (var g in target.Cast.RecastGrants)
                    {
                        if (g.Trigger != RecastTrigger.Counter) continue;
                        bool match = counter.AbilityType == g.SourceAbility;
                        if (!match && counter.AbilityType != 0) { RetailType at2; if (Data.Catalog.TryGet(counter.AbilityType, out at2) && at2.Is(g.SourceAbility)) match = true; }
                        if (!match) continue;
                        if (g.MinDuration > 0)
                        {
                            // RiposteUpgrade on Parry: each negated hit opens/refreshes RecastBuff with Duration = Parry remaining + MinRecastAbilityDuration (0.5 s)
                            double rem = Math.Max(0, counter.Duration - counter.Age(NowMs / 1000.0)) + g.MinDuration;
                            target.Cast.OpenRecastWindow(g, Tick, rem, 0, NowMs);
                            DrainCastEvents(target);
                        }
                        else if (counterRecastOpened.Add(counter))
                        {
                            target.Cast.OpenRecastWindow(g, Tick, null, 0, NowMs);
                            DrainCastEvents(target);
                        }
                    }
                }
            }
            KeyValuePair<SimObject, KitObject> kv;
            if (kitBuffs.TryGetValue(counter, out kv)) { KitRegistry.Get(counter.Def.Id).OnNegated(Ctx, kv.Value, ViewOf(o.Owner), HitInfo(o, SafeF(o.Eff, "Damage", 0), at)); Flush(kv.Key, counter); }
        }
        /// <summary>After a direct hit lands: OnHolderHit on every scripted buff the target holds.</summary>
        void HolderHit(SimChampion target, SimChampion attacker, SimObject o, double dealt, Vector2 at)
        {
            if (target == null || attacker == null || target == attacker) return;
            foreach (var b in Buffs.On(target).ToList())
            {
                KeyValuePair<SimObject, KitObject> kv; if (!kitBuffs.TryGetValue(b, out kv)) continue;
                KitRegistry.Get(b.Def.Id).OnHolderHit(Ctx, kv.Value, ViewOf(attacker), HitInfo(o, dealt, at)); Flush(kv.Key, b);
            }
        }

        // ------------------------------------------------------------------ hooks
        void KitSpawn(SimObject o, Vector2? origin = null, Vector2? aim = null, Vector2? cursor = null)
        {
            var script = KitRegistry.Get(o.Type.Id); if (script == null) return;
            var ko = NewKitObject(o, (object)o.P ?? (object)o.M ?? (object)o.T ?? (object)o.A ?? (object)o.B ?? (object)o.D);
            if (o.Silent && origin.HasValue) ko.State["Position"] = origin.Value;
            if (o.Silent && aim.HasValue) ko.State["Direction"] = aim.Value;
            if (cursor.HasValue) ko.State["AimPoint"] = cursor.Value;
            kitObjects[o] = ko;
            Gap("kitScript:" + o.Type.Name);
            script.OnSpawn(Ctx, ko); Flush(o, null);
        }
        void KitTick(SimObject o)
        {
            KitObject ko; if (!kitObjects.TryGetValue(o, out ko)) return;
            KitRegistry.Get(o.Type.Id).OnTick(Ctx, ko); Flush(o, null);
        }
        /// <summary>True when a kit script resolved the hit (the generic hit is skipped).</summary>
        bool KitHit(SimObject o, SimChampion target, Vector2 at)
        {
            KitObject ko; if (!kitObjects.TryGetValue(o, out ko)) return false;
            KitRegistry.Get(o.Type.Id).OnHit(Ctx, ko, ViewOf(target), at); Flush(o, null);
            return true;
        }
        /// <summary>KitRemoveReason for a host reason (HOST-CONTRACT removal table).</summary>
        static string MapReason(string why)
        {
            switch (why)
            {
                case null: case "removed": return KitRemoveReason.Removed;
                case "lifetime": case "LifeTimeEnd": case "Expired": return KitRemoveReason.Duration;
                case "TicksDone": return KitRemoveReason.LastTick;
                case "Hit": return KitRemoveReason.Hit;
                case "Wall": return KitRemoveReason.Wall;
                case "RangeEnd": case "Pierce": return KitRemoveReason.RangeEnd;
                case "landed": case "displacementEnd": return KitRemoveReason.Landed;
                case "replaced": case "Replaced": return KitRemoveReason.Replaced;
                case "Dispelled": return KitRemoveReason.Dispelled;
                case "TargetDied": return KitRemoveReason.TargetGone;
                case "DamageBreak": return KitRemoveReason.Broken;
                case "External": return KitRemoveReason.Removed;
                case "consumed": return KitRemoveReason.Consumed;
                case "interrupted": return KitRemoveReason.Interrupted;
                case "displacement:Expired": return KitRemoveReason.Duration;
                case "displacement:Replaced": return KitRemoveReason.Replaced;
                case "displacement:Hit": return KitRemoveReason.Hit;
            }
            if (why.StartsWith("displacement", StringComparison.Ordinal)) return KitRemoveReason.Landed;
            return why;   // RemoveSelf notes and kit-specific names pass through
        }
        void KitRemoved(SimObject o, string why)
        {
            KitObject ko; if (!kitObjects.TryGetValue(o, out ko)) return;
            kitObjects.Remove(o);
            if (o.D != null) { ko.State["StartPosition"] = o.D.StartPosition; ko.State["TargetPosition"] = o.D.TargetPosition; ko.State["Direction"] = o.D.Direction; }
            KitRegistry.Get(o.Type.Id).OnRemoved(Ctx, ko, MapReason(why)); Flush(o, null);
        }
        void KitMoved()
        {
            foreach (var kv in kitObjects.ToList()) { if (kv.Key.Dead) continue; KitRegistry.Get(kv.Key.Type.Id).OnMoved(Ctx, kv.Value); Flush(kv.Key, null); }
            foreach (var kv in kitBuffs.ToList()) { if (!kv.Key.Alive) continue; KitRegistry.Get(kv.Key.Def.Id).OnMoved(Ctx, kv.Value.Value); Flush(kv.Value.Key, kv.Key); }
        }
        bool KitOwnsBuff(BuffInstance b) { return kitBuffs.ContainsKey(b); }
        readonly List<BuffInstance> pendingBuffSpawns = new List<BuffInstance>();
        int flushDepth;
        void KitBuffSpawned(BuffInstance b, SimObject o, Vector2? spawnPos = null, Vector2? aimDir = null)
        {
            var script = KitRegistry.Get(b.Def.Id); if (script == null) return;
            var ko = NewKitObject(o, b);
            if (spawnPos.HasValue) { ko.State["SpawnPosition"] = spawnPos.Value; ko.State["Position"] = spawnPos.Value; }
            if (aimDir.HasValue && V2.Len(aimDir.Value) > 1e-4f) ko.State["AimDirection"] = V2.Norm(aimDir.Value);
            kitBuffs[b] = new KeyValuePair<SimObject, KitObject>(o, ko);
            Gap("kitScript:" + b.Def.Name);
            if (flushDepth > 0) { pendingBuffSpawns.Add(b); return; }   // OnSpawn after the emitting script's effects are all applied
            script.OnSpawn(Ctx, ko); Flush(o, b);
        }
        void KitTickBuffs()
        {
            foreach (var kv in kitBuffs.ToList())
            {
                if (!kv.Key.Alive) continue;
                KitRegistry.Get(kv.Key.Def.Id).OnTick(Ctx, kv.Value.Value);
                Flush(kv.Value.Key, kv.Key);
                if (kv.Key.Alive && kv.Key.Def.MaxSlow > 0 && kv.Value.Value.State.Has("PredictedFrostFactor"))
                {
                    float ff = kv.Value.Value.State.Float("PredictedFrostFactor");
                    Put(kv.Value.Key.Net, "FrostFactor", ff);
                    Buffs.SetSlowFactor(kv.Key, kv.Key.Def.FrostSlowFor(ff));
                }
            }
        }
        void KitBuffRemoved(BuffInstance b, string why)
        {
            KeyValuePair<SimObject, KitObject> kv; if (!kitBuffs.TryGetValue(b, out kv)) return;
            kitBuffs.Remove(b);
            KitRegistry.Get(b.Def.Id).OnRemoved(Ctx, kv.Value, MapReason(why)); Flush(kv.Key, null);
            KeyValuePair<SimChampion, double> sh;
            if (shieldByBuff.TryGetValue(b, out sh)) { shieldByBuff.Remove(b); double left = Math.Min(sh.Value, sh.Key.V.Shield); sh.Key.V.SetShield(sh.Key.V.Shield - left); }
        }

        // ------------------------------------------------------------------ effects
        BuffInstance BuffById(EntityId id) { foreach (var kv in buffObjects) if (kv.Value.Id == id && kv.Key.Alive) return kv.Key; return null; }
        SimObject ObjectById(EntityId id) { foreach (var o in Objects) if (o.Id == id && !o.Dead) return o; foreach (var kv in buffObjects) if (kv.Value.Id == id && kv.Key.Alive) return kv.Value; return null; }
        KitObject KitObjectOf(SimObject o)
        {
            if (o == null) return null; KitObject ko;
            if (kitObjects.TryGetValue(o, out ko)) return ko;
            if (o.Buff != null) { KeyValuePair<SimObject, KitObject> kv; if (kitBuffs.TryGetValue(o.Buff, out kv)) return kv.Value; return Wrap(o.Buff, o); }
            return Wrap(o, o);
        }
        void ApplyPayload(SimObject target, StateBag payload, string what)
        {
            if (payload == null || target == null) return;
            var ko = KitObjectOf(target);
            foreach (var kv in payload.All)
            {
                object v = kv.Value;
                if (v is EntityId) { var id = (EntityId)v; var ch = ChampionOf(id); var so = ch == null ? ObjectById(id) : null; v = ch != null ? ch.Net : so != null ? so.Net : null; }   // GameObjectId fields
                else if (!(v is Vector2) && !(v is bool) && !(v is Entity)) { if (v is IConvertible) v = Convert.ToSingle(v); else v = null; }
                if (v != null && target.Net != null && target.Net.Has(kv.Key)) Put(target.Net, kv.Key, v);
                else Gap("payloadField:" + what + "." + kv.Key);
                if (ko != null) ko.State[kv.Key] = kv.Value;
            }
        }

        /// <summary>Apply the effect records a script emitted (cause = its object; buff = its buff instance when the object is a buff).</summary>
        void Flush(SimObject cause, BuffInstance buff)
        {
            if (Ctx.Out.Count == 0) { if (flushDepth == 0) DrainPendingSpawns(); return; }
            // energy scaled by heals goes last so the heals of the same cause are known
            var list = Ctx.Out.Where(x => !(x.Kind == KitEffectKind.Energy && x.Note != null && x.Note.StartsWith("ScaleByHealed"))).Concat(Ctx.Out.Where(x => x.Kind == KitEffectKind.Energy && x.Note != null && x.Note.StartsWith("ScaleByHealed"))).ToList();
            Ctx.Out.Clear();
            flushDepth++;
            bool ownMods = KitsWithOwnModifiers.Contains(KitNameOf(cause, buff));
            var healedByCause = new Dictionary<EntityId, double>(); var healedByCauseTarget = new Dictionary<string, double>();
            foreach (var e0 in list)
            {
                var e = e0;
                if (e.Kind == KitEffectKind.ReduceCooldown && e.Note != null && e.Note.StartsWith("ChargeProgress:")) { e.Kind = KitEffectKind.ChargeProgress; e.Note = null; }   // legacy Sirius encoding
                if (e.Kind == KitEffectKind.Energy && e.Amount < 0) { e.Kind = KitEffectKind.EnergyCost; e.Amount = -e.Amount; }
                var src = ChampionOf(e.Source) ?? (cause != null ? cause.Owner : null);
                var tgt = ChampionOf(e.Target);
                RetailType type = null; if (e.TypeId != 0) Data.Catalog.TryGet(e.TypeId, out type);
                Gap("kitEffect:" + e.Kind);
                switch (e.Kind)
                {
                    case KitEffectKind.Damage:
                        if (tgt != null)
                        {
                            bool periodic = e.Note == "tick" || buff != null;
                            double dealt = DealDamage(tgt, e.Amount, periodic ? DamageKind.Periodic : DamageKind.Direct, src, cause != null ? (object)cause.Type : null, e.AbilityType, 0, cause != null ? cause.Type.Name : "kit", e.Note, !ownMods);
                            if (src != null) src.Cast.NotifyHit(e.AbilityType, Tick, 1);
                            if (!periodic && cause != null && buff == null) HolderHit(tgt, src, cause, dealt, tgt.PrevPosition);
                        }
                        break;
                    case KitEffectKind.Heal:
                        if (tgt != null)
                        {
                            var h = HealChampion(tgt, e.Amount, src, !ownMods); Emit(SimEventKind.Heal, cause != null ? cause.Type.Name : "kit", 0, src, tgt, h, e.Note);
                            // SelfHealing on a hit (TrickShotScript Note="self") does not grant ScaleByHealed energy (ZanderGate: only the "card" ally heal scales EnergyGain).
                            if (e.Note != "self") { double v; healedByCause.TryGetValue(e.Cause, out v); healedByCause[e.Cause] = v + h; }
                            { double v; string k = e.Cause + "|" + e.Target; healedByCauseTarget.TryGetValue(k, out v); healedByCauseTarget[k] = v + h; }
                        }
                        break;
                    case KitEffectKind.Energy:
                        if (tgt != null)
                        {
                            double amount = e.Amount;
                            if (e.Note != null && e.Note.StartsWith("ScaleByHealed") && e.Duration > 0)
                            {   // floor(EnergyGain x effective heal / nominal heal) (Lucie, Poloma, Sirius, Zander, Ulric gates)
                                double healed = 0; var parts = e.Note.Split(':');
                                if (parts.Length == 3) healedByCauseTarget.TryGetValue(e.Cause + "|" + new EntityId(int.Parse(parts[1]), int.Parse(parts[2])), out healed);
                                else if (!healedByCause.TryGetValue(e.Cause, out healed)) healed = e.Duration;
                                amount = Math.Floor(amount * healed / e.Duration + 1e-6);
                            }
                            tgt.V.GainEnergy(amount);
                        }
                        break;
                    case KitEffectKind.EnergyCost: if (tgt != null) tgt.V.DrainEnergy(e.Amount); break;
                    case KitEffectKind.Shield:
                        if (tgt != null) { tgt.V.AddShield(e.Amount); if (buff != null) shieldByBuff[buff] = new KeyValuePair<SimChampion, double>(tgt, e.Amount); else if (e.Duration > 0) shieldExpiry.Add(new KeyValuePair<SimChampion, double[]>(tgt, new double[] { e.Amount, NowMs + e.Duration * 1000 })); }
                        break;
                    case KitEffectKind.ApplyBuff:
                        if (type != null && src != null)
                        {
                            int ab = e.AbilityType != 0 ? e.AbilityType : (cause != null ? cause.AbilityType : 0);
                            if (tgt != null)
                            {
                                // TravelBuff / Dash buffs applied by kit scripts (e.g. PortalAreaScript -> PortalBuff) must install a Displacement.
                                if (DisplacementDef.IsDisplacement(type) && !type.Is(DisplacementDef.KnockbackId))
                                {
                                    var so = Spawn(type, src, ab, tgt.Position, tgt.Aim, tgt.Position + tgt.Aim * tgt.AimLength, "Buff", tgt,
                                        positionIsStart: true, durationOverride: e.Duration > 0 ? (double?)e.Duration : null);
                                    if (so != null && !so.Dead) ApplyPayload(so, e.Payload, type.Name);
                                }
                                else
                                {
                                    var applier = cause != null ? cause.Type : null;
                                    bool slow = (e.Note == "Slow" || e.Note == "slow") && e.Amount > 0;
                                    var bi = ApplyBuff(type, src, tgt, ab, applier, applier != null ? src.Loadout.Effective(applier) : null, "Buff",
                                        null, null, null, e.Duration > 0 ? (double?)e.Duration : null, slow ? (double?)e.Amount : null, e.Stacks > 0 ? (int?)e.Stacks : null);
                                    SimObject bo; if (bi != null && buffObjects.TryGetValue(bi, out bo))
                                    {
                                        if (!slow && e.Amount != 0) foreach (var f in new[] { "ShieldAmount", "FrostFactor" }) if (bo.Net != null && bo.Net.Has(f)) { Put(bo.Net, f, e.Amount); var ko = KitObjectOf(bo); if (ko != null) ko.State[f] = e.Amount; if (f == "FrostFactor" && bi.Def.MaxSlow > 0) Buffs.SetSlowFactor(bi, bi.Def.FrostSlowFor(e.Amount)); break; }
                                        if (e.Stacks > 0) Put(bo.Net, "Stacks", bi.Stacks);
                                        ApplyPayload(bo, e.Payload, type.Name);
                                    }
                                }
                            }
                            else
                            {
                                // Buffs applied to non-champion SimObjects (e.g. SwarmQueen -> Swarm on Queen summon).
                                var hostObj = ObjectById(e.Target);
                                if (hostObj != null && !hostObj.Dead && !type.Is("RecastBuff"))
                                {
                                    double dur = e.Duration > 0 ? e.Duration : type.Float("Duration", 1);
                                    var bo = new SimObject { Kind = ObjKind.Generic, Type = type, Eff = src.Loadout.Effective(type), Owner = src, AbilityType = ab, Category = "Buff", SpawnMs = NowMs, HostObject = hostObj };
                                    bo.RemoveAtMs = NowMs + (int)Math.Round(Math.Max(dur, 0.034) * 1000);
                                    bo.Net = NewEntity(type, src);
                                    bo.Id = bo.Net != null ? new EntityId(bo.Net.Index, bo.Net.Generation) : new EntityId(2000 + ++nextBuffLocalId, 1);
                                    Put(bo.Net, "Owner", src.Net); Put(bo.Net, "OriginalOwner", src.Net); Put(bo.Net, "Target", hostObj.Net);
                                    Put(bo.Net, "Team", src.Team); Put(bo.Net, "Duration", (float)dur); Put(bo.Net, "ServerCreateTime", NowMs / 1000f);
                                    if (ab != 0) PutType(bo.Net, "AbilityType", ab);
                                    Objects.Add(bo);
                                    Emit(SimEventKind.Spawn, type.Name, type.Id, src, null, dur, null, "Buff", bo.Net);
                                    KitSpawn(bo);
                                    var ko = KitObjectOf(bo);
                                    if (ko != null) { ko.Target = hostObj.Id; ko.State["Duration"] = (float)dur; }
                                    ApplyPayload(bo, e.Payload, type.Name);
                                }
                            }
                        }
                        break;
                    case KitEffectKind.RemoveBuff:
                        if (tgt != null) foreach (var b in Buffs.On(tgt).Where(x => x.Def.Id == e.TypeId).ToList()) RemoveBuff(b, e.Note ?? KitRemoveReason.Consumed);
                        break;
                    case KitEffectKind.Knockback:
                        if (tgt != null && type != null && src != null && !tgt.Dead && (!tgt.IsUnHitable || tgt == src)) // own pushes still apply (OceanTide barrier at the Dive landing pushes Pearl out while the Dive buff is still on)
                        {
                            float lerp = 0; if (e.Payload != null && e.Payload.Has("LerpFactor")) lerp = e.Payload.Float("LerpFactor");
                            var d = Displacement.Knockback(DisplacementDef.For(type), NowMs, tgt.Position, e.Direction, e.Amount, e.Duration, lerp);
                            // A kit-given TargetPosition (Payload "TargetPosition": Wind Bomb's pull to the landing point, Taya gate 52/52)
                            // is where the knockback ends: a target standing on the landing point is not moved, not pushed the full range
                            // along a millimetre-long direction (live Taya Wind Bomb EnemyCenter: 1.0 m pull for a 1 mm cursor offset).
                            if (e.Payload != null && e.Payload.Has("TargetPosition") && e.Payload["TargetPosition"] is Vector2) { d.TargetPosition = e.Payload.Vec("TargetPosition"); }
                            InstallKnockback(src, tgt, type, d, e.AbilityType, true, "kit:" + (cause != null ? cause.Type.Name : "?"));
                            var ko2 = Objects.LastOrDefault(); if (ko2 != null && ko2.Type == type) { if (lerp != 0) Put(ko2.Net, "LerpFactor", lerp); ApplyPayload(ko2, e.Payload, type.Name); }
                        }
                        break;
                    case KitEffectKind.Spawn:
                        if (type != null && src != null)
                        {
                            var dir = V2.Len(e.Direction) > 1e-4f ? V2.Norm(e.Direction) : src.Aim;
                            var origin = e.Position;
                            // a kit-given TargetPosition is the spawn's cursor (throw landing point: Trapper's second trap 1.85 m on);
                            // placed non-directed objects (PortalArea, WindStrikeGale, Queen, areas) spawn at e.Position rather than + aim * AimLength;
                            // displacement rebounds spawned with zero e.Position (MoltenFistLaunch) originate at the mover's pose toward mover aim.
                            Vector2 cursor;
                            if (e.Payload != null && e.Payload.Has("TargetPosition") && e.Payload["TargetPosition"] is Vector2)
                                cursor = e.Payload.Vec("TargetPosition");
                            else if (DisplacementDef.IsDisplacement(type) && V2.Len(e.Position) < 1e-4f)
                            {
                                var mover = tgt ?? src;
                                origin = mover.Position;
                                var mdir = V2.Len(mover.Aim) > 1e-4f ? V2.Norm(mover.Aim) : dir;
                                cursor = origin + mdir * mover.AimLength;
                            }
                            else if (!ProjectileDef.IsProjectileFamily(type) && !DataHost.Strikes.ThrowDef.IsThrow(type) && !DisplacementDef.IsDisplacement(type))
                                cursor = e.Position;
                            else
                                cursor = e.Position + dir * src.AimLength;
                            // KitEffectKind.Spawn.Position is already the wire StartPosition (includes SpawnOffset; see HOST-CONTRACT.md)
                            var firedFrom = e.Payload != null && e.Payload.Has("FiredFrom") ? e.Payload.Id("FiredFrom") : default(EntityId);
                            bool isBounce = e.Note == "bounce" || !firedFrom.IsNone;
                            var so = Spawn(type, src, e.AbilityType != 0 ? e.AbilityType : (cause != null ? cause.AbilityType : 0), origin, dir, cursor, "FollowUp", tgt,
                                positionIsStart: true, durationOverride: e.Duration > 0 ? (double?)e.Duration : null,
                                spawnPos: type.Is(BuffCatalog.BuffTemplateId) ? (Vector2?)origin : null,
                                health: type.Is(BuffCatalog.BuffTemplateId) && e.Amount > 0 ? (float?)e.Amount : null,
                                aimDir: type.Is(BuffCatalog.BuffTemplateId) && V2.Len(e.Direction) > 1e-4f ? (Vector2?)dir : null,
                                firedFrom: firedFrom, isBounce: isBounce);
                            if (so != null && !so.Dead)
                            {
                                if (so.P != null && e.Payload != null && e.Payload.Has("FiredFrom")) so.P.State["FiredFrom"] = e.Payload.Id("FiredFrom");
                                ApplyPayload(so, e.Payload, type.Name);
                            }
                        }
                        break;
                    case KitEffectKind.RemoveSelf:
                        if (buff != null) RemoveBuff(buff, e.Note ?? KitRemoveReason.Script);
                        else if (cause != null) { if (cause.Silent) kitObjects.Remove(cause); Kill(cause, e.Note ?? KitRemoveReason.Script, cause.Silent); }
                        break;
                    case KitEffectKind.SwapAbility:
                        if (tgt != null)
                        {
                            var slot = tgt.Cast.Slot((int)e.Amount) ?? tgt.Cast.Slot((int)e.Amount + 1);
                            if (slot != null)
                            {
                                // a chain link left by the swapped-in ability (SmiteProjectileSecond -> Third) ends with the swap
                                if (slot.NextLink != null && !slot.CooldownGroup.Contains(slot.NextLink.TypeId)) { slot.NextLink = null; slot.ChainExpireTick = int.MinValue; }
                                slot.Replacement = e.TypeId == 0 ? null : tgt.Lib.Get(e.TypeId);
                            }
                        }
                        break;
                    case KitEffectKind.ReduceCooldown:
                        if (tgt != null) { var slot = tgt.Cast.ResolveSlot(e.TypeId); if (slot != null && slot.CooldownReadyTick > Tick) slot.CooldownReadyTick = Math.Max(Tick, slot.CooldownReadyTick - (int)Math.Round(30 * e.Amount)); }
                        break;
                    case KitEffectKind.ExtendBuff:
                        {
                            var b = !e.Subject.IsNone ? BuffById(e.Subject) : null;
                            if (b == null && tgt != null) b = Buffs.On(tgt).FirstOrDefault(x => x.Def.Id == e.TypeId);
                            if (b == null) { Gap("extendBuffNoTarget"); break; }
                            double full; if (!initialDuration.TryGetValue(b, out full)) full = b.Def.Duration > 0 ? b.Def.Duration : b.Duration;
                            if (e.Amount == 0 && e.Note == "Refresh") b.Duration = b.Age(NowMs / 1000.0) + full;
                            else { b.Duration += e.Amount; if (e.Duration > 0) b.Duration = Math.Min(b.Duration, e.Duration); }
                            SimObject bo; if (buffObjects.TryGetValue(b, out bo)) { Put(bo.Net, "Duration", (float)b.Duration); var ko = KitObjectOf(bo); if (ko != null) ko.State["Duration"] = (float)b.Duration; }
                            break;
                        }
                    case KitEffectKind.ModifyState:
                        {
                            var so = ObjectById(e.Subject); if (so == null) { Gap("modifyStateNoSubject"); break; }
                            if (e.Note != null)
                            {
                                var ko = KitObjectOf(so); float cur = ko != null ? ko.State.Float(e.Note) : 0;
                                float nv = cur + e.Amount;
                                if (so.Net != null && so.Net.Has(e.Note))
                                {
                                    var fd = so.Net.Field(e.Note);
                                    try { float mn = fd.Min.Type == Gameplay.GameValueType.Float ? (float)fd.Min : float.MinValue, mx = fd.Max.Type == Gameplay.GameValueType.Float ? (float)fd.Max : float.MaxValue; if (mx > mn) nv = Math.Max(mn, Math.Min(mx, nv)); } catch { }
                                    Put(so.Net, e.Note, nv);
                                }
                                if (ko != null) ko.State[e.Note] = nv;
                            }
                            ApplyPayload(so, e.Payload, so.Type.Name);
                            break;
                        }
                    case KitEffectKind.ChargeProgress:
                        if (tgt != null)
                        {
                            if (e.Note == null || tgt.Cast.Charged != null) tgt.Cast.AddChargedProgress(Tick, e.Amount);   // Solar Energy / Justice Charge seconds
                            else if (e.Note == "Rage") tgt.V.AddRage((int)Math.Round(e.Amount));
                            else Gap("chargeProgressResource:" + e.Note);
                        }
                        break;
                    default: Gap("kitEffectUnhandled:" + e.Kind); break;
                }
            }
            flushDepth--;
            if (flushDepth == 0) DrainPendingSpawns();
        }

        /// <summary>Kit (champion) name of the script that emitted effects: its assembly DataHost.Kits.&lt;Name&gt; (Ashka = DataHost.Kits).</summary>
        static string KitNameOf(SimObject cause, BuffInstance buff)
        {
            var s = buff != null ? KitRegistry.Get(buff.Def.Id) : cause != null ? KitRegistry.Get(cause.Type.Id) : null;
            if (s == null) return "";
            var n = s.GetType().Assembly.GetName().Name; return n == "DataHost.Kits" ? "Ashka" : n.StartsWith("DataHost.Kits.") ? n.Substring(14) : n;
        }

        void DrainPendingSpawns()
        {
            while (pendingBuffSpawns.Count > 0)
            {
                var b = pendingBuffSpawns[0]; pendingBuffSpawns.RemoveAt(0);
                KeyValuePair<SimObject, KitObject> kv; if (!b.Alive || !kitBuffs.TryGetValue(b, out kv)) continue;
                KitRegistry.Get(b.Def.Id).OnSpawn(Ctx, kv.Value); Flush(kv.Key, b);
            }
        }
    }
}
