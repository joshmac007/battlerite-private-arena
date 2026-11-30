// A replicated object: one NetworkStructure row (ObjectSchema), an index/generation and the full
// current value of every network field. Setters compare against the current value and bump a
// version stamp only on change; snapshots diff the current state against each client's baseline.
using System;
using System.Collections.Generic;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

namespace DataHost
{
    public sealed class Entity
    {
        public World World{get;internal set;}
        public int Index{get;internal set;}
        public int Generation{get;internal set;}
        public ObjectSchema Schema{get;internal set;}
        public RetailType Type{get;internal set;}          // null when spawned from a bare schema
        public bool Alive{get;internal set;}
        public int SpawnFrame{get;internal set;}
        // Client id that owns this object (receives LocalUser fields, Local=1). -1: nobody.
        public int Owner=-1;
        // Optional per-client visibility (null: visible to every client).
        public Func<ClientView,bool> VisibleTo;

        internal GameValue[] Values;
        internal GameValue[][] Items;
        internal StateTable[][] Tables;
        internal int Version;                              // bumps on any value change
        internal int[] ForcedFrame;                        // per slot: frame in which Touch() forces a resend
        internal int[] ChangedFrame;                       // per slot: last frame the server changed it (value or raw)
        internal int[] HiddenGroupFrame;                   // per group: frame with an unobservable change (gate hints)
        internal int ForceEntryFrame=-1;                   // frame in which an entry is sent even when unchanged
        internal byte[] ComponentPayload;internal int ComponentBits;internal int ComponentFrame=-1;
        // Touch-type marks (ForcedFrame, HiddenGroupFrame, ForceEntryFrame, ComponentFrame, element touches,
        // component flag override) hold World.TouchStamp, which advances with BeginFrame and ClearTouches.

        // Component-section flag written after the fields block. Per entity default (World.DefaultComponentFlag
        // at spawn); SetComponentFlag overrides it for this frame. The private host writes 1 on hero entries
        // (and the spawns of opening/HUD objects that carry a component section) and 0 on users, child systems,
        // effects and projectiles. Retail writes 1 everywhere.
        public bool ComponentFlag=true;
        internal bool ComponentFlagOverride;internal int ComponentFlagFrame=-1;
        internal Dictionary<int,ListTouch> ElementTouches;internal int ElementTouchFrame=-1;
        // Per-recipient values (client id -> slot -> value). Null when the entity has none.
        internal Dictionary<int,Dictionary<int,Override>> Overrides;

        public GameObjectId Id{get{return new GameObjectId((uint)Index,(byte)Generation);}}
        public int TypeId{get{return Schema.TypeId;}}
        public override string ToString(){return Index+"/"+Generation+" "+Schema;}

        internal void Init(ObjectSchema s)
        {
            Schema=s;int n=s.Fields.Length;
            Values=new GameValue[n];Items=new GameValue[n][];Tables=new StateTable[n][];ForcedFrame=new int[n];ChangedFrame=new int[n];
            HiddenGroupFrame=new int[s.GroupEnds.Length];
            for(int i=0;i<n;i++){Values[i]=s.Fields[i].Default;ForcedFrame[i]=-1;}
            for(int g=0;g<HiddenGroupFrame.Length;g++)HiddenGroupFrame[g]=-1;
        }

        // ---- slot access ----
        public int Slot(string name)
        {
            int s=Schema.SlotOf(name);
            if(s<0)throw new KeyNotFoundException(Schema+" has no network field '"+name+"'");
            return s;
        }
        public bool Has(string name){return Schema.SlotOf(name)>=0;}
        public FieldDescriptor Field(string name){return Schema.Fields[Slot(name)];}
        public GameValue Get(string name){return Values[Slot(name)];}
        public GameValue Get(int slot){return Values[slot];}
        public GameValue[] GetItems(int slot){return Items[slot];}
        public StateTable[] GetTables(int slot){return Tables[slot];}

