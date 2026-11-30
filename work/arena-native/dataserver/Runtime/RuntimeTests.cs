// Unit checks for the Runtime additions used by the live host integration (dataserver/Host):
//   1 per-entry component flag (entity default + per-frame override)
//   2 forced re-spawn (ClientView.Forget / World.Respawn)
//   3 element-level touch for list fields (TouchElement*, TouchFrom)
//   4 removal without a wire removal (World.Discard)
//   5 pass-through removal for an unknown id (World.RemoveId)
//   6 per-recipient projection (Entity.SetFor / SetItemsFor / ApplyEntryFor, ClearTouches)
//   7 public encoding and list merge helpers (EncodeEntry, EncodeEnvelope, WriteRemovals, Packet, ListMerge)
// Build: build_runtime.ps1 (bin/RuntimeTests.exe). Exit code 0 when every check passes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gameplay;
using Gameplay.GameObjects;
using StunNetwork;

namespace DataHost
{
    static class RuntimeTests
    {
        static readonly TextWriter Out=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
        static int pass,fail;
        static void Check(string name,bool ok){if(ok)pass++;else fail++;Out.WriteLine((ok?"  ok   ":"  FAIL ")+name);}

        static int Main(){RetailBoot.Install();try{return Run();}catch(Exception ex){Out.WriteLine(ex);return 2;}}

        static NetworkSchema schema;
        static ObjectSchema boolType;static int boolSlot,boolSlot2;
        static ObjectSchema listType;static int listSlot;
        static ObjectSchema nestType;static int nestSlot;static ObjectSchema elemType;static int elemBool,elemBool2;

        static int Run()
        {
            schema=NetworkSchema.Default;
            Pick();
            Out.WriteLine("types: bool "+boolType+" list "+listType+"."+listType.Fields[listSlot].Label+" nested "+nestType+"."+nestType.Fields[nestSlot].Label+" element "+elemType);
            ComponentFlag();
            Respawn();
            ElementTouch();
            Discard();
            RemoveId();
            Projection();
            Encoding();
            AckedTicks();
            Out.WriteLine("RuntimeTests: "+pass+" passed, "+fail+" failed");
            return fail==0?0:1;
        }

        // Types with the fields the checks need (all synced to everybody).
        // (Retail nested StateList<StateTableId> fields are all LocalUser: the owner client sees them.)
        static void Pick()
        {
            foreach(var s in schema.Types){
                if(s==null)continue;
                var bools=s.Fields.Where(f=>f.ValueType==GameValueType.Bool && f.Sync==NetSync.All && f.Group==0).ToList();
                if(boolType==null && bools.Count>=2){boolType=s;boolSlot=bools[0].Slot;boolSlot2=bools[1].Slot;}
                var l=s.Fields.FirstOrDefault(f=>f.ValueType==GameValueType.StateList && f.ElementType==GameValueType.GameObjectId && f.Sync==NetSync.All);
                if(listType==null && l!=null){listType=s;listSlot=l.Slot;}
                var n=s.Fields.FirstOrDefault(f=>f.ValueType==GameValueType.StateList && f.ElementType==GameValueType.StateTableId && f.Sync!=NetSync.OtherUsers);
                if(nestType==null && n!=null){nestType=s;nestSlot=n.Slot;}
            }
            elemType=boolType;elemBool=boolSlot;elemBool2=boolSlot2;
            if(listType==null || nestType==null){
                var kinds=schema.Types.Where(s=>s!=null).SelectMany(s=>s.Fields).Where(f=>f.ValueType==GameValueType.StateList).GroupBy(f=>f.ElementType+" "+f.Sync).Select(g=>g.Key+" x"+g.Count());
                throw new Exception("no suitable list types; StateList kinds: "+string.Join(", ",kinds));
            }
        }

        static World NewWorld(){var w=new World(schema);w.BeginFrame(10,340);return w;}
        static GameValue B(bool v){return GameValue.Create<bool>(v);}
        static GameValue Id(int i){return GameValue.Create<GameObjectId>(new GameObjectId((uint)i,1));}
        static EntityEntry Only(Snapshot s,int index){return s.Entries.FirstOrDefault(x=>x.Index==index);}
        static EntityEntry Decode(World w,byte[] bytes,int bits,int wire){return new EntityCodec(schema).Decode(new NetBufferIn(bytes,bits,0),wire);}

