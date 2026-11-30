// RetailCastAuthority: the authoritative cast pipeline of one champion = the retail AbilityStateSystem (#f.#mY / #f.#JY) running its
// IsServer branches in the RetailHost core. Same input/output shape as DataHost.Cast.AbilitySystem so a host can switch:
//   in : Press(slot | forced ability, aim, ex, client cast counter), LatencySeconds (Character.Latency, the windup compensation input
//        of #9X), StatusFlags per tick (Dead -> IsDead; Stunned/Silenced -> IsInterrupted + an interrupt on the rising edge;
//        Energy -> Character.Energy; WorldMs -> the game clock), Interrupt(reason).
//   out: CastFields per Step, CastEvent list (Started / Released with ability, cast object type, aim and energy delta / PostEnded /
//        Interrupted / Rejected with the retail #KY reason), per-slot cooldown / charges (Slot()), GlobalCooldownLeft, Energy and Rage.
// Per tick (all retail): [intake] WantsToCast* states (what #f.#fe::#Yd writes from a command) -> #mY.#WX check -> AbilityCastCounter
// -> #mY.#ZX start; then #JY.Update(dt) = #VX GCD countdown, #gY charges, #7X -> #9X windup (Latency) -> #aY release (cooldown,
// charges, GCD, energy, AbilityCastCount, CastObject spawn), #fY post-cast, #iY groups. The champion is not the local character, so
// the client-only #AY (input queue) and #yY (local interrupt) never run.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using DataHost.Cast;
using MathCore;

namespace DataHost.RetailServer
{
    /// <summary>Retail #f.#KY values returned by the #mY.#WX cast check (read from #mY/#xY IL; check order in specs/oracle-findings.md §2).</summary>
    public static class RetailCastReject
    {
        public static string Name(int ky, bool chargeAbility)
        {
            switch (ky)
            {
                case 0: return null;
                case 1: return "invalid";
                case 2: return "energy";          // #tY Energy < cost (also #uY swap cost, hover filters)
                case 3: return chargeAbility ? "charges" : "cooldown";
                case 6: return "gcd";
                case 7: return "interrupted";     // Character.IsInterrupted and not IgnoreInterrupted
                case 10: return "casting";        // current cast (no InterruptLowerPrio/higher Priority) or post-cast (no IgnorePostCasting)
                case 12: return "channel";
                case 13: return "spellBlocked";
                case 15: return "forceReleaseInput";
                case 16: return "timeScale";
                case 17: return "blessings";
                default: return "ky" + ky;
            }
        }
    }

    public struct RetailSlotState
    {
        public int Slot, AbilityIndex, AbilityType; public float CooldownLeft, ChargeLeft; public int Charges, MaxCharges;
        public override string ToString() { return "slot" + Slot + " ab" + AbilityType + " cd " + CooldownLeft.ToString("0.###") + (MaxCharges > 0 ? " charges " + Charges + "/" + MaxCharges + " next " + ChargeLeft.ToString("0.###") : ""); }
    }

    public sealed class RetailCastAuthority
    {
        readonly RetailChampion c; readonly RetailHost h; readonly AbilityLibrary lib;
        public readonly List<CastEvent> Events = new List<CastEvent>();
        public CastFields Fields;
        /// <summary>Character.Latency fed to #9X (seconds). Retail recordings: 0.066-0.067 on every tick (specs/feel.md).</summary>
        public float LatencySeconds = 0.0667f;
        /// <summary>0 = pure server (a press the #WX check rejects is dropped; the retail client buffers and re-sends it with a new counter).
        /// &gt;0 = retry a rejected press for up to this many ticks (stand-in for the client queue when presses come from scripts/AI).</summary>
        public int BufferTicks = 0;
        /// <summary>Not used by the retail pipeline (the walk authority applies the cast move fraction itself); 1 for AbilitySystem parity.</summary>
        public double MovementFraction = 1;
        // perf
        public long StepTicks, Steps;

        struct Pending { public int Slot, Index, Tick, Counter; public float X, Y; public bool Seeded, HasAim; }
        readonly List<Pending> pending = new List<Pending>();
        bool hasRage; int counter, prevCount, curIndex = -1, curSlot, startTick; bool curReleased, wasCasting, prevStun, prevDead;
        long lastMs = -1;
        readonly int hWIdx, hWSlot, hWCnt, hAim, hCastCounter, hLatency, hEnergy, hDead, hInterrupted, hNumInt, hIsCasting, hIsPost, hCAIsCasting, hCAIsPost,
            hCAType, hCAIndex, hCACT, hCAPT, hCount, hGcd, hRage, hRageTimer, hMaxCharges, hCharges;