        // ---- setters (return true when the value changed) ----
        public bool Set(string name,GameValue v){return Set(Slot(name),v);}
        public bool Set(int slot,GameValue v)
        {
            var f=Schema.Fields[slot];
            if(f.ValueType==GameValueType.StateList || f.ValueType==GameValueType.GameValueList || f.ValueType==GameValueType.StateTableId)
                throw new InvalidOperationException(f.Label+" is a "+f.ValueType+"; use SetItems/SetTables");
            if(v.Type!=f.ValueType)v=ValueOps.Coerce(v,f.ValueType,f.Label);
            if(Values[slot].Equals(v))return false;
            Values[slot]=v;Changed(slot);return true;
        }
        public bool Set(string name,float v){return Set(name,ValueOf(Field(name),v));}
        public bool Set(string name,int v){return Set(name,ValueOf(Field(name),v));}
        public bool Set(string name,bool v){return Set(name,GameValue.Create<bool>(v));}
        public bool Set(string name,Vector2 v){return Set(name,GameValue.Create<Vector2>(v));}
        public bool Set(string name,GameObjectId v){return Set(name,GameValue.Create<GameObjectId>(v));}
        public bool Set(string name,Entity v){return Set(name,GameValue.Create<GameObjectId>(v==null?default(GameObjectId):v.Id));}
        public bool SetTypeId(string name,int typeId){return Set(name,GameValue.Create<GameObjectTypeId>(new GameObjectTypeId(typeId)));}
        public bool SetEnum(string name,int value)
        {
            var f=Field(name);
            var cur=(EnumValue)Values[f.Slot];
            return Set(f.Slot,GameValue.Create<EnumValue>(new EnumValue(cur.EnumId,value)));
        }

        // GameValueList / StateList (element values) and StateList<StateTableId> / StateTableId (tables).
        // Arrays are copied; treat what you pass as consumed.
        public bool SetItems(string name,GameValue[] items){return SetItems(Slot(name),items,null);}
        public bool SetItems(int slot,GameValue[] items,StateTable[] tables)
        {
            var f=Schema.Fields[slot];
            items=items==null?null:(GameValue[])items.Clone();
            tables=tables==null?null:(StateTable[])tables.Clone();
            if(ValueOps.ItemsEqual(Items[slot],items) && ValueOps.TablesEqual(Tables[slot],tables))return false;
            Items[slot]=items;Tables[slot]=tables;Changed(slot);return true;
        }
        // Full replace including the scalar value (used by replay feeders).
        public bool SetRaw(int slot,GameValue v,GameValue[] items,StateTable[] tables)
        {
            var f=Schema.Fields[slot];
            if(f.ValueType==GameValueType.StateList || f.ValueType==GameValueType.GameValueList || f.ValueType==GameValueType.StateTableId)
                return SetItems(slot,items,tables);
            return Set(slot,v);
        }

        // Forces the field to be sent in this frame's snapshots even if unchanged
        // (ModificationId fields carry no value: Touch is how a modification is announced).
        public void Touch(string name){Touch(Slot(name));}
        public void Touch(int slot){ForcedFrame[slot]=World.TouchStamp;}
        // Marks a group dirty this frame without a visible field change (group dirty bit set, no
        // present bits) - models changes to fields the recipient cannot see.
        public void TouchGroup(int group){HiddenGroupFrame[group]=World.TouchStamp;}
        // Sends an entry for this entity in this frame's snapshots even if nothing changed.
        public void ForceEntry(){ForceEntryFrame=World.TouchStamp;}
        // Component section payload (raw bits after the component flag) for this frame's snapshots.
        public void SetComponentPayload(byte[] bits,int count){ComponentPayload=bits;ComponentBits=count;ComponentFrame=World.TouchStamp;}
        // Component-section flag for this frame's entries only (see ComponentFlag for the per entity default).
        public void SetComponentFlag(bool flag){ComponentFlagOverride=flag;ComponentFlagFrame=World.TouchStamp;}
        internal bool ComponentFlagNow{get{return ComponentFlagFrame==World.TouchStamp?ComponentFlagOverride:ComponentFlag;}}