        static void ComponentFlag()
        {
            Out.WriteLine("1 component flag");
            var w=NewWorld();var c=w.AddClient(0);
            var e=w.Spawn(boolType,700,1);e.ComponentFlag=false;
            var s=w.BuildSnapshot(c);var en=Only(s,700);
            Check("default false -> spawn entry HasComponents=0",en!=null && !en.HasComponents);
            var d=Decode(w,s.EntryBytes[0],s.EntryBits[0],0);
            Check("encoded flag reads back 0",!d.HasComponents);
            w.BeginFrame();e.SetComponentFlag(true);e.SetComponentPayload(new byte[]{1},1);e.ForceEntry();
            s=w.BuildSnapshot(c);en=Only(s,700);
            Check("per-frame override true with payload",en!=null && en.HasComponents && en.TailBits==1);
            w.BeginFrame();e.ForceEntry();
            s=w.BuildSnapshot(c);en=Only(s,700);
            Check("override lasts one frame",en!=null && !en.HasComponents);
            var w2=new World(schema){DefaultComponentFlag=false};w2.BeginFrame(1,34);
            Check("World.DefaultComponentFlag applies at spawn",!w2.Spawn(boolType).ComponentFlag);
            var e3=NewWorld().Spawn(boolType);
            Check("retail default stays 1",e3.ComponentFlag);
        }

        static void Respawn()
        {
            Out.WriteLine("2 forced re-spawn");
            var w=NewWorld();var c0=w.AddClient(0);var c1=w.AddClient(1);
            var e=w.Spawn(boolType,701,3);
            w.BuildSnapshot(c0);w.BuildSnapshot(c1);
            w.BeginFrame();
            Check("no change -> no entry",w.BuildSnapshot(c0).Entries.Count==0);
            w.BeginFrame();c0.Forget(701);
            var a=Only(w.BuildSnapshot(c0),701);var b=Only(w.BuildSnapshot(c1),701);
            Check("Forget(index): that client gets a spawn",a!=null && a.Spawn && a.Generation==3);
            Check("Forget(index): other clients unaffected",b==null);
            w.BeginFrame();w.Respawn(e);
            a=Only(w.BuildSnapshot(c0),701);b=Only(w.BuildSnapshot(c1),701);
            Check("World.Respawn: every client gets a spawn",a!=null && a.Spawn && b!=null && b.Spawn);
            var r=w.AddRedundantClient(2,3);
            for(int i=0;i<3;i++){w.BeginFrame();w.BuildSnapshot(r);}
            w.BeginFrame();e.Set(boolSlot,B(true));
            w.BeginFrame();r.Forget(701);
            a=Only(w.BuildSnapshot(r),701);
            Check("Forget on a redundant client -> spawn",a!=null && a.Spawn);
        }