        internal RetailCastAuthority(RetailChampion champ, AbilityLibrary library)
        {
            c = champ; h = champ.Host; lib = library;
            hWIdx = h.H("WantsToCastIndex"); hWSlot = h.H("WantsToCastSlot"); hWCnt = h.H("WantsToCastCounter"); hAim = h.H("AimDirection"); hCastCounter = h.H("AbilityCastCounter");
            hLatency = h.H("Latency"); hEnergy = h.H("Energy"); hDead = h.H("IsDead"); hInterrupted = h.H("IsInterrupted"); hNumInt = h.H("NumOfInterrupts");
            hIsCasting = h.H("IsCasting"); hIsPost = h.H("IsPostCasting"); hCAIsCasting = h.H("CastingAbilityIsCasting"); hCAIsPost = h.H("CastingAbilityIsPostCasting");
            hCAType = h.H("CastingAbilityType"); hCAIndex = h.H("CastingAbilityIndex"); hCACT = h.H("CastingAbilityCastTime"); hCAPT = h.H("CastingAbilityPostCastTime");
            hCount = h.H("AbilityCastCount"); hGcd = h.H("GlobalCooldownLeft"); hRage = h.H("Rage"); hRageTimer = h.H("RageTickTimer"); hMaxCharges = h.H("MaxCharges"); hCharges = h.H("Charges");
            if (lib != null) foreach (var t in lib.Catalog.Types) if (t.Name == c.TypeName) { hasRage = t.Is("ChargedAbility"); break; }
            counter = h.GetI(c.Id, hWCnt);
            prevCount = h.GetI(c.Id, hCount);
        }

        // ---------------- lookups ----------------
        AbilityDef Def(int typeId) { if (typeId == 0) return null; var d = lib != null ? lib.Get(typeId) : null; return d ?? new AbilityDef { TypeId = typeId, Name = typeId.ToString() }; }
        /// <summary>Retail ability index of an ability type (index into AbilityStateSystem.Abilities), -1 if the champion has none.</summary>
        public int IndexOf(int abilityTypeId) { return c.TypeIds.IndexOf(abilityTypeId); }
        /// <summary>1-based slot (AbilitySystem numbering) of a retail ability index, 0 if no slot names it.</summary>
        public int SlotOfIndex(int index) { for (int k = 0; k < c.SlotIds.Count; k++) if (c.SlotIds[k] == index) return k + 1; return 0; }
        public int SlotOfAbility(int abilityTypeId)
        {
            int i = IndexOf(abilityTypeId); int s = i >= 0 ? SlotOfIndex(i) : 0; if (s > 0 || lib == null) return s;
            // EX / chain link / recast: the slot whose base ability names it
            var d = lib.Get(abilityTypeId);
            for (int k = 0; k < c.SlotIds.Count && k < 8; k++)
            {
                if (c.SlotIds[k] < 0) continue; var b = lib.Get(c.TypeIds[c.SlotIds[k]]); var seen = new HashSet<int>();
                for (var x = b; x != null && seen.Add(x.TypeId); x = lib.Get(x.AbilityNext)) if (x.TypeId == abilityTypeId || x.EXAbility == abilityTypeId) return k + 1;
            }
            return 0;
        }
        public AbilityDef Current { get { return curIndex >= 0 && wasCasting ? Def(c.TypeIds[curIndex]) : null; } }
        public double GlobalCooldownLeft { get { return h.GetF(c.Id, hGcd); } }
        public double Energy { get { return h.GetF(c.Id, hEnergy); } }

        /// <summary>Cooldown / charge state of a 1-based slot, straight from the retail ability table (#cm.#tf / #qf).</summary>
        public RetailSlotState Slot(int slot)
        {
            var s = new RetailSlotState { Slot = slot, AbilityIndex = -1 };
            if (slot < 1 || slot > c.SlotIds.Count || c.SlotIds[slot - 1] < 0) return s;
            int i = c.SlotIds[slot - 1]; s.AbilityIndex = i; s.AbilityType = c.TypeIds[i];
            s.CooldownLeft = h.CmCooldownLeft(c.Cms[i], false);
            s.MaxCharges = h.TGetI(c.Tables[i], hMaxCharges);
            if (s.MaxCharges > 0) { s.Charges = h.TGetI(c.Tables[i], hCharges); s.ChargeLeft = h.CmChargeLeft(c.Cms[i], false); }
            return s;
        }
        public RetailSlotState AbilityState(int abilityTypeId)
        {
            int i = IndexOf(abilityTypeId); var s = new RetailSlotState { AbilityIndex = i, AbilityType = abilityTypeId }; if (i < 0) return s;
            s.CooldownLeft = h.CmCooldownLeft(c.Cms[i], false); s.MaxCharges = h.TGetI(c.Tables[i], hMaxCharges);
            if (s.MaxCharges > 0) { s.Charges = h.TGetI(c.Tables[i], hCharges); s.ChargeLeft = h.CmChargeLeft(c.Cms[i], false); }
            return s;
        }