        // ---- element-level touch (StateList / StateTableId fields) ----
        // A StateList delta normally carries only changed elements (unchanged ones as None markers) and a nested
        // table only its changed fields. These force individual elements / nested fields into this frame's
        // entries (values are always the entity's current state). Each also Touch()es the slot.
        // element: list index (0 for a StateTableId field). nestedSlot: slot in the element's table.
        public void TouchElement(int slot,int element){Touch(slot);ElementSel(slot,element);}
        public void TouchElement(int slot,int element,int nestedSlot){Touch(slot);ElementSel(slot,element).Slot(nestedSlot);}
        public void TouchElement(string name,int element){TouchElement(Slot(name),element);}
        // Marks a nested group of the element dirty (no present field) - as TouchGroup for nested tables.
        public void TouchElementGroup(int slot,int element,int group){Touch(slot);ElementSel(slot,element).Group(group);}
        // Deeper nesting: path = element, nestedSlot, element, nestedSlot, ... (odd length ends at an element).
        public void TouchElementPath(int slot,params int[] path)
        {
            Touch(slot);
            if(path==null || path.Length==0)return;
            var t=ElementSel(slot,path[0]);
            for(int i=1;i<path.Length;i+=2){
                if(i+1>=path.Length){t.Slot(path[i]);break;}
                t=t.List(path[i]).Element(path[i+1]);
            }
        }
        TableTouch ElementSel(int slot,int element){return ElementList(slot).Element(element);}
        ListTouch ElementList(int slot)
        {
            if(ElementTouchFrame!=World.TouchStamp || ElementTouches==null){ElementTouches=new Dictionary<int,ListTouch>();ElementTouchFrame=World.TouchStamp;}
            ListTouch l;if(!ElementTouches.TryGetValue(slot,out l))ElementTouches[slot]=l=new ListTouch();
            return l;
        }
        internal ListTouch ElementTouchesOf(int slot)
        {
            if(ElementTouchFrame!=World.TouchStamp || ElementTouches==null)return null;
            ListTouch l;return ElementTouches.TryGetValue(slot,out l)?l:null;
        }

        // Byte mode: touch exactly what a decoded entry carried - every present slot, group dirty bits without a
        // present field (TouchGroup), and for StateList / StateTableId slots the carried elements, their present
        // nested fields and nested group bits (recursively). parts limits what is touched.
        public void TouchFrom(StateTable hint,TouchParts parts=TouchParts.All)
        {
            if(hint==null || hint.Schema!=Schema || hint.Present==null)return;
            var s=Schema;int begin=0;bool any=false;
            for(int g=0;g<s.GroupEnds.Length;g++){
                int end=s.GroupEnds[g];bool gp=false;
                for(int i=begin;i<end;i++){
                    if(!hint.Present[i])continue;
                    gp=any=true;
                    if((parts&TouchParts.Slots)!=0)Touch(i);
                    if((parts&TouchParts.Elements)!=0)SelectElements(s.Fields[i],hint.Items[i],hint.Tables[i],()=>ElementList(i));
                }
                if((parts&TouchParts.Groups)!=0 && g>0 && hint.GroupDirty[g] && !gp)TouchGroup(g);
                begin=end;
            }
            var entry=hint as EntityEntry;
            if((parts&TouchParts.Groups)!=0 && entry!=null && entry.HasFields && !any)TouchGroup(0);
        }
        static void SelectElements(FieldDescriptor f,GameValue[] items,StateTable[] tables,Func<ListTouch> list)
        {
            if(f.ValueType==GameValueType.StateTableId){
                var t=tables!=null && tables.Length>0?tables[0]:null;
                if(t!=null && t.Schema!=null)SelectTable(list().Element(0),t);
                return;
            }
            if(f.ValueType!=GameValueType.StateList || items==null)return;
            bool nested=f.ElementType==GameValueType.StateTableId;
            for(int k=0;k<items.Length;k++){
                if(items[k].Type==GameValueType.None)continue;
                var sel=list().Element(k);
                var t=nested && tables!=null && k<tables.Length?tables[k]:null;
                if(t!=null && t.Schema!=null)SelectTable(sel,t);
            }
        }
        static void SelectTable(TableTouch sel,StateTable t)
        {
            for(int q=0;q<t.Schema.Fields.Length;q++){
                if(!t.Present[q])continue;
                sel.Slot(q);
                var f=t.Schema.Fields[q];
                if(f.ValueType==GameValueType.StateList || f.ValueType==GameValueType.StateTableId){var qq=q;SelectElements(f,t.Items[q],t.Tables[q],()=>sel.List(qq));}
            }
            for(int g=1;g<t.GroupDirty.Length;g++)if(t.GroupDirty[g])sel.Group(g);
        }