        static void ElementTouch()
        {
            Out.WriteLine("3 element-level touch");
            var w=NewWorld();var c=w.AddClient(0);
            var e=w.Spawn(listType,702,1);
            e.SetItems(listSlot,new[]{Id(5),Id(6),Id(7)},null);
            w.BuildSnapshot(c);
            w.BeginFrame();e.Touch(listSlot);
            var en=Only(w.BuildSnapshot(c),702);
            Check("slot Touch: all elements unchanged (None)",en!=null && en.Present[listSlot] && en.Items[listSlot].All(x=>x.Type==GameValueType.None));
            w.BeginFrame();e.TouchElement(listSlot,1);
            en=Only(w.BuildSnapshot(c),702);
            var it=en==null?null:en.Items[listSlot];
            Check("TouchElement(slot,1): element 1 carried, 0 and 2 None",it!=null && it.Length==3 && it[0].Type==GameValueType.None && it[1].Equals(Id(6)) && it[2].Type==GameValueType.None);
            w.BeginFrame();e.SetItems(listSlot,new[]{Id(5),Id(6),Id(9)},null);e.TouchElement(listSlot,0);
            en=Only(w.BuildSnapshot(c),702);it=en.Items[listSlot];
            Check("union with changed elements",it[0].Equals(Id(5)) && it[1].Type==GameValueType.None && it[2].Equals(Id(9)));
            w.BeginFrame();
            Check("element touch lasts one frame",Only(w.BuildSnapshot(c),702)==null);

            // Nested: StateList<StateTableId>
            var n=w.Spawn(nestType,703,1);n.Owner=0;   // nested ability lists are LocalUser fields
            var t0=StateTable.CreateNested(elemType);t0.Values[elemBool]=B(true);
            var t1=StateTable.CreateNested(elemType);t1.Values[elemBool]=B(true);
            n.SetItems(nestSlot,new[]{new GameValue{Type=GameValueType.StateTableId},new GameValue{Type=GameValueType.StateTableId}},new[]{t0,t1});
            w.BuildSnapshot(c);
            w.BeginFrame();n.TouchElement(nestSlot,1,elemBool2);
            en=Only(w.BuildSnapshot(c),703);
            var tb=en==null?null:en.Tables[nestSlot];
            Check("nested: element 1 carried with the touched nested field only",tb!=null && en.Items[nestSlot][0].Type==GameValueType.None && tb[1]!=null && tb[1].Present[elemBool2] && !tb[1].Present[elemBool]);
            w.BeginFrame();n.TouchElement(nestSlot,0);
            en=Only(w.BuildSnapshot(c),703);tb=en.Tables[nestSlot];
            Check("nested: element 0 carried with no fields (unchanged table)",en.Items[nestSlot][0].Type==GameValueType.StateTableId && tb[0].Schema==elemType && !tb[0].Present.Any(x=>x));
            // TouchFrom: a decoded-style hint selects element 1 nested field elemBool
            w.BeginFrame();
            var hint=EntityEntry.Create(nestType,703,false);
            var h1=StateTable.CreateNested(elemType);h1.Set(elemBool,B(true));
            hint.Set(nestSlot,default(GameValue),new[]{new GameValue(),new GameValue{Type=GameValueType.StateTableId}},new StateTable[]{null,h1});
            n.TouchFrom(hint);
            en=Only(w.BuildSnapshot(c),703);tb=en.Tables[nestSlot];
            Check("TouchFrom(hint): slot + element 1 + nested field",en.Present[nestSlot] && en.Items[nestSlot][0].Type==GameValueType.None && tb[1].Present[elemBool] && !tb[1].Present[elemBool2]);
            w.BeginFrame();n.TouchFrom(hint,TouchParts.Elements);
            Check("TouchFrom(Elements only) does not force the slot",Only(w.BuildSnapshot(c),703)==null);
            w.BeginFrame();n.TouchElementPath(nestSlot,1,elemBool2);
            en=Only(w.BuildSnapshot(c),703);
            Check("TouchElementPath(slot,1,nested)",en.Tables[nestSlot][1].Present[elemBool2]);
        }

        static void Discard()
        {
            Out.WriteLine("4 removal without a wire removal");
            var w=NewWorld();var c=w.AddClient(0);var u=w.AddClient(1,false);
            var e=w.Spawn(boolType,704,4);
            w.BuildSnapshot(c);w.BuildSnapshot(u);
            w.BeginFrame();w.Discard(e);
            var s=w.BuildSnapshot(c);
            Check("Discard: no removal, no entry",s.Removals.Count==0 && s.Entries.Count==0 && w[704]==null);
            w.BeginFrame();var e2=w.Spawn(boolType,704,4);
            var en=Only(w.BuildSnapshot(c),704);
            Check("same index+generation reused -> spawn (baseline forgotten)",en!=null && en.Spawn);
            var en2=Only(w.BuildSnapshot(u),704);
            Check("unacknowledged client also gets a spawn",en2!=null && en2.Spawn && w.BuildSnapshot(u).Removals.Count==0);
            w.BeginFrame();w.Remove(e2);
            Check("ordinary Remove still sends the removal",w.BuildSnapshot(c).Removals.Count==1);
        }