        // ---------------- input ----------------
        /// <summary>A cast request. slotIndex is 1-based (Ability1..8, as AbilitySystem); forceAbility (type id) overrides the slot (EX,
        /// chain link, recast, battlerite variant). clientCounter: the client cast counter (#Xd.#c); a request whose counter is not newer
        /// than the last one taken is ignored (re-sent command). seeded = replay mode: start even when the retail check rejects (the
        /// rejection is still logged with reason "seeded:&lt;reason&gt;").</summary>
        public void Press(int slotIndex, int tick, float aimX = 0, float aimY = 0, bool ex = false, int forceAbility = 0, bool seeded = false, int clientCounter = -1)
        {
            int idx = -1;
            if (forceAbility != 0) idx = IndexOf(forceAbility);
            else if (slotIndex >= 1 && slotIndex <= c.SlotIds.Count) idx = c.SlotIds[slotIndex - 1];
            if (idx >= 0 && ex && forceAbility == 0 && lib != null) { var b = lib.Get(c.TypeIds[idx]); int e = b != null ? IndexOf(b.EXAbility) : -1; if (e >= 0) idx = e; }
            if (idx < 0) { Events.Add(new CastEvent { Kind = CastEventKind.Rejected, Tick = tick, Slot = slotIndex, Ability = Def(forceAbility), Reason = "noRetailAbility" }); return; }
            if (clientCounter >= 0) { if (clientCounter <= counter) return; }
            if (slotIndex <= 0) slotIndex = SlotOfIndex(idx);
            pending.Add(new Pending { Slot = slotIndex, Index = idx, Tick = tick, Counter = clientCounter, X = aimX, Y = aimY, HasAim = aimX != 0 || aimY != 0, Seeded = seeded });
        }

        /// <summary>Host interrupt (counter, knockback, stun): bump Character.NumOfInterrupts; #9X interrupts the windup on its next update
        /// unless the ability ignores interrupts (retail rule). "cancel" = client cancel (ClientInterruptCastCounter = AbilityCastCounter).</summary>
        public void Interrupt(int tick, string reason)
        {
            if (reason == "cancel" && curIndex >= 0) { h.SetI(c.Id, h.H("ClientInterruptCastCounter"), h.TGetI(c.Tables[curIndex], hCastCounter)); return; }
            h.SetI(c.Id, hNumInt, h.GetI(c.Id, hNumInt) + 1);
        }

        // ---------------- tick ----------------
        public CastFields Step(int tick, StatusFlags f) { return Step(tick, f, -1f); }