        // ---- applying a decoded entry (feeding a World from another writer's output) ----
        // Applies the entry's present fields (StateList / nested list deltas merged with the current state, as
        // the client does), the component flag and payload, and (touch) TouchFrom(entry). asClient: the recipient
        // the entry was written for; list deltas merge against that client's view and its overrides on the applied
        // slots are dropped (the value is shared now).
        public void ApplyEntry(EntityEntry e,bool touch=true,int asClient=-1)
        {
            if(e.Schema!=Schema)throw new ArgumentException("entry schema "+e.Schema+" vs entity "+Schema);
            for(int i=0;i<e.Present.Length;i++){
                if(!e.Present[i])continue;
                GameValue[] items;StateTable[] tables;
                if(asClient>=0)Merged(i,e,GetItemsFor(asClient,i),GetTablesFor(asClient,i),out items,out tables);
                else Merged(i,e,Items[i],Tables[i],out items,out tables);
                SetRaw(i,e.Values[i],items,tables);
                if(asClient>=0)ClearFor(asClient,i);
            }
            ApplyTail(e,touch);
        }
        // Per-recipient apply: values that equal the shared value drop the client's override, others become
        // overrides for that client (SetRawFor). List deltas merge against the client's view.
        public void ApplyEntryFor(int clientId,EntityEntry e,bool touch=true)
        {
            if(e.Schema!=Schema)throw new ArgumentException("entry schema "+e.Schema+" vs entity "+Schema);
            for(int i=0;i<e.Present.Length;i++){
                if(!e.Present[i])continue;
                GameValue[] items;StateTable[] tables;
                Merged(i,e,GetItemsFor(clientId,i),GetTablesFor(clientId,i),out items,out tables);
                var f=Schema.Fields[i];
                bool list=IsListType(f.ValueType);
                bool same=list?ValueOps.ItemsEqual(Items[i],items) && ValueOps.TablesEqual(Tables[i],tables):Values[i].Equals(Coerced(f,e.Values[i]));
                if(same)ClearFor(clientId,i);
                else SetRawFor(clientId,i,e.Values[i],items,tables);
            }
            ApplyTail(e,touch);
        }
        void Merged(int i,EntityEntry e,GameValue[] prevItems,StateTable[] prevTables,out GameValue[] items,out StateTable[] tables)
        {
            var f=Schema.Fields[i];
            if(f.ValueType==GameValueType.StateList){
                tables=f.ElementType==GameValueType.StateTableId?ListMerge.MergeTables(prevTables,e.Tables[i],e.Items[i]):null;
                items=ListMerge.MergeStateList(prevItems,e.Items[i],f.ElementType);
            }
            else{items=e.Items[i];tables=e.Tables[i];}
        }
        void ApplyTail(EntityEntry e,bool touch)
        {
            SetComponentFlag(e.HasComponents);
            if(e.HasComponents)SetComponentPayload(e.Tail,e.TailBits);
            if(touch)TouchFrom(e);
        }

        // ---- per-recipient projection ----
        // SetFor / SetItemsFor: the value this client sees instead of the shared one (snapshots and its baseline
        // use the projected value). The shared value and other clients are unaffected; ClearFor reverts to shared.
        public bool SetFor(int clientId,string name,GameValue v){return SetFor(clientId,Slot(name),v);}
        public bool SetFor(int clientId,int slot,GameValue v)
        {
            var f=Schema.Fields[slot];
            if(IsListType(f.ValueType))throw new InvalidOperationException(f.Label+" is a "+f.ValueType+"; use SetItemsFor");
            v=Coerced(f,v);
            var o=Ov(clientId,slot,true);
            if(o.Set && o.Value.Equals(v))return false;
            o.Set=true;o.Value=v;OverrideChanged();return true;
        }
        public bool SetItemsFor(int clientId,int slot,GameValue[] items,StateTable[] tables)
        {
            items=items==null?null:(GameValue[])items.Clone();
            tables=tables==null?null:(StateTable[])tables.Clone();
            var o=Ov(clientId,slot,true);
            if(o.Set && ValueOps.ItemsEqual(o.Items,items) && ValueOps.TablesEqual(o.Tables,tables))return false;
            o.Set=true;o.Value=Values[slot];o.Items=items;o.Tables=tables;OverrideChanged();return true;
        }
        public bool SetRawFor(int clientId,int slot,GameValue v,GameValue[] items,StateTable[] tables)
        {
            return IsListType(Schema.Fields[slot].ValueType)?SetItemsFor(clientId,slot,items,tables):SetFor(clientId,slot,v);
        }
        public bool ClearFor(int clientId,int slot)
        {
            Dictionary<int,Override> p;
            if(Overrides==null || !Overrides.TryGetValue(clientId,out p) || !p.Remove(slot))return false;
            if(p.Count==0)Overrides.Remove(clientId);
            OverrideChanged();return true;
        }
        public void ClearFor(int clientId){if(Overrides!=null && Overrides.Remove(clientId))OverrideChanged();}
        public bool HasOverride(int clientId,int slot){var o=Ov(clientId,slot,false);return o!=null && o.Set;}
        public GameValue GetFor(int clientId,int slot){var o=Ov(clientId,slot,false);return o!=null && o.Set?o.Value:Values[slot];}
        public GameValue[] GetItemsFor(int clientId,int slot){var o=Ov(clientId,slot,false);return o!=null && o.Set?o.Items:Items[slot];}
        public StateTable[] GetTablesFor(int clientId,int slot){var o=Ov(clientId,slot,false);return o!=null && o.Set?o.Tables:Tables[slot];}
        // Limits the entity to the listed clients (sets VisibleTo; snapshots without Include honour it).
        public void VisibleOnlyTo(params int[] clientIds){var ids=new HashSet<int>(clientIds);VisibleTo=c=>ids.Contains(c.Id);}