        static void RemoveId()
        {
            Out.WriteLine("5 pass-through removal");
            var w=NewWorld();var c0=w.AddClient(0);var c1=w.AddClient(1);
            var pay=new RemovalRecord{HasPayload=true};pay.Fields.Add(new RemovalField{Hash=123,Type=GameValueType.Bool,Value=B(true)});
            w.RemoveId(531,1,pay);w.RemoveId(531,1,pay);
            var s=w.BuildSnapshot(c0);
            Check("unknown id queued once with payload",s.Removals.Count==1 && s.Removals[0].Index==531 && s.Removals[0].Generation==1 && s.Removals[0].HasPayload && s.Removals[0].Fields.Count==1);
            Check("encoded with its payload",s.WorldBits>60);
            Check("reliable client: sent once",w.BuildSnapshot(c0).Removals.Count==0);
            Check("other client got it too",w.BuildSnapshot(c1).Removals.Count==1);
            w.BeginFrame();w.RemoveId(532,2,null,c1);
            Check("only=c1: c0 does not get it",w.BuildSnapshot(c0).Removals.Count==0 && w.BuildSnapshot(c1).Removals.Count==1);
            var e=w.Spawn(boolType,705,1);w.BuildSnapshot(c0);w.BuildSnapshot(c1);
            w.BeginFrame();w.RemoveId(705,1);
            Check("live id: behaves as Remove",w[705]==null && w.BuildSnapshot(c0).Removals.Any(r=>r.Index==705));
            w.BeginFrame();w.RemoveId(705,1,null,c1);
            Check("already queued for c1: not duplicated",w.BuildSnapshot(c1).Removals.Count(r=>r.Index==705)==1);
            // byte mode removal order (one World, recipients processed in turn)
            var x=w.Spawn(boolType,710,1);var y=w.Spawn(boolType,711,1);w.BuildSnapshot(c0);w.BuildSnapshot(c1);
            w.BeginFrame();w.Remove(x);w.RemoveId(533,1,null,c0);w.Remove(y);  // c0's pass: 710, 533, 711
            w.RemoveId(533,1,null,c1);                                        // c1's pass: 533 is unknown to c1 too
            c1.ReorderRemovals(new[]{new RemovalRecord{Index=710,Generation=1},new RemovalRecord{Index=533,Generation=1},new RemovalRecord{Index=711,Generation=1}});
            Check("ReorderRemovals: legacy order",string.Join(",",w.BuildSnapshot(c1).Removals.Select(r=>r.Index))=="710,533,711");
        }