        /// <summary>Advance one server tick. dt (seconds) defaults to the WorldMs delta (else 1/30). The game clock is set from WorldMs.</summary>
        public CastFields Step(int tick, StatusFlags f, float dt)
        {
            long t0 = Stopwatch.GetTimestamp();
            if (dt <= 0) dt = f.WorldMs >= 0 && lastMs >= 0 && f.WorldMs > lastMs ? (f.WorldMs - lastMs) / 1000f : 1f / 30f;
            if (f.WorldMs >= 0) { lastMs = f.WorldMs; h.SetTime(f.WorldMs / 1000f); } else h.SetTime(tick / 30f);
            var id = c.Id;
            h.SetF(id, hLatency, LatencySeconds);
            if (!double.IsNaN(f.Energy)) h.SetF(id, hEnergy, (float)f.Energy);
            bool stun = f.Stunned || f.Silenced;
            h.SetB(id, hInterrupted, stun);
            if (stun && !prevStun) Interrupt(tick, f.Stunned ? "stun" : "silence");
            if (f.Dead && !prevDead && curIndex >= 0 && wasCasting) h.InterruptX(c.Self, c.Cms[curIndex], false, -1);
            h.SetB(id, hDead, f.Dead);
            prevStun = stun; prevDead = f.Dead;
            float energyBefore = h.GetF(id, hEnergy);

            // intake (the server's cast check + start; the command's WantsToCast* states as #f.#fe::#Yd writes them)
            for (int i = 0; i < pending.Count; i++)
            {
                var p = pending[i];
                if (p.Tick > tick) continue;
                int cnt = p.Counter >= 0 ? p.Counter : counter + 1;
                h.SetI(id, hWIdx, p.Index); h.SetI(id, hWSlot, p.Slot - 1); h.SetI(id, hWCnt, cnt);
                if (p.HasAim) h.SetV(id, hAim, new Vector2(p.X, p.Y));
                var cm = c.Cms[p.Index];
                int ky = h.WX(null, c.Self, cm);
                bool start = ky == 0 || p.Seeded;
                if (ky != 0)
                {
                    string r = RetailCastReject.Name(ky, h.TGetI(c.Tables[p.Index], hMaxCharges) > 0);
                    if (!p.Seeded && BufferTicks > 0 && tick - p.Tick < BufferTicks && (ky == 10 || ky == 6 || ky == 12)) continue;   // retry next tick
                    Events.Add(new CastEvent { Kind = CastEventKind.Rejected, Tick = tick, Slot = p.Slot, Ability = Def(c.TypeIds[p.Index]), Reason = p.Seeded ? "seeded:" + r : r });
                }
                pending.RemoveAt(i); i--;
                counter = cnt;
                if (!start) continue;
                if (curIndex >= 0 && wasCasting) EndCurrent(tick, curReleased ? CastEventKind.PostEnded : CastEventKind.Interrupted, "replaced");
                h.TSetI(c.Tables[p.Index], hCastCounter, cnt);
                h.ZX(c.Self, cm, p.Slot - 1);
                curIndex = p.Index; curSlot = p.Slot; curReleased = false; startTick = tick; wasCasting = true;
                var aim = h.GetV(id, hAim);
                Events.Add(new CastEvent { Kind = CastEventKind.Started, Tick = tick, Slot = p.Slot, Ability = Def(c.TypeIds[p.Index]), AimX = aim.X, AimY = aim.Y });
                break;   // one cast start per tick (one command's WantsToCast)
            }

            h.JYUpdate(c.Edc, dt);

            // read back
            var F = new CastFields();
            F.IsCasting = h.GetB(id, hIsCasting); F.IsPostCasting = h.GetB(id, hIsPost);
            F.CastingAbilityIsCasting = h.GetB(id, hCAIsCasting); F.CastingAbilityIsPostCasting = h.GetB(id, hCAIsPost);
            F.CastingAbilityType = h.GetType_(id, hCAType);
            int caIdx = h.GetI(id, hCAIndex); F.CastingAbilityIndex = caIdx >= 0 ? SlotOfIndex(caIdx) : 0;
            F.CastingAbilityCastTime = h.GetF(id, hCACT); F.CastingAbilityPostCastTime = h.GetF(id, hCAPT);
            F.AbilityCastCount = h.GetI(id, hCount);
            if (hasRage) { F.Rage = h.GetF(id, hRage) > 0.5f; F.RageTickTimer = h.GetF(id, hRageTimer); }
            if (F.AbilityCastCount > prevCount && curIndex >= 0)
            {
                int ab = F.CastingAbilityType != 0 ? F.CastingAbilityType : c.TypeIds[curIndex];
                var aim = h.GetV(id, hAim);
                Events.Add(new CastEvent { Kind = CastEventKind.Released, Tick = tick, Slot = curSlot, Ability = Def(ab), CastObject = h.CastObjectOf(ab), AimX = aim.X, AimY = aim.Y,
                    EnergyDelta = h.GetF(id, hEnergy) - energyBefore });
                curReleased = true;
            }
            prevCount = F.AbilityCastCount;
            if (wasCasting && !F.IsCasting && curIndex >= 0) EndCurrent(tick, curReleased ? CastEventKind.PostEnded : CastEventKind.Interrupted, curReleased ? null : "retail");
            Fields = F;
            StepTicks += Stopwatch.GetTimestamp() - t0; Steps++;
            return F;
        }

        void EndCurrent(int tick, CastEventKind k, string reason)
        {
            Events.Add(new CastEvent { Kind = k, Tick = tick, Slot = curSlot, Ability = Def(c.TypeIds[curIndex]), Reason = reason });
            wasCasting = false; curIndex = -1;
        }

        /// <summary>Mean microseconds per Step so far.</summary>
        public double MicrosPerStep { get { return Steps == 0 ? double.NaN : StepTicks * 1e6 / Stopwatch.Frequency / Steps; } }
    }
}