        Override Ov(int clientId,int slot,bool create)
        {
            Dictionary<int,Override> p;
            if(Overrides==null){if(!create)return null;Overrides=new Dictionary<int,Dictionary<int,Override>>();}
            if(!Overrides.TryGetValue(clientId,out p)){if(!create)return null;Overrides[clientId]=p=new Dictionary<int,Override>();}
            Override o;if(!p.TryGetValue(slot,out o)){if(!create)return null;p[slot]=o=new Override();}
            return o;
        }
        void OverrideChanged(){Version++;if(World!=null)World.MarkDirty(this);}
        // The client's view (shared state with its overrides). Returns the shared arrays when it has none.
        internal void View(int clientId,out GameValue[] values,out GameValue[][] items,out StateTable[][] tables,out Dictionary<int,Override> ov)
        {
            values=Values;items=Items;tables=Tables;ov=null;
            if(Overrides==null || !Overrides.TryGetValue(clientId,out ov) || ov.Count==0){ov=null;return;}
            values=(GameValue[])Values.Clone();items=(GameValue[][])Items.Clone();tables=(StateTable[][])Tables.Clone();
            foreach(var kv in ov){values[kv.Key]=kv.Value.Value;if(IsListType(Schema.Fields[kv.Key].ValueType)){items[kv.Key]=kv.Value.Items;tables[kv.Key]=kv.Value.Tables;}}
        }
        static bool IsListType(GameValueType t){return t==GameValueType.StateList || t==GameValueType.GameValueList || t==GameValueType.StateTableId;}
        static GameValue Coerced(FieldDescriptor f,GameValue v){return IsListType(f.ValueType) || v.Type==f.ValueType?v:ValueOps.Coerce(v,f.ValueType,f.Label);}

        void Changed(int slot){Version++;ChangedFrame[slot]=World==null?0:World.Frame;if(World!=null)World.MarkDirty(this);}
        // The server value changed but its network (quantized) value did not: retail still treats the
        // field as dirty and resends it until a snapshot carrying it is acknowledged (raw-dirty rule).
        public void MarkChanged(string name){MarkChanged(Slot(name));}
        public void MarkChanged(int slot){Changed(slot);}

        static GameValue ValueOf(FieldDescriptor f,float v)
        {
            switch(f.ValueType){
                case GameValueType.Float:return GameValue.Create<float>(v);
                case GameValueType.Int:return GameValue.Create<int>((int)v);
                default:throw new InvalidOperationException(f.Label+" is "+f.ValueType+", not Float");
            }
        }
        static GameValue ValueOf(FieldDescriptor f,int v)
        {
            switch(f.ValueType){
                case GameValueType.Int:return GameValue.Create<int>(v);
                case GameValueType.Float:return GameValue.Create<float>(v);
                case GameValueType.Byte:return GameValue.Create<byte>((byte)v);
                case GameValueType.Short:return GameValue.Create<short>((short)v);
                case GameValueType.Long:return GameValue.Create<long>(v);
                case GameValueType.ULong:return GameValue.Create<ulong>((ulong)v);
                case GameValueType.Bool:return GameValue.Create<bool>(v!=0);
                case GameValueType.GameObjectTypeId:return GameValue.Create<GameObjectTypeId>(new GameObjectTypeId(v));
                case GameValueType.EnumValue:return GameValue.Create<EnumValue>(new EnumValue(((EnumValue)f.Default).EnumId,v));
                default:throw new InvalidOperationException(f.Label+" is "+f.ValueType+", not an integer type");
            }
        }
    }