        static void Projection()
        {
            Out.WriteLine("6 per-recipient projection");
            var ON=B(!boolType.Fields[boolSlot].Default.Equals(B(true)));var OFF=boolType.Fields[boolSlot].Default;   // relative to the data default
            var w=NewWorld();var c0=w.AddClient(0);var c1=w.AddClient(1);
            var e=w.Spawn(boolType,706,1);
            e.SetFor(1,boolSlot,ON);
            var a=Only(w.BuildSnapshot(c0),706);var b=Only(w.BuildSnapshot(c1),706);
            Check("spawn: c0 shared (default, absent), c1 override present",!a.Present[boolSlot] && b.Present[boolSlot] && b.Values[boolSlot].Equals(ON));
            Check("GetFor / shared",e.GetFor(1,boolSlot).Equals(ON) && e.Get(boolSlot).Equals(OFF) && e.HasOverride(1,boolSlot));
            w.BeginFrame();
            Check("no change -> nothing for either",w.BuildSnapshot(c0).Entries.Count==0 && w.BuildSnapshot(c1).Entries.Count==0);
            w.BeginFrame();e.Set(boolSlot2,B(true));
            a=Only(w.BuildSnapshot(c0),706);b=Only(w.BuildSnapshot(c1),706);
            Check("shared change reaches both; override slot not resent",a.Present[boolSlot2] && b.Present[boolSlot2] && !b.Present[boolSlot]);
            w.BeginFrame();e.Set(boolSlot,ON);
            a=Only(w.BuildSnapshot(c0),706);b=Only(w.BuildSnapshot(c1),706);
            Check("shared set of an overridden slot: c0 delta, c1 (same value) nothing",a!=null && a.Present[boolSlot] && b==null);
            w.BeginFrame();e.Set(boolSlot,OFF);e.ClearFor(1,boolSlot);
            a=Only(w.BuildSnapshot(c0),706);b=Only(w.BuildSnapshot(c1),706);
            Check("ClearFor: c1 back to shared value (delta), c0 delta",a.Present[boolSlot] && b!=null && b.Present[boolSlot] && b.Values[boolSlot].Equals(OFF));
            // ApplyEntryFor: equal values drop the override, different ones set it
            w.BeginFrame();
            var en=EntityEntry.Create(boolType,706,false);en.Set(boolSlot,ON);
            e.ApplyEntryFor(1,en);
            Check("ApplyEntryFor: different value becomes an override",e.HasOverride(1,boolSlot) && e.Get(boolSlot).Equals(OFF));
            b=Only(w.BuildSnapshot(c1),706);
            Check("ApplyEntryFor touches what the entry carried",b!=null && b.Present[boolSlot] && b.Values[boolSlot].Equals(ON));
            w.ClearTouches();
            a=Only(w.BuildSnapshot(c0),706);
            Check("ClearTouches: c0 gets nothing from c1's touches",a==null);
            w.BeginFrame();en=EntityEntry.Create(boolType,706,false);en.Set(boolSlot,OFF);
            e.ApplyEntryFor(1,en,false);
            Check("ApplyEntryFor: equal value clears the override",!e.HasOverride(1,boolSlot));
            w.BeginFrame();en=EntityEntry.Create(boolType,706,false);en.Set(boolSlot,ON);
            e.SetFor(1,boolSlot,ON);e.ApplyEntry(en,false,1);
            Check("ApplyEntry(asClient): shared set, that client's override dropped",e.Get(boolSlot).Equals(ON) && !e.HasOverride(1,boolSlot));
            // list override
            var l=w.Spawn(listType,707,1);
            l.SetItemsFor(1,listSlot,new[]{Id(3)},null);
            a=Only(w.BuildSnapshot(c0),707);b=Only(w.BuildSnapshot(c1),707);
            Check("SetItemsFor: list only for c1",(a.Items[listSlot]==null || a.Items[listSlot].Length==0) && b.Items[listSlot]!=null && b.Items[listSlot].Length==1);
            // ApplyEntry(asClient) merges a list delta against that client's view
            w.BeginFrame();
            var ld=EntityEntry.Create(listType,707,false);ld.Set(listSlot,default(GameValue),new[]{new GameValue(),Id(4)},null);
            l.ApplyEntry(ld,false,1);
            var li=l.GetItems(listSlot);
            Check("ApplyEntry(asClient): list delta merged on the client's view",li!=null && li.Length==2 && li[0].Equals(Id(3)) && li[1].Equals(Id(4)) && !l.HasOverride(1,listSlot));
            // hidden (LocalUser) changes and group dirty bits
            var ht=schema.Types.FirstOrDefault(s=>s!=null && s.Fields.Any(f=>f.Sync==NetSync.LocalUser && f.ValueType==GameValueType.Bool));
            var hs=ht==null?null:ht.Fields.First(f=>f.Sync==NetSync.LocalUser && f.ValueType==GameValueType.Bool);
            if(hs!=null){
                foreach(bool mark in new[]{true,false}){
                    var hw=NewWorld();hw.HiddenChangesMarkGroups=mark;var hc=hw.AddClient(0);
                    var he=hw.Spawn(ht,720,1);hw.BuildSnapshot(hc);
                    hw.BeginFrame();he.Set(hs.Slot,B(!hs.Default.Equals(B(true))));
                    var hen=Only(hw.BuildSnapshot(hc),720);
                    bool marked=hen!=null && hen.HasFields && (hs.Group==0 || hen.GroupDirty[hs.Group]);
                    Check("HiddenChangesMarkGroups="+mark+": hidden change "+(mark?"marks":"does not mark")+" its group",marked==mark && (hen==null || !hen.Present[hs.Slot]));
                    hw.BeginFrame();he.Touch(hs.Slot);
                    hen=Only(hw.BuildSnapshot(hc),720);
                    Check("HiddenChangesMarkGroups="+mark+": touched hidden field marks its group",hen!=null && hen.HasFields && !hen.Present[hs.Slot]);
                }
            }
            else Out.WriteLine("  (no LocalUser bool; hidden-group check skipped)");
            e.VisibleOnlyTo(0);
            w.BeginFrame();e.Set(boolSlot2,B(false));
            Check("VisibleOnlyTo(0)",w.BuildSnapshot(c1).Entries.All(x=>x.Index!=706) && w.BuildSnapshot(c0).Entries.Any(x=>x.Index==706));
        }

        static void AckedTicks()
        {
            Out.WriteLine("8 acked baselines by envelope tick (unreliable delivery)");
            var w=NewWorld();var c=w.AddClient(0,false);
            w.BeginFrame(1000,0);var e=w.Spawn(boolType,712,1);
            var s1=w.BuildSnapshot(c);
            Check("spawn sent",Only(s1,712)!=null && Only(s1,712).Spawn && w.NeedsResend(c,e));
            w.BeginFrame(1001,34);var s2=w.BuildSnapshot(c);
            Check("unacked spawn is sent again",Only(s2,712)!=null && Only(s2,712).Spawn);
            Check("AckTick of the second envelope",c.AckTick(1001) && !w.NeedsResend(c,e) && !c.AckTick(1000));
            w.BeginFrame(1002,68);e.Set(boolSlot,B(!e.Get(boolSlot).Equals(B(true))));var s3=w.BuildSnapshot(c);
            Check("change sent as a delta",Only(s3,712)!=null && !Only(s3,712).Spawn && w.NeedsResend(c,e));
            w.BeginFrame(1003,102);var s4=w.BuildSnapshot(c,new SnapshotOptions{Include=new List<int>()});
            Check("explicit Include without the entity: nothing (host adds NeedsResend entities)",Only(s4,712)==null && w.NeedsResend(c,e));
            w.BeginFrame(1004,136);var s5=w.BuildSnapshot(c);
            Check("lost change resent against the acked baseline",Only(s5,712)!=null && !Only(s5,712).Spawn);
            c.AckTick(1004);w.BeginFrame(1005,170);
            Check("acked: nothing to send",Only(w.BuildSnapshot(c),712)==null && !w.NeedsResend(c,e));
            w.RemoveId(600,3);for(int k=0;k<3;k++){w.BeginFrame(1006+k,204+34*k);Check("removal repeated until acked "+k,w.BuildSnapshot(c,new SnapshotOptions{MaxRemovals=k==2?0:63}).Removals.Count==(k==2?0:1));}
            c.AckTick(1007);w.BeginFrame(1010,340);
            Check("removal acked",w.BuildSnapshot(c).Removals.Count==0);
        }

        static void Encoding()
        {
            Out.WriteLine("7 encoding and list merge helpers");
            var w=NewWorld();var c=w.AddClient(0,false);
            var e=w.Spawn(boolType,708,1);e.Set(boolSlot,B(true));
            var x=w.Spawn(listType,709,1);x.SetItems(listSlot,new[]{Id(1)},null);x.ComponentFlag=false;
            w.RemoveId(600,7);
            var full=w.BuildSnapshot(c,new SnapshotOptions{DryRun=true});
            var raw=w.BuildSnapshot(c,new SnapshotOptions{DryRun=true,Encode=false});
            Check("Encode=false leaves the snapshot unencoded",raw.WorldBytes==null && raw.EntryBytes.Count==0);
            w.EncodeEnvelope(raw);
            Check("EncodeEnvelope == BuildSnapshot encoding",raw.WorldBits==full.WorldBits && raw.WorldBytes.SequenceEqual(full.WorldBytes));
            int bits;var one=w.EncodeEntry(raw.Entries[1],out bits);
            Check("EncodeEntry == entry bytes",bits==full.EntryBits[1] && one.SequenceEqual(full.EntryBytes[1]));
            var p=World.Packet(full.WorldBytes,full.WorldBits);
            Check("World.Packet == Snapshot.Packet",p.SequenceEqual(full.Packet()));
            var bw=new BitWriter();w.WriteRemovals(bw,full.Removals);
            var rd=new NetBufferIn(bw.ToArray(),bw.Length,0);
            Check("WriteRemovals",rd.ReadRangedInteger(0,63)==1 && rd.ReadRangedInteger(0,1023)==600 && rd.ReadRangedInteger(0,255)==7 && !rd.ReadBoolean());
            var m=ListMerge.MergeStateList(new[]{Id(1),Id(2)},new[]{new GameValue(),Id(3),Id(4)},GameValueType.GameObjectId);
            Check("ListMerge.MergeStateList",m.Length==3 && m[0].Equals(Id(1)) && m[1].Equals(Id(3)) && m[2].Equals(Id(4)));
            var prev=StateTable.CreateNested(elemType);prev.Set(elemBool,B(true));
            var delta=StateTable.CreateNested(elemType);delta.Set(elemBool2,B(true));
            var mt=ListMerge.MergeTables(new[]{prev},new[]{delta},new[]{new GameValue{Type=GameValueType.StateTableId}});
            Check("ListMerge.MergeTables keeps old fields, applies new",mt[0].Values[elemBool].Equals(B(true)) && mt[0].Values[elemBool2].Equals(B(true)));
            // ApplyEntry merges list deltas against the entity
            w.BeginFrame();
            var en=EntityEntry.Create(listType,709,false);en.Set(listSlot,default(GameValue),new[]{new GameValue(),Id(8)},null);
            x.ApplyEntry(en);
            Check("ApplyEntry merges StateList delta",x.GetItems(listSlot).Length==2 && x.GetItems(listSlot)[0].Equals(Id(1)) && x.GetItems(listSlot)[1].Equals(Id(8)));
        }
    }
}