    [Flags]
    public enum TouchParts{Slots=1,Groups=2,Elements=4,All=7}

    sealed class Override{public bool Set;public GameValue Value;public GameValue[] Items;public StateTable[] Tables;}

    // Element-level touch selection: list element -> nested table selection.
    sealed class ListTouch
    {
        public readonly Dictionary<int,TableTouch> Elements=new Dictionary<int,TableTouch>();
        public TableTouch Element(int k){TableTouch t;if(!Elements.TryGetValue(k,out t))Elements[k]=t=new TableTouch();return t;}
        public bool Has(int k){return Elements.ContainsKey(k);}
        public TableTouch Of(int k){TableTouch t;return Elements.TryGetValue(k,out t)?t:null;}
    }
    sealed class TableTouch
    {
        public HashSet<int> Slots;public HashSet<int> Groups;public Dictionary<int,ListTouch> Lists;
        public void Slot(int s){(Slots??(Slots=new HashSet<int>())).Add(s);}
        public void Group(int g){(Groups??(Groups=new HashSet<int>())).Add(g);}
        public ListTouch List(int s){if(Lists==null)Lists=new Dictionary<int,ListTouch>();ListTouch l;if(!Lists.TryGetValue(s,out l))Lists[s]=l=new ListTouch();return l;}
        public bool HasSlot(int s){return Slots!=null && Slots.Contains(s);}
        public ListTouch ListOf(int s){ListTouch l;return Lists!=null && Lists.TryGetValue(s,out l)?l:null;}
    }

    // Client-side list delta rules (same as Net/ReplayReader ReplayWorld, which keeps them private).
    public static class ListMerge
    {
        // StateList deltas: elements with Type None are unchanged (or empty when new).
        public static GameValue[] MergeStateList(GameValue[] prev,GameValue[] delta,GameValueType element)
        {
            if(delta==null)return prev;
            var r=new GameValue[delta.Length];
            for(int i=0;i<delta.Length;i++)
                r[i]=delta[i].Type!=GameValueType.None?delta[i]:(prev!=null && i<prev.Length?prev[i]:new GameValue{Type=element});
            return r;
        }
        // Nested tables: an unchanged element keeps its table; a changed element of the same type is updated in
        // place (only its present fields change); a new type starts from defaults.
        public static StateTable[] MergeTables(StateTable[] prev,StateTable[] delta,GameValue[] marks)
        {
            if(delta==null)return null;
            var r=new StateTable[delta.Length];
            for(int i=0;i<delta.Length;i++){
                var p=prev!=null && i<prev.Length?prev[i]:null;
                if(marks[i].Type==GameValueType.None){r[i]=p;continue;}
                r[i]=ApplyTable(p,delta[i]);
            }
            return r;
        }
        public static StateTable ApplyTable(StateTable prev,StateTable delta)
        {
            if(delta==null || delta.Schema==null)return delta;
            var t=StateTable.CreateNested(delta.Schema);
            bool same=prev!=null && prev.Schema==delta.Schema;
            for(int i=0;i<t.Values.Length;i++){
                var f=delta.Schema.Fields[i];
                if(same){t.Values[i]=prev.Values[i];t.Items[i]=prev.Items[i];t.Tables[i]=prev.Tables[i];t.Present[i]=prev.Present[i];}
                if(!delta.Present[i])continue;
                t.Present[i]=true;t.Values[i]=delta.Values[i];
                if(f.ValueType==GameValueType.StateList){
                    t.Tables[i]=MergeTables(same?prev.Tables[i]:null,delta.Tables[i],delta.Items[i]);
                    t.Items[i]=MergeStateList(same?prev.Items[i]:null,delta.Items[i],f.ElementType);
                }
                else{t.Items[i]=delta.Items[i];t.Tables[i]=delta.Tables[i];}
            }
            return t;
        }
    }
}
